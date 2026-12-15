import { APIRequestContext, expect, Page, test } from '@playwright/test';

import { expectAccessibleState } from './support/accessibility';

test('reaches the empty State section from the other sections', async ({
  page,
  request,
}, testInfo) => {
  const campaignId = await createCampaign(request);
  await page.goto(`/campaigns/${campaignId}/sources`);
  await page.getByRole('link', { name: 'Estado' }).click();

  await expect(page).toHaveURL(new RegExp(`/campaigns/${campaignId}/state$`));
  await expect(page.getByRole('heading', { name: 'Propuestas' })).toBeVisible();
  await expect(page.getByText('No hay propuestas pendientes.')).toBeVisible();
  await expectAccessibleState(page, testInfo, 'empty state');
});

test('reviews proposals: opens a citation, accepts, corrects and rejects', async ({
  page,
  request,
}, testInfo) => {
  const campaignId = await createCampaign(request);
  const source = await publishSource(request, campaignId);
  const proposals = [
    proposal(source, {
      id: 'p1',
      entityName: 'La posadera',
      key: 'ubicación',
      value: 'Puerto Gris',
      matchedEntity: { id: 'e1', name: 'Mirela Vos' },
      previousValue: 'Posada del Cuervo',
    }),
    proposal(source, { id: 'p2', entityName: 'Tomás', key: 'estado', value: 'desaparecido' }),
    proposal(source, { id: 'p3', entityName: 'El vado', kind: 'place', key: 'estado' }),
  ];
  const accepted = await serveState(page, campaignId, proposals);

  await page.goto(`/campaigns/${campaignId}/state`);
  const first = page.getByRole('article', { name: 'La posadera ubicación' });
  await expect(first.getByText('Parece Mirela Vos.')).toBeVisible();
  await expect(page.getByText('3 pendientes')).toBeVisible();
  await expectAccessibleState(page, testInfo, 'pending proposals');

  await first.getByRole('link', { name: 'Abrir el fragmento en «Sesión 5»' }).click();
  await expect(page.getByLabel(/^Fragmento de la cita:/)).toContainText('La posadera se muda');
  await page.getByRole('link', { name: 'Volver al estado' }).click();

  await first.getByRole('button', { name: 'Aceptar' }).click();
  await expect(first).toBeHidden();
  expect(accepted).toEqual([{ entity: { id: 'e1' } }]);

  const second = page.getByRole('article', { name: 'Tomás estado' });
  await expect(second.getByRole('heading', { name: 'Tomás' })).toBeFocused();
  await second.getByRole('button', { name: 'Editar' }).click();
  await expect(second.getByLabel('Clave')).toBeFocused();
  await second.getByLabel('Valor').fill('arrastrado por el río');
  await expectAccessibleState(page, testInfo, 'editing a proposal');
  await second.getByRole('button', { name: 'Aceptar con cambios' }).click();
  await expect(second).toBeHidden();
  expect(accepted.at(-1)).toEqual({
    entity: { name: 'Tomás', kind: 'npc' },
    key: 'estado',
    value: 'arrastrado por el río',
  });

  await page
    .getByRole('article', { name: 'El vado estado' })
    .getByRole('button', { name: 'Rechazar' })
    .click();
  await expect(page.getByText('No hay propuestas pendientes.')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Estado', exact: true })).toBeFocused();
});

interface PublishedSource {
  id: string;
  chunk: { headingPath: string[]; startLine: number; endLine: number };
}

async function createCampaign(request: APIRequestContext): Promise<string> {
  const response = await request.post('/api/campaigns', {
    data: { name: `State ${crypto.randomUUID()}` },
  });
  expect(response.status()).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

async function publishSource(
  request: APIRequestContext,
  campaignId: string,
): Promise<PublishedSource> {
  const pasted = await request.post(`/api/campaigns/${campaignId}/sources/pastes`, {
    data: {
      title: 'Sesión 5',
      text: '# El muelle\n\nLa posadera se muda a Puerto Gris.\nTomás no vuelve del vado.',
    },
  });
  expect(pasted.status()).toBe(202);
  const id = ((await pasted.json()) as { id: string }).id;
  let chunk: PublishedSource['chunk'] | undefined;
  await expect
    .poll(async () => {
      const response = await request.get(`/api/campaigns/${campaignId}/sources/${id}/text`);
      if (response.status() === 200) {
        chunk = ((await response.json()) as { chunks: PublishedSource['chunk'][] }).chunks[0];
      }
      return response.status();
    })
    .toBe(200);
  return { id, chunk: chunk! };
}

/**
 * E2E has no AI provider, so nothing proposes: the proposals and their decisions are served here.
 * The endpoints are covered by the API integration tests. Returns the bodies of accepted ones.
 */
async function serveState(
  page: Page,
  campaignId: string,
  proposals: ReturnType<typeof proposal>[],
): Promise<unknown[]> {
  let pending = proposals;
  const accepted: unknown[] = [];
  const root = `**/api/campaigns/${campaignId}/state`;
  await page.route(`${root}/proposals`, (route) => route.fulfill({ json: { proposals: pending } }));
  await page.route(`${root}/proposals/*/*`, (route) => {
    const [id, action] = new URL(route.request().url()).pathname.split('/').slice(-2);
    const decided = pending.find((candidate) => candidate.id === id);
    pending = pending.filter((candidate) => candidate.id !== id);
    if (action === 'reject') {
      return route.fulfill({ status: 204 });
    }
    accepted.push(route.request().postDataJSON());
    const at = new Date().toISOString();
    return route.fulfill({
      json: {
        id: 'e1',
        kind: 'npc',
        name: decided?.matchedEntity?.name ?? decided?.entityName,
        aliases: [],
        facts: [],
        createdAt: at,
        updatedAt: at,
      },
    });
  });
  return accepted;
}

function proposal(
  source: PublishedSource,
  options: {
    id: string;
    entityName: string;
    key: string;
    kind?: string;
    value?: string;
    matchedEntity?: { id: string; name: string };
    previousValue?: string;
  },
) {
  return {
    kind: 'npc',
    value: 'crecido',
    matchedEntity: null as { id: string; name: string } | null,
    previousValue: null as string | null,
    ...options,
    sessionNumber: 5,
    knowledgeStatus: 'occurred',
    citation: {
      sourceId: source.id,
      sourceTitle: 'Sesión 5',
      headingPath: source.chunk.headingPath,
      startLine: source.chunk.startLine,
      endLine: source.chunk.endLine,
      text: 'La posadera se muda a Puerto Gris.\nTomás no vuelve del vado.',
      sourceState: 'available',
    },
    createdAt: new Date().toISOString(),
  };
}

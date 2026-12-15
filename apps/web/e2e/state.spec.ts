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

test('corrects entities and facts, and reviews a fact whose source changed', async ({
  page,
  request,
}, testInfo) => {
  const campaignId = await createCampaign(request);
  const source = await publishSource(request, campaignId);
  const entities = [
    entity(
      'e1',
      'Mirela Vos',
      'npc',
      ['La posadera'],
      [
        fact(source, {
          id: 'f1',
          key: 'ubicación',
          value: 'Puerto Gris',
          review: 'source_updated',
        }),
        fact(source, { id: 'f2', key: 'estado', value: 'viva', edited: true }),
        fact(source, { id: 'f3', key: 'ubicación', value: 'Posada del Cuervo', current: false }),
      ],
    ),
    entity(
      'e2',
      'El vado',
      'place',
      [],
      [fact(source, { id: 'f4', key: 'estado', value: 'crecido' })],
    ),
  ];
  await serveState(page, campaignId, []);
  await serveEntities(page, campaignId, entities);

  await page.goto(`/campaigns/${campaignId}/state`);
  const mirela = page.getByRole('article', { name: 'Mirela Vos' });
  await expect(page.getByText('Hay 1 dato por revisar')).toBeVisible();
  await mirela.getByText('Valores anteriores de ubicación (1)').click();
  await expect(mirela.getByText('Posada del Cuervo')).toBeVisible();
  await mirela
    .getByRole('group', { name: 'Acciones de estado: viva' })
    .getByRole('button', { name: 'Ver la cita' })
    .click();
  await expectAccessibleState(page, testInfo, 'entities and facts');

  await mirela.getByRole('button', { name: 'Mantener' }).click();
  await expect(page.getByText('Hay 1 dato por revisar')).toBeHidden();

  await mirela.getByRole('button', { name: 'Editar entidad' }).click();
  await mirela.getByLabel('Alias').fill('La posadera\nVos');
  await expectAccessibleState(page, testInfo, 'editing an entity');
  await mirela.getByRole('button', { name: 'Guardar entidad' }).click();
  await expect(mirela.getByText('También: La posadera, Vos')).toBeVisible();
  await expect(mirela.getByRole('button', { name: 'Editar entidad' })).toBeFocused();

  const state = mirela.getByRole('group', { name: 'Acciones de estado: viva' });
  await state.getByRole('button', { name: 'Borrar' }).click();
  await expect(mirela.getByText('¿Borrar «estado: viva»?')).toBeVisible();
  await expectAccessibleState(page, testInfo, 'confirming a fact deletion');
  await mirela.getByRole('button', { name: 'Borrar', exact: true }).last().click();
  await expect(mirela.getByText('viva', { exact: true })).toBeHidden();

  await page.getByLabel('Filtrar por nombre').fill('vado');
  await expect(mirela).toBeHidden();
  await expect(page.getByRole('article', { name: 'El vado' })).toBeVisible();
});

type EntityJson = ReturnType<typeof entity>;

/** Serves entities and applies keep, entity edits and fact deletions to them, like the API would. */
async function serveEntities(
  page: Page,
  campaignId: string,
  entities: EntityJson[],
): Promise<void> {
  const root = `**/api/campaigns/${campaignId}/state`;
  await page.route(`${root}/entities`, (route) => route.fulfill({ json: { entities } }));
  await page.route(`${root}/entities/*`, (route) => {
    const edited = entities.find(({ id }) => route.request().url().endsWith(id))!;
    Object.assign(edited, route.request().postDataJSON());
    return route.fulfill({ json: edited });
  });
  await page.route(`${root}/facts/*/keep`, (route) => {
    const kept = entities.flatMap(({ facts }) => facts).find(({ review }) => review !== null)!;
    kept.review = null;
    return route.fulfill({ json: kept });
  });
  await page.route(`${root}/facts/*`, (route) => {
    for (const owner of entities) {
      owner.facts = owner.facts.filter(({ id }) => !route.request().url().endsWith(id));
    }
    return route.fulfill({ status: 204 });
  });
}

function entity(
  id: string,
  name: string,
  kind: string,
  aliases: string[],
  facts: ReturnType<typeof fact>[],
) {
  const at = new Date().toISOString();
  return { id, kind, name, aliases, facts, createdAt: at, updatedAt: at };
}

function fact(
  source: PublishedSource,
  options: {
    id: string;
    key: string;
    value: string;
    current?: boolean;
    edited?: boolean;
    review?: string;
  },
) {
  const { citation, createdAt } = proposal(source, { id: 'p', entityName: '', key: '' });
  return {
    current: true,
    edited: false,
    sessionNumber: 5,
    knowledgeStatus: 'occurred',
    acceptedAt: createdAt,
    ...options,
    review: options.review ?? (null as string | null),
    citation: { ...citation, sourceState: options.review ? 'updated' : 'available' },
  };
}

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

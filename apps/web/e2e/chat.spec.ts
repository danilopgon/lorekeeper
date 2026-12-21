import { APIRequestContext, expect, test } from '@playwright/test';

import { expectAccessibleState } from './support/accessibility';

test('lists a conversation, reads its failed turn, renames it and deletes it', async ({
  page,
  request,
}, testInfo) => {
  const campaignId = await createCampaign(request, `Chat ${crypto.randomUUID()}`);
  const threadId = await createThread(request, campaignId);
  // E2E has no AI provider, so the question cannot be embedded and the turn fails (`06`).
  await ask(request, campaignId, threadId, '¿Quién es Mirela?');

  await page.goto(`/campaigns/${campaignId}/chat`);
  await expect(page.getByRole('heading', { level: 2, name: 'Conversaciones' })).toBeVisible();
  await expect(page.getByText('Añade fuentes para consultar esta campaña.')).toBeVisible();
  await expect(page.getByText('1 conversación')).toBeVisible();
  await expectAccessibleState(page, testInfo, 'chat thread list');

  await page.getByRole('link', { name: '¿Quién es Mirela?' }).click();
  await expect(page).toHaveURL(new RegExp(`/chat/${threadId}$`));
  await expect(page.getByRole('heading', { level: 2, name: '¿Quién es Mirela?' })).toBeVisible();
  const turn = page.getByRole('article', { name: '¿Quién es Mirela?' });
  await expect(turn.getByText('El servicio de IA no está disponible ahora mismo.')).toBeVisible();
  await expectAccessibleState(page, testInfo, 'chat thread with a failed turn');

  await page.getByRole('button', { name: 'Renombrar' }).click();
  await page.getByLabel('Título de la conversación').fill('Mirela');
  await page.getByRole('button', { name: 'Guardar título' }).click();
  await expect(page.getByRole('heading', { level: 2, name: 'Mirela' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Renombrar' })).toBeFocused();

  await page.getByRole('button', { name: 'Borrar', exact: true }).click();
  await expectAccessibleState(page, testInfo, 'chat delete confirmation');
  await page.getByRole('button', { name: 'Borrar conversación' }).click();
  await expect(page).toHaveURL(new RegExp(`/campaigns/${campaignId}/chat$`));
  await expect(page.getByText('Aún no hay conversaciones en esta campaña.')).toBeVisible();
});

test('asks from a new conversation, retries the failed answer and keeps a draft', async ({
  page,
  request,
}, testInfo) => {
  const campaignId = await createCampaign(request, `Chat ${crypto.randomUUID()}`);

  await page.goto(`/campaigns/${campaignId}/chat`);
  await page.getByLabel('Nueva conversación').fill('¿Quién es Mirela?');
  await page.getByLabel('Nueva conversación').press('Enter');

  // E2E has no AI provider, so the question cannot be embedded and the turn fails (`06`).
  await expect(page).toHaveURL(new RegExp(`/campaigns/${campaignId}/chat/[0-9a-f-]+$`));
  const turn = page.getByRole('article', { name: '¿Quién es Mirela?' });
  await expect(turn.getByText('El servicio de IA no está disponible ahora mismo.')).toBeVisible();
  await expect(page.getByLabel('Nueva pregunta')).toHaveValue('');
  await expectAccessibleState(page, testInfo, 'chat thread after a failed question');

  const retried = page.waitForResponse(
    (response) => response.request().method() === 'POST' && response.url().endsWith('/retry'),
  );
  await turn.getByRole('button', { name: 'Reintentar' }).click();
  expect((await retried).status()).toBe(200);
  await expect(turn.getByRole('button', { name: 'Reintentar' })).toBeVisible();
  await expect(turn.getByText('El servicio de IA no está disponible ahora mismo.')).toBeVisible();
  await expect(page.getByRole('article')).toHaveCount(1);

  const threadUrl = page.url();
  await page.getByLabel('Nueva pregunta').fill('¿Y su hermano?');
  await page.getByRole('link', { name: 'Fuentes' }).click();
  await expect(page).toHaveURL(new RegExp(`/campaigns/${campaignId}/sources$`));
  await page.getByRole('link', { name: 'Chat' }).click();
  await expect(page.getByLabel('Nueva conversación')).toHaveValue('');
  await page.getByRole('link', { name: '¿Quién es Mirela?' }).click();
  await expect(page).toHaveURL(threadUrl);
  await expect(page.getByLabel('Nueva pregunta')).toHaveValue('¿Y su hermano?');

  await page.reload();
  await expect(turn).toBeVisible();
  await expect(page.getByLabel('Nueva pregunta')).toHaveValue('');
});

test('opens a cited fragment in its source and comes back to the conversation', async ({
  page,
  request,
}, testInfo) => {
  const campaignId = await createCampaign(request, `Chat ${crypto.randomUUID()}`);
  const threadId = await createThread(request, campaignId);
  const pasted = await request.post(`/api/campaigns/${campaignId}/sources/pastes`, {
    data: {
      title: 'Sesión 2',
      text: '# Sesión 2\n\nTomás cruza el río.\nLa corriente lo arrastra.',
    },
  });
  expect(pasted.status()).toBe(202);
  const sourceId = ((await pasted.json()) as { id: string }).id;
  let chunk: { id: string; headingPath: string[]; startLine: number; endLine: number } | undefined;
  await expect
    .poll(async () => {
      const response = await request.get(`/api/campaigns/${campaignId}/sources/${sourceId}/text`);
      if (response.status() === 200) {
        chunk = ((await response.json()) as { chunks: (typeof chunk)[] }).chunks[0];
      }
      return response.status();
    })
    .toBe(200);

  // E2E has no AI provider, so the answer and its citation view are served here; the endpoints are
  // covered by the API integration tests.
  const citation = {
    id: '00000000-0000-4000-8000-00000000c171',
    number: 1,
    role: 'cited',
    sourceId,
    sourceTitle: 'Sesión 2',
    knowledgeStatus: 'occurred',
    sessionNumber: 2,
    headingPath: chunk!.headingPath,
    startLine: chunk!.startLine,
    endLine: chunk!.endLine,
    text: 'Tomás cruza el río.',
    fact: null,
  };
  const at = new Date().toISOString();
  await page.route(`**/api/campaigns/${campaignId}/chat/threads/${threadId}`, (route) =>
    route.fulfill({
      json: {
        id: threadId,
        campaignId,
        title: '¿Está vivo Tomás?',
        createdAt: at,
        lastActivityAt: at,
        turns: [
          {
            id: '00000000-0000-4000-8000-00000000c172',
            ordinal: 1,
            question: '¿Está vivo Tomás?',
            state: 'completed',
            answer: 'La corriente arrastró a Tomás en el río [1].',
            grounding: 'cited',
            contradiction: [],
            citations: [citation],
            errorCode: null,
            createdAt: at,
            completedAt: at,
          },
        ],
      },
    }),
  );
  await page.route(`**/api/campaigns/${campaignId}/chat/citations/${citation.id}`, (route) =>
    route.fulfill({
      json: {
        citation,
        sourceState: 'available',
        current: {
          sourceId,
          chunkId: chunk!.id,
          startLine: chunk!.startLine,
          endLine: chunk!.endLine,
        },
      },
    }),
  );

  await page.goto(`/campaigns/${campaignId}/chat/${threadId}`);
  await page.getByRole('button', { name: 'Ver en la fuente' }).click();
  await expect(page.getByRole('button', { name: 'Ver en la fuente' })).toHaveAttribute(
    'aria-expanded',
    'true',
  );
  await expectAccessibleState(page, testInfo, 'chat citation source opened');
  await page.getByRole('link', { name: 'Abrir el fragmento en «Sesión 2»' }).click();

  await expect(page).toHaveURL(new RegExp(`/campaigns/${campaignId}/sources/${sourceId}\\?`));
  await expect(page.getByLabel(/^Fragmento de la cita:/)).toContainText('Tomás cruza el río.');
  await page.getByRole('link', { name: 'Volver a la conversación' }).click();
  await expect(page).toHaveURL(new RegExp(`/campaigns/${campaignId}/chat/${threadId}$`));
  await expect(page.getByRole('article', { name: '¿Está vivo Tomás?' })).toBeVisible();
});

test('resolves a contradiction with a canon source', async ({ page, request }, testInfo) => {
  const campaignId = await createCampaign(request, `Chat ${crypto.randomUUID()}`);
  const threadId = await createThread(request, campaignId);

  // E2E has no AI provider, so the answer that marks the contradiction is served here; saving the
  // resolution goes to the real API.
  const at = new Date().toISOString();
  const cited = (number: number, sourceTitle: string) => ({
    id: `00000000-0000-4000-8000-00000000d17${number}`,
    number,
    role: 'cited',
    sourceId: `00000000-0000-4000-8000-00000000d18${number}`,
    sourceTitle,
    knowledgeStatus: 'occurred',
    sessionNumber: null,
    headingPath: [],
    startLine: 1,
    endLine: 1,
    text: 'Orsino murió en el muelle.',
    fact: null,
  });
  await page.route(`**/api/campaigns/${campaignId}/chat/threads/${threadId}`, (route) =>
    route.fulfill({
      json: {
        id: threadId,
        campaignId,
        title: '¿Quién mató a Orsino?',
        createdAt: at,
        lastActivityAt: at,
        turns: [
          {
            id: '00000000-0000-4000-8000-00000000d170',
            ordinal: 1,
            question: '¿Quién mató a Orsino?',
            state: 'completed',
            answer: 'Las notas se contradicen sobre quién mató a Orsino [1][2].',
            grounding: 'cited',
            contradiction: [1, 2],
            citations: [cited(1, 'Sesión 4'), cited(2, 'Notas de Orsino')],
            errorCode: null,
            createdAt: at,
            completedAt: at,
          },
        ],
      },
    }),
  );

  await page.goto(`/campaigns/${campaignId}/chat/${threadId}`);
  await page.getByRole('button', { name: 'Resolver', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Resolver la contradicción' })).toBeVisible();
  await expect(page.getByLabel('Título')).toHaveValue('Resolución: ¿Quién mató a Orsino?');
  await expect(page.getByLabel('Versión canónica')).toBeFocused();
  await expectAccessibleState(page, testInfo, 'chat resolver open');

  await page.getByLabel('Versión canónica').fill('Kael mató a Orsino de una estocada.');
  await page.getByRole('button', { name: 'Guardar' }).click();

  await expect(page.getByRole('status').filter({ hasText: 'Resolución guardada' })).toContainText(
    'fuente canon «Resolución: ¿Quién mató a Orsino?»',
  );
  await expect(page.getByRole('button', { name: 'Resolver', exact: true })).toBeVisible();
  await expectAccessibleState(page, testInfo, 'chat resolver saved');
  await page.getByRole('link', { name: 'Ver en Fuentes' }).click();

  await expect(page).toHaveURL(new RegExp(`/campaigns/${campaignId}/sources$`));
  const sources = await request.get(`/api/campaigns/${campaignId}/sources`);
  const saved = ((await sources.json()) as { title: string; knowledgeStatus: string }[]).find(
    (source) => source.title === 'Resolución: ¿Quién mató a Orsino?',
  );
  expect(saved?.knowledgeStatus).toBe('canon');
  await expect(page.getByText('Resolución: ¿Quién mató a Orsino?')).toBeVisible();
});

test('shows a cited fact of the state and leads to Estado', async ({ page, request }, testInfo) => {
  const campaignId = await createCampaign(request, `Chat ${crypto.randomUUID()}`);
  const threadId = await createThread(request, campaignId);

  // E2E has no AI provider, so the answer is served here; the API integration tests cover the citation.
  const at = new Date().toISOString();
  await page.route(`**/api/campaigns/${campaignId}/chat/threads/${threadId}`, (route) =>
    route.fulfill({
      json: {
        id: threadId,
        campaignId,
        title: '¿Dónde está Mirela?',
        createdAt: at,
        lastActivityAt: at,
        turns: [
          {
            id: '00000000-0000-4000-8000-00000000f170',
            ordinal: 1,
            question: '¿Dónde está Mirela?',
            state: 'completed',
            answer: 'Mirela está en Puerto Gris [1].',
            grounding: 'cited',
            contradiction: [1, 2],
            citations: [
              {
                id: '00000000-0000-4000-8000-00000000f171',
                number: 1,
                role: 'cited',
                sourceId: '00000000-0000-4000-8000-00000000f172',
                sourceTitle: 'Sesión 4',
                knowledgeStatus: 'occurred',
                sessionNumber: 4,
                headingPath: ['La posada'],
                startLine: 3,
                endLine: 5,
                text: 'Mirela cerró la posada y se marchó al puerto.',
                fact: {
                  factId: '00000000-0000-4000-8000-00000000f173',
                  entity: 'Mirela Vos',
                  key: 'ubicación',
                  value: 'Puerto Gris',
                  edited: true,
                },
              },
              {
                id: '00000000-0000-4000-8000-00000000f174',
                number: 2,
                role: 'cited',
                sourceId: '00000000-0000-4000-8000-00000000f172',
                sourceTitle: 'S'.repeat(120),
                knowledgeStatus: 'occurred',
                sessionNumber: 4,
                headingPath: [],
                startLine: 6,
                endLine: 6,
                text: 'Dejó una carta.',
                fact: {
                  factId: '00000000-0000-4000-8000-00000000f175',
                  entity: 'Mirela Vos',
                  key: 'carta',
                  value: 'x'.repeat(300),
                  edited: true,
                },
              },
            ],
            errorCode: null,
            createdAt: at,
            completedAt: at,
          },
        ],
      },
    }),
  );

  await page.goto(`/campaigns/${campaignId}/chat/${threadId}`);
  const cited = page
    .getByRole('list', { name: 'Fragmentos citados' })
    .getByRole('listitem')
    .first();
  await expect(cited).toContainText('Dato aceptado');
  await expect(cited).toContainText('Puerto Gris');
  await expect(cited).toContainText('Aceptado de');
  await page.getByRole('button', { name: 'Resolver', exact: true }).click();
  await expectAccessibleState(page, testInfo, 'chat fact citation');
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= document.documentElement.clientWidth,
    ),
  ).toBe(true);

  await page.getByRole('link', { name: 'Ver en Estado: Mirela Vos, ubicación' }).click();
  await expect(page).toHaveURL(new RegExp(`/campaigns/${campaignId}/state$`));
});

test('says when a conversation does not exist', async ({ page, request }, testInfo) => {
  const campaignId = await createCampaign(request, `Chat ${crypto.randomUUID()}`);

  await page.goto(`/campaigns/${campaignId}/chat/00000000-0000-4000-8000-000000000001`);

  await expect(
    page.getByRole('heading', { level: 2, name: 'Conversación no encontrada' }),
  ).toBeVisible();
  await expectAccessibleState(page, testInfo, 'chat thread not found');
});

async function createCampaign(request: APIRequestContext, name: string): Promise<string> {
  const response = await request.post('/api/campaigns', { data: { name } });
  expect(response.status()).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

async function createThread(request: APIRequestContext, campaignId: string): Promise<string> {
  const response = await request.post(`/api/campaigns/${campaignId}/chat/threads`);
  expect(response.status()).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

async function ask(
  request: APIRequestContext,
  campaignId: string,
  threadId: string,
  question: string,
): Promise<void> {
  const response = await request.post(
    `/api/campaigns/${campaignId}/chat/threads/${threadId}/turns`,
    { data: { question } },
  );
  expect(response.status()).toBe(200);
  expect(await response.text()).toContain('event: turn-failed');
}

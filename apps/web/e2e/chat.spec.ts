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

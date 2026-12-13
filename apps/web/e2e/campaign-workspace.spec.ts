import { expect, test } from '@playwright/test';

import { expectAccessibleState } from './support/accessibility';

test('creates a campaign and moves between its workspace sections', async ({ page }, testInfo) => {
  const campaignName = `La Corona de Ceniza ${crypto.randomUUID()}`;

  await page.goto('/campaigns');

  await page.getByLabel('Nombre de la campaña').fill(campaignName);
  const createCampaign = page.waitForResponse(
    (response) =>
      response.url().endsWith('/api/campaigns') && response.request().method() === 'POST',
  );
  await page.getByRole('button', { name: 'Crear campaña' }).click();
  await expect((await createCampaign).status()).toBe(201);

  const campaign = page.getByRole('listitem').filter({ hasText: campaignName });
  await expect(campaign).toBeVisible();
  await expectAccessibleState(page, testInfo, 'campaign list with the new campaign');

  await campaign.getByRole('link', { name: 'Chat' }).click();
  await expect(page).toHaveTitle('Chat — Lorekeeper');
  await expect(page.getByRole('heading', { level: 1, name: campaignName })).toBeVisible();
  await expect(page.getByRole('heading', { level: 2, name: 'Conversaciones' })).toBeVisible();
  await expect(page.getByText('Añade fuentes para consultar esta campaña.')).toBeVisible();
  await expect(page.getByText('Aún no hay conversaciones en esta campaña.')).toBeVisible();
  await expectAccessibleState(page, testInfo, 'empty chat');

  const sections = page.getByRole('navigation', { name: 'Secciones de la campaña' });
  await sections.getByRole('link', { name: 'Fuentes' }).click();
  await expect(page).toHaveTitle('Fuentes — Lorekeeper');
  await expect(page.getByRole('heading', { level: 1, name: campaignName })).toBeVisible();
  await expect(page.getByRole('heading', { level: 2, name: 'Fuentes' })).toBeVisible();
  await expect(page.getByText('Esta campaña aún no tiene fuentes.')).toBeVisible();
  await expect(sections.getByRole('link', { name: 'Fuentes' })).toHaveAttribute(
    'aria-current',
    'page',
  );
  await expectAccessibleState(page, testInfo, 'empty sources');

  await page.getByRole('link', { name: 'Todas las campañas' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Elige tu crónica' })).toBeVisible();
  await expectAccessibleState(page, testInfo, 'campaign list after returning');
});

import { expect, test } from '@playwright/test';

import { expectAccessibleState } from './support/accessibility';

test('shows the campaign selection entry point in Spanish', async ({ page }, testInfo) => {
  await page.goto('/');

  await expect(page.locator('html')).toHaveAttribute('lang', 'es');
  await expect(page.getByRole('heading', { level: 1, name: 'Elige tu crónica' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Crear campaña' })).toBeVisible();
  await expectAccessibleState(page, testInfo, 'campaign selection');
});

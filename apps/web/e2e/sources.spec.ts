import { expect, Page, test } from '@playwright/test';

import { expectAccessibleState } from './support/accessibility';

test('pastes a note, follows it until available, edits it and removes it', async ({
  page,
}, testInfo) => {
  await openNewCampaignSources(page, `Sources ${crypto.randomUUID()}`);
  await page.getByText('Pegar texto').click();

  await page.getByLabel('Título').fill('Sesión 1');
  await page
    .getByLabel('Texto', { exact: true })
    .fill('El barquero cobra dos monedas por cruzar el río.');
  await page.getByLabel('Estado de conocimiento').selectOption({ label: 'Ocurrido' });
  await page.getByRole('button', { name: 'Añadir texto' }).click();

  const row = page.getByRole('article', { name: 'Sesión 1' });
  await expect(row).toBeVisible();
  await expect(row.getByText('Disponible', { exact: true })).toBeVisible({ timeout: 15_000 });
  await expect(page.getByRole('status').filter({ hasText: '«Sesión 1»' })).toHaveText(
    '«Sesión 1»: Disponible.',
  );
  await expectAccessibleState(page, testInfo, 'available source');

  await row.getByRole('button', { name: 'Editar datos' }).click();
  await row.getByLabel('Título').fill('Sesión 1: el río');
  await row.getByRole('button', { name: 'Guardar datos' }).click();
  const renamed = page.getByRole('article', { name: 'Sesión 1: el río' });
  await expect(renamed).toBeVisible();
  await expect(renamed.getByRole('button', { name: 'Editar datos' })).toBeFocused();

  await renamed.getByRole('button', { name: 'Quitar' }).click();
  await expect(renamed.getByText('¿Quitar «Sesión 1: el río»?')).toBeVisible();
  await expectAccessibleState(page, testInfo, 'remove confirmation');
  await renamed.getByRole('button', { name: 'Quitar' }).click();
  await expect(page.getByText('Esta campaña aún no tiene fuentes.')).toBeVisible();
});

test('rejects a paste without a title next to the field', async ({ page }, testInfo) => {
  await openNewCampaignSources(page, `Sources ${crypto.randomUUID()}`);
  await page.getByText('Pegar texto').click();

  await page.getByLabel('Texto', { exact: true }).fill('Texto sin título.');
  await page.getByRole('button', { name: 'Añadir texto' }).click();

  await expect(page.getByLabel('Título')).toHaveAttribute('aria-invalid', 'true');
  await expect(page.getByText('Escribe un título de entre 1 y 120 caracteres.')).toBeVisible();
  await expectAccessibleState(page, testInfo, 'paste field error');
});

test('imports a batch with an invalid file, updates the imported source and removes it', async ({
  page,
}, testInfo) => {
  await openNewCampaignSources(page, `Import ${crypto.randomUUID()}`);

  await page.getByLabel(/Archivos \.md/).setInputFiles([
    {
      name: 'sesion-1.md',
      mimeType: 'text/markdown',
      buffer: Buffer.from('# Sesión 1\n\nLlegan a Puerto Gris.'),
    },
    { name: 'mapa.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.7') },
  ]);
  await expect(
    page.getByText('No se importará: Solo se admiten archivos .md, .markdown y .txt.'),
  ).toBeVisible();
  await expect(page.getByLabel('Título').first()).toHaveValue('Sesión 1');
  await expectAccessibleState(page, testInfo, 'import review');

  await page.getByRole('button', { name: 'Importar 1 archivo' }).click();
  await expect(page.getByText('Importadas: 1. Sin importar: 1.')).toBeVisible();

  const row = page.getByRole('article', { name: 'Sesión 1' });
  await expect(row.getByText('Disponible', { exact: true })).toBeVisible({ timeout: 15_000 });

  await row.getByRole('button', { name: 'Actualizar contenido' }).click();
  await row.getByLabel(/O un archivo/).setInputFiles({
    name: 'sesion-1.md',
    mimeType: 'text/markdown',
    buffer: Buffer.from('# Sesión 1\n\nLlegan a Puerto Gris de noche.'),
  });
  await row.getByRole('button', { name: 'Enviar contenido' }).click();
  await expect(row.getByRole('button', { name: 'Actualizar contenido' })).toBeVisible({
    timeout: 15_000,
  });
  await expect(row.getByText('Disponible', { exact: true })).toBeVisible();

  await row.getByRole('button', { name: 'Quitar' }).click();
  await row.getByRole('button', { name: 'Quitar' }).click();
  await expect(page.getByRole('article', { name: 'Sesión 1' })).toHaveCount(0);
});

async function openNewCampaignSources(page: Page, name: string): Promise<void> {
  await page.goto('/campaigns');
  await page.getByLabel('Nombre de la campaña').fill(name);
  await page.getByRole('button', { name: 'Crear campaña' }).click();
  await page
    .getByRole('listitem')
    .filter({ hasText: name })
    .getByRole('link', { name: 'Fuentes' })
    .click();
  await expect(page.getByRole('heading', { level: 2, name: 'Fuentes' })).toBeVisible();
}

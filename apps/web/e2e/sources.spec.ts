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
  // E2E has no AI provider, so the embedding failure can be announced right after Disponible.
  await expect(page.getByRole('status').filter({ hasText: '«Sesión 1»' })).toHaveText(
    /^«Sesión 1»: (Disponible|Se puede buscar por texto, pero el Chat aún no podrá usarla: .+)\.$/,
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

test('keeps a source available when its embedding fails and offers to retry it', async ({
  page,
}, testInfo) => {
  await openNewCampaignSources(page, `Embedding ${crypto.randomUUID()}`);
  await page.getByText('Pegar texto').click();
  await page.getByLabel('Título').fill('Sesión 2');
  await page.getByLabel('Texto', { exact: true }).fill('Mirela atiende la barra de El Ancla.');
  await page.getByRole('button', { name: 'Añadir texto' }).click();

  const row = page.getByRole('article', { name: 'Sesión 2' });
  const failure = row.getByText(
    'Se puede buscar por texto, pero el Chat aún no podrá usarla: el servicio de IA no está disponible.',
  );
  await expect(failure).toBeVisible({ timeout: 20_000 });
  await expect(row.getByText('Disponible', { exact: true })).toBeVisible();
  await expect(page.getByRole('status').filter({ hasText: '«Sesión 2»' })).toContainText(
    'el servicio de IA no está disponible',
  );
  await expectAccessibleState(page, testInfo, 'failed embedding');

  await page.getByLabel('Buscar en las notas').fill('Mirela');
  await expect(page.getByText('1 fragmento encontrado.')).toBeAttached();
  await page.getByLabel('Buscar en las notas').fill('');

  await row.getByRole('button', { name: 'Reintentar' }).click();
  await expect(failure).toBeHidden();
  await expect(failure).toBeVisible({ timeout: 20_000 });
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
  await page.getByLabel('Buscar en las notas').fill('noche');
  await expect(page.getByRole('link', { name: 'Sesión 1' })).toBeVisible();
  await page.getByRole('button', { name: 'Borrar búsqueda' }).click();

  await row.getByRole('button', { name: 'Quitar' }).click();
  await row.getByRole('button', { name: 'Quitar' }).click();
  await expect(page.getByRole('article', { name: 'Sesión 1' })).toHaveCount(0);
});

test('searches the notes, opens a fragment at its lines and returns to the results', async ({
  page,
}, testInfo) => {
  await openNewCampaignSources(page, `Search ${crypto.randomUUID()}`);
  await page.getByLabel(/Archivos \.md/).setInputFiles({
    name: 'sesion-2.md',
    mimeType: 'text/markdown',
    buffer: Buffer.from(
      '# Sesión 2\n\nIntro.\n\n## El río\n\nTomás paga tres monedas al barquero.\n',
    ),
  });
  await page.getByRole('button', { name: 'Importar 1 archivo' }).click();
  await expect(
    page.getByRole('article', { name: 'Sesión 2' }).getByText('Disponible', { exact: true }),
  ).toBeVisible({ timeout: 15_000 });

  await page.getByLabel('Buscar en las notas').fill('tomas moneda');
  const result = page.getByRole('list', { name: 'Fragmentos encontrados' }).getByRole('listitem');
  await expect(result).toHaveCount(1);
  await expect(result.getByText('Sesión 2 › El río, líneas 5–7')).toBeVisible();
  await expect(page.getByRole('article', { name: 'Sesión 2' })).toHaveCount(0);
  await expectAccessibleState(page, testInfo, 'search results');

  await result.getByRole('link', { name: 'Sesión 2' }).click();
  await expect(page).toHaveURL(/lines=5-7/);
  const fragment = page.getByRole('region', { name: 'Fragmento encontrado: Líneas 5–7' });
  await expect(fragment).toBeFocused();
  await expect(fragment).toContainText('Tomás paga tres monedas al barquero.');
  await expectAccessibleState(page, testInfo, 'fragment');

  await page.getByRole('link', { name: 'Volver a la búsqueda' }).click();
  await expect(page.getByLabel('Buscar en las notas')).toHaveValue('tomas moneda');
  await expect(result).toHaveCount(1);
  await page.getByRole('button', { name: 'Borrar búsqueda' }).click();
  await expect(page.getByRole('article', { name: 'Sesión 2' })).toBeVisible();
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

test('proposes state changes from an occurred note and explains a failed run', async ({
  page,
}, testInfo) => {
  await openNewCampaignSources(page, `State sources ${crypto.randomUUID()}`);
  await page.getByText('Pegar texto').click();
  await page.getByLabel('Título').fill('La posada');
  await page.getByLabel('Texto', { exact: true }).fill('La posadera se muda a Puerto Gris.');
  await page.getByLabel('Estado de conocimiento').selectOption({ label: 'Ocurrido' });
  await page.getByRole('button', { name: 'Añadir texto' }).click();

  const row = page.getByRole('article', { name: 'La posada' });
  await expect(row.getByText(/necesita un número de sesión/)).toBeVisible({ timeout: 15_000 });
  await expectAccessibleState(page, testInfo, 'source without a session');

  await row.getByRole('button', { name: 'Editar datos' }).click();
  await row.getByLabel('Sesión').fill('5');
  await row.getByRole('button', { name: 'Guardar datos' }).click();
  await row.getByRole('button', { name: 'Proponer cambios de estado' }).click();

  // E2E has no AI provider, so the run fails once its attempts are spent.
  await expect(
    row.getByText(/No se pudieron buscar cambios de estado: el servicio de IA no está disponible/),
  ).toHaveCount(2, { timeout: 20_000 });
  await expect(row.getByRole('button', { name: 'Reintentar las propuestas' })).toBeVisible();
  await expectAccessibleState(page, testInfo, 'failed state proposals');
});

test('shows what each source can propose and leads to the pending proposals', async ({
  page,
}, testInfo) => {
  // Sizes, costs and pending proposals need an AI provider or very large notes, so they are served here.
  const proposable: object[] = [];
  await page.route('**/api/campaigns/*/state/sources', async (route) => {
    const listUrl = route.request().url().replace('/state/sources', '/sources');
    const sources = (await (await page.request.get(listUrl)).json()) as { id: string }[];
    await route.fulfill({
      json: {
        sources: sources.map(({ id }, index) => ({ sourceId: id, ...proposable[index] })),
      },
    });
  });
  const base = { publishedBytes: 2_000, estimatedNeurons: 150, run: null, pending: 0 };
  proposable.push(
    { ...base, proposable: 'yes', publishedBytes: 80_412, estimatedNeurons: 2_250 },
    {
      ...base,
      proposable: 'yes',
      run: { state: 'succeeded', errorCode: null, attempts: 1 },
      pending: 3,
    },
    { ...base, proposable: 'too_large', publishedBytes: 300_000, estimatedNeurons: 8_250 },
  );

  await openNewCampaignSources(page, `State sources ${crypto.randomUUID()}`);
  await page.getByText('Pegar texto').click();
  for (const title of ['Sesión 1', 'Sesión 2', 'Sesión 3']) {
    await page.getByLabel('Título').fill(title);
    await page.getByLabel('Texto', { exact: true }).fill(`Notas de ${title}.`);
    await page.getByRole('button', { name: 'Añadir texto' }).click();
    await expect(page.getByRole('article', { name: title })).toBeVisible();
  }

  await expect(page.getByText('Coste aproximado: 2250 neuronas')).toBeVisible();
  await expect(page.getByText(/Divídela en varias fuentes/)).toBeVisible();
  await expectAccessibleState(page, testInfo, 'what sources can propose');
  await page.getByRole('link', { name: '3 propuestas pendientes' }).click();
  await expect(page).toHaveURL(/\/state$/);
});

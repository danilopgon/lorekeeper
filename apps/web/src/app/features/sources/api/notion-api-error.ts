import { sourceErrorMessage, toSourceApiError } from './source-api-error';

/** A failed Notion request, by its stable code (`06`, Notion). */
export interface NotionApiError {
  readonly kind: 'notionError';
  readonly code: string;
}

/** Errors about the root link, shown under its field rather than as an alert. */
export const rootFieldCodes: ReadonlySet<string> = new Set([
  'notion_root_invalid',
  'notion_root_not_page',
  'notion_root_not_accessible',
]);

const shareHint =
  'Compártela con la integración «Lorekeeper» desde «•••» → Conexiones en Notion y comprueba que no está en la papelera.';

const messages: Readonly<Record<string, string>> = {
  notion_not_configured:
    'Esta instalación no tiene integración con Notion. Quien mantiene la instalación la configura.',
  notion_root_invalid: 'Pega el enlace de una página de Notion.',
  notion_root_not_page: 'Ese enlace es una base de datos. Elige una página.',
  notion_root_not_accessible: `No se puede leer la página raíz. ${shareHint}`,
  notion_root_not_configured: 'Guarda primero la página raíz.',
  notion_root_change_unconfirmed: 'Confirma el cambio de raíz para continuar.',
  notion_root_too_large:
    'La raíz tiene más de 500 páginas y no se cambió nada. Divide la campaña en varias raíces.',
  notion_sync_in_progress: 'Ya hay una sincronización en curso. Espera a que termine.',
  notion_unauthorized:
    'Notion rechazó el token de la integración. Quien mantiene la instalación debe revisarlo.',
  notion_unavailable: 'Notion no respondió tras varios intentos. Vuelve a sincronizar más tarde.',
  notion_sync_failed: 'La sincronización falló por un error inesperado.',
  notion_page_id_invalid: 'Esa página de Notion no es válida.',
  notion_exclusion_not_found: 'Esa página ya no está excluida.',
};

/** Spanish copy for a Notion error code, falling back to the shared source copy. */
export function notionErrorMessage(code: string | null | undefined): string {
  return (code && messages[code]) || sourceErrorMessage(code);
}

/** Maps transport and Problem Details failures into a Notion error code. */
export function toNotionApiError(error: unknown): NotionApiError {
  return { kind: 'notionError', code: toSourceApiError(error).code };
}

/** Whether a rejection is a Notion error with this code. */
export function isNotionError(error: unknown, code: string): boolean {
  return (
    typeof error === 'object' &&
    error !== null &&
    (error as Partial<NotionApiError>).kind === 'notionError' &&
    (error as NotionApiError).code === code
  );
}

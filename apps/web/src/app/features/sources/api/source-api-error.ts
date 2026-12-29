import { HttpErrorResponse } from '@angular/common/http';
import { zProblemDetails } from '../../../shared/api/generated/sources/zod.gen';

/** Request fields a source error can be attached to. */
export type SourceField =
  'title' | 'text' | 'category' | 'knowledgeStatus' | 'sessionNumber' | 'content';

/** Typed UI-facing error produced by the Sources API layer. */
export type SourceApiError =
  | { kind: 'fieldError'; code: string; field: SourceField }
  | {
      kind: 'conflict';
      code: 'source_processing' | 'source_retry_unavailable' | 'source_unpublished';
    }
  | { kind: 'notFound'; code: 'source_not_found' | 'campaign_not_found' }
  | { kind: 'recoverableError'; code: string };

const fieldByCode: Readonly<Record<string, SourceField>> = {
  source_title_invalid: 'title',
  source_category_invalid: 'category',
  source_knowledge_status_invalid: 'knowledgeStatus',
  source_session_number_invalid: 'sessionNumber',
  source_empty: 'content',
  source_too_large: 'content',
  source_encoding_invalid: 'content',
  source_file_name_invalid: 'content',
  source_file_type_unsupported: 'content',
  source_content_part_invalid: 'content',
};

const messages: Readonly<Record<string, string>> = {
  source_title_invalid: 'Escribe un título de entre 1 y 120 caracteres.',
  source_category_invalid: 'Elige una categoría de la lista.',
  source_knowledge_status_invalid: 'Elige un estado de conocimiento de la lista.',
  source_session_number_invalid: 'La sesión debe ser un número entero entre 0 y 9999.',
  source_empty: 'El contenido está vacío.',
  source_too_large: 'El contenido supera 1 MiB.',
  source_encoding_invalid: 'El archivo no es texto UTF-8 válido.',
  source_file_name_invalid: 'El nombre del archivo no es válido.',
  source_file_type_unsupported: 'Solo se admiten archivos .md, .markdown y .txt.',
  source_content_part_invalid: 'Envía un archivo o un texto, no ambos.',
  source_content_from_notion:
    'El texto de una fuente de Notion solo cambia al sincronizar. Edita la página en Notion.',
  source_processing: 'Esta fuente aún se está procesando. Espera a que termine para actualizarla.',
  source_retry_unavailable: 'No hay nada que reintentar en esta fuente.',
  source_not_found: 'Esta fuente ya no existe.',
  source_unpublished: 'Esta fuente aún no tiene una versión disponible.',
  source_search_query_invalid: 'Escribe entre 1 y 200 caracteres para buscar.',
  campaign_not_found: 'Esta campaña ya no existe.',
  source_processing_failed: 'No se pudo procesar el contenido.',
  source_processing_unavailable: 'El procesamiento no está disponible ahora mismo.',
  source_embedding_unavailable:
    'Se puede buscar por texto, pero el Chat aún no podrá usarla: el servicio de IA no está disponible.',
  source_embedding_failed:
    'Se puede buscar por texto, pero el Chat aún no podrá usarla: el servicio de IA no aceptó el contenido.',
  network_error: 'Sin conexión con el servidor. Vuelve a intentarlo.',
  payload_too_large: 'El envío es demasiado grande.',
};

const fallbackMessage = 'Algo ha fallado. Vuelve a intentarlo.';

/** Spanish copy for a stable source error or processing error code. */
export function sourceErrorMessage(code: string | null | undefined): string {
  return (code && messages[code]) || fallbackMessage;
}

/** Maps transport and Problem Details failures into UI-facing source errors. */
export function toSourceApiError(error: unknown): SourceApiError {
  if (isSourceApiError(error)) {
    return error;
  }

  if (!(error instanceof HttpErrorResponse)) {
    return { kind: 'recoverableError', code: 'unknown_error' };
  }

  if (error.status === 0) {
    return { kind: 'recoverableError', code: 'network_error' };
  }

  if (error.status === 413) {
    return { kind: 'fieldError', code: 'payload_too_large', field: 'content' };
  }

  const code = zProblemDetails.safeParse(error.error).data?.code;

  if (
    code === 'source_processing' ||
    code === 'source_retry_unavailable' ||
    code === 'source_unpublished'
  ) {
    return { kind: 'conflict', code };
  }

  if (code === 'source_not_found' || code === 'campaign_not_found') {
    return { kind: 'notFound', code };
  }

  const field = code ? fieldByCode[code] : undefined;
  return code && field
    ? { kind: 'fieldError', code, field }
    : { kind: 'recoverableError', code: code ?? 'unknown_error' };
}

function isSourceApiError(value: unknown): value is SourceApiError {
  return (
    typeof value === 'object' &&
    value !== null &&
    !(value instanceof HttpErrorResponse) &&
    'kind' in value &&
    'code' in value
  );
}

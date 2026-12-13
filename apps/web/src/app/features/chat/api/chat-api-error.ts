import { HttpErrorResponse } from '@angular/common/http';
import { zProblemDetails } from '../../../shared/api/generated/chat/zod.gen';

/** Typed UI-facing error produced by the Chat API layer. */
export type ChatApiError =
  | { kind: 'fieldError'; code: 'chat_thread_title_invalid'; field: 'title' }
  | { kind: 'notFound'; code: 'chat_thread_not_found' | 'campaign_not_found' }
  | { kind: 'recoverableError'; code: string };

const messages: Readonly<Record<string, string>> = {
  chat_thread_title_invalid: 'Escribe un título de entre 1 y 120 caracteres.',
  chat_thread_not_found: 'Esta conversación ya no existe.',
  campaign_not_found: 'Esta campaña ya no existe.',
  network_error: 'Sin conexión con el servidor. Vuelve a intentarlo.',
};

const fallbackMessage = 'Algo ha fallado. Vuelve a intentarlo.';

/** Spanish copy for a stable Chat error code. */
export function chatErrorMessage(code: string | null | undefined): string {
  return (code && messages[code]) || fallbackMessage;
}

/** Maps transport and Problem Details failures into UI-facing Chat errors. */
export function toChatApiError(error: unknown): ChatApiError {
  if (isChatApiError(error)) {
    return error;
  }

  if (!(error instanceof HttpErrorResponse)) {
    return { kind: 'recoverableError', code: 'unknown_error' };
  }

  if (error.status === 0) {
    return { kind: 'recoverableError', code: 'network_error' };
  }

  const code = zProblemDetails.safeParse(error.error).data?.code;

  if (code === 'chat_thread_title_invalid') {
    return { kind: 'fieldError', code, field: 'title' };
  }

  if (code === 'chat_thread_not_found' || code === 'campaign_not_found') {
    return { kind: 'notFound', code };
  }

  return { kind: 'recoverableError', code: code ?? 'unknown_error' };
}

function isChatApiError(value: unknown): value is ChatApiError {
  return (
    typeof value === 'object' &&
    value !== null &&
    !(value instanceof HttpErrorResponse) &&
    'kind' in value &&
    'code' in value
  );
}

import { HttpErrorResponse } from '@angular/common/http';
import { zProblemDetails } from '../../../shared/api/generated/state/zod.gen';

/** UI-facing error of the State API: its code, and the code of each request field it names. */
export class StateApiError extends Error {
  /** Keeps the stable code of the failure and those of the fields at fault. */
  constructor(
    readonly code: string,
    readonly fields: Readonly<Record<string, string>> = {},
  ) {
    super(code);
  }
}

const messages: Readonly<Record<string, string>> = {
  state_entity_id_invalid: 'Elige una entidad de la lista.',
  state_entity_name_invalid: 'Escribe un nombre de entre 1 y 120 caracteres.',
  state_entity_alias_invalid: 'Cada alias tiene entre 1 y 120 caracteres.',
  state_entity_kind_invalid: 'Elige un tipo de la lista.',
  state_entity_not_found: 'Esa entidad ya no existe. Elige otra.',
  state_entity_name_conflict:
    'Ya hay una entidad con ese nombre o alias. Elígela en la lista o cambia el nombre.',
  state_fact_key_invalid: 'Escribe una clave de entre 1 y 60 caracteres.',
  state_fact_value_invalid: 'Escribe un valor de entre 1 y 300 caracteres.',
  state_fact_not_found: 'Este dato ya no existe.',
  state_fact_not_flagged: 'Este dato ya no está marcado para revisar.',
  state_fact_not_updated: 'La fuente de este dato no tiene una versión nueva que citar.',
  state_proposal_decided: 'Esta propuesta ya estaba decidida.',
  state_proposal_stale: 'La fuente ha cambiado y esta propuesta ya no vale.',
  state_proposal_not_found: 'Esta propuesta ya no existe.',
  state_source_not_proposable: 'Esta fuente ya no puede proponer cambios de estado.',
  state_source_too_large: 'Esta fuente pasa de 200 KB. Divídela en varias.',
  ai_provider_unavailable: 'El servicio de IA no está disponible ahora mismo.',
  ai_provider_rejected: 'El servicio de IA rechazó la petición.',
  ai_provider_invalid_response: 'El servicio de IA devolvió una respuesta que no se puede usar.',
  ai_response_truncated: 'La respuesta del servicio de IA se cortó antes de terminar.',
  state_proposals_unavailable:
    'No se pudieron buscar cambios de estado: el servicio de IA no está disponible.',
  state_proposals_failed:
    'No se pudieron buscar cambios de estado: el servicio de IA no dio una respuesta válida.',
  source_not_found: 'Esta fuente ya no existe.',
  campaign_not_found: 'Esta campaña ya no existe.',
  network_error: 'Sin conexión con el servidor. Vuelve a intentarlo.',
};

const fallbackMessage = 'Algo ha fallado. Vuelve a intentarlo.';

/** Spanish copy for a stable State error code. */
export function stateErrorMessage(code: string | null | undefined): string {
  return (code && messages[code]) || fallbackMessage;
}

/** Maps transport and Problem Details failures into a `StateApiError`. */
export function toStateApiError(error: unknown): StateApiError {
  if (error instanceof StateApiError) {
    return error;
  }
  if (!(error instanceof HttpErrorResponse)) {
    return new StateApiError('unknown_error');
  }
  if (error.status === 0) {
    return new StateApiError('network_error');
  }

  const problem = zProblemDetails.safeParse(error.error).data;
  const fields = Object.entries(problem?.errors ?? {}).flatMap(([field, codes]) =>
    codes[0] ? [[field, codes[0]] as const] : [],
  );
  return new StateApiError(problem?.code ?? 'unknown_error', Object.fromEntries(fields));
}

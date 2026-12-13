const messages: Readonly<Record<string, string>> = {
  ai_provider_unavailable: 'El servicio de IA no está disponible ahora mismo.',
  ai_provider_rejected: 'El servicio de IA rechazó la pregunta.',
  ai_provider_invalid_response: 'El servicio de IA devolvió una respuesta que no se puede usar.',
  ai_response_truncated: 'La respuesta se cortó antes de terminar.',
  chat_turn_interrupted: 'La respuesta se interrumpió antes de terminar.',
};

/** Spanish copy for why a turn failed; no partial answer is ever shown with it (US-04.7). */
export function turnErrorMessage(code: string | null): string {
  return (code && messages[code]) || 'No se pudo responder a esta pregunta.';
}

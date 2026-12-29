import {
  KnowledgeStatusDto,
  SourceCategoryDto,
  SourceDto,
  SourceOriginDto,
} from '../../../shared/api/generated/sources';
import { sourceErrorMessage } from '../api/source-api-error';

/** What a source row shows about availability and any pending version. */
export interface SourceStatus {
  /** Main state label: En cola, Procesando, Disponible or Error. */
  label: 'En cola' | 'Procesando' | 'Disponible' | 'Error';
  /** A pending update of an available source, shown apart from its availability. */
  pendingUpdate: string | null;
  /**
   * Spanish reason for a failed first version or failed update; otherwise for a failed embedding, which leaves the
   * source available and searchable by text (`12`, 05B).
   */
  error: string | null;
  canRetry: boolean;
  /**
   * Content can be replaced only while nothing is queued or processing, and never for a Notion
   * source, whose text changes only through Sincronizar (`12`).
   */
  canUpdate: boolean;
}

/** Derives the row state from a source representation. */
export function describeSourceStatus(source: SourceDto): SourceStatus {
  const processing = source.processing;
  const failed = processing?.state === 'failed';
  const busy = processing?.state === 'queued' || processing?.state === 'processing';
  const error = failed ? sourceErrorMessage(processing.errorCode) : null;
  const canUpdate = !busy && source.origin !== 'notion';

  if (source.availability === 'available') {
    const embeddingFailed = source.semanticIndex?.state === 'failed';
    return {
      label: 'Disponible',
      pendingUpdate: processing ? pendingUpdateLabel(processing.state) : null,
      error:
        error ?? (embeddingFailed ? sourceErrorMessage(source.semanticIndex?.errorCode) : null),
      canRetry: failed || embeddingFailed,
      canUpdate,
    };
  }

  return {
    label: failed ? 'Error' : processing?.state === 'processing' ? 'Procesando' : 'En cola',
    pendingUpdate: null,
    error,
    canRetry: failed,
    canUpdate,
  };
}

function pendingUpdateLabel(state: 'queued' | 'processing' | 'failed'): string {
  switch (state) {
    case 'queued':
      return 'Actualización en cola';
    case 'processing':
      return 'Procesando actualización';
    case 'failed':
      return 'La actualización falló; sigue disponible la versión anterior';
  }
}

export const categoryOptions: readonly { value: SourceCategoryDto; label: string }[] = [
  { value: 'session_notes', label: 'Notas de sesión' },
  { value: 'preparation', label: 'Preparación' },
  { value: 'characters_places', label: 'Personajes y lugares' },
  { value: 'general_reference', label: 'Referencia general' },
];

export const knowledgeStatusOptions: readonly { value: KnowledgeStatusDto; label: string }[] = [
  { value: 'unknown', label: 'Desconocido' },
  { value: 'preparation', label: 'Preparación' },
  { value: 'occurred', label: 'Ocurrido' },
  { value: 'canon', label: 'Canon' },
];

/** Spanish label of a content category, or `Sin categoría`. */
export function categoryLabel(category: SourceCategoryDto | null): string {
  return categoryOptions.find((option) => option.value === category)?.label ?? 'Sin categoría';
}

/** Spanish label of a knowledge status. */
export function knowledgeStatusLabel(status: KnowledgeStatusDto): string {
  return knowledgeStatusOptions.find((option) => option.value === status)?.label ?? status;
}

/** `Sesión N`, or null when the source has no place in the play order. */
export function sessionLabel(sessionNumber: SourceDto['sessionNumber']): string | null {
  return sessionNumber === null ? null : `Sesión ${sessionNumber}`;
}

/** Spanish label of where a source came from. */
export function originLabel(origin: SourceOriginDto): string {
  switch (origin) {
    case 'file':
      return 'Archivo';
    case 'paste':
      return 'Texto pegado';
    case 'notion':
      return 'Notion';
  }
}

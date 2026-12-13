import { SourceDto } from '../../../shared/api/generated/sources';

/**
 * What Chat can answer from (`12`, Workspace): no notes at all, notes still processing with none
 * available yet, some available while others process, or every note available.
 */
export type EvidenceAvailability = 'none' | 'processing' | 'partial' | 'ready';

/** Classifies the campaign's sources by what Chat can answer from. */
export function evidenceAvailability(sources: readonly SourceDto[]): EvidenceAvailability {
  const available = sources.filter((source) => source.availability === 'available').length;
  if (sources.length === 0) {
    return 'none';
  }
  if (available === 0) {
    return 'processing';
  }
  return available < sources.length ? 'partial' : 'ready';
}

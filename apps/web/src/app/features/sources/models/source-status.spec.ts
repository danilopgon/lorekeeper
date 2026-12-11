import { SourceDto } from '../../../shared/api/generated/sources';
import { describeSourceStatus } from './source-status';

describe('describeSourceStatus', () => {
  it('shows a first version waiting in the queue', () => {
    expect(describeSourceStatus(source({ state: 'queued' }))).toMatchObject({
      label: 'En cola',
      pendingUpdate: null,
      canRetry: false,
      canUpdate: false,
    });
  });

  it('shows a first version being processed', () => {
    expect(describeSourceStatus(source({ state: 'processing' })).label).toBe('Procesando');
  });

  it('shows a failed first version with its reason and Reintentar', () => {
    expect(
      describeSourceStatus(source({ state: 'failed', errorCode: 'source_processing_failed' })),
    ).toMatchObject({
      label: 'Error',
      error: 'No se pudo procesar el contenido.',
      canRetry: true,
      canUpdate: true,
    });
  });

  it('shows an available source with nothing pending', () => {
    expect(describeSourceStatus(source(null, 'available'))).toMatchObject({
      label: 'Disponible',
      pendingUpdate: null,
      error: null,
      canRetry: false,
      canUpdate: true,
    });
  });

  it('keeps an available source available while its update is pending', () => {
    expect(describeSourceStatus(source({ state: 'processing' }, 'available'))).toMatchObject({
      label: 'Disponible',
      pendingUpdate: 'Procesando actualización',
      canUpdate: false,
    });
  });

  it('keeps the previous version available when an update fails', () => {
    expect(
      describeSourceStatus(source({ state: 'failed', errorCode: null }, 'available')),
    ).toMatchObject({
      label: 'Disponible',
      pendingUpdate: 'La actualización falló; sigue disponible la versión anterior',
      error: 'Algo ha fallado. Vuelve a intentarlo.',
      canRetry: true,
    });
  });
});

function source(
  processing: { state: 'queued' | 'processing' | 'failed'; errorCode?: string | null } | null,
  availability: 'available' | 'unavailable' = 'unavailable',
): SourceDto {
  return {
    id: '00000000-0000-0000-0000-000000000001',
    campaignId: '00000000-0000-0000-0000-0000000000aa',
    title: 'Sesión 1',
    origin: 'paste',
    category: null,
    knowledgeStatus: 'unknown',
    availability,
    lastPublishedAt: availability === 'available' ? '2026-12-10T10:00:00Z' : null,
    processing: processing
      ? { state: processing.state, errorCode: processing.errorCode ?? null, attempts: 0 }
      : null,
    createdAt: '2026-12-10T09:00:00Z',
    updatedAt: '2026-12-10T09:00:00Z',
  };
}

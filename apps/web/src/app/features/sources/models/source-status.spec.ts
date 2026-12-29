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

  it('never offers Actualizar contenido for a Notion source', () => {
    expect(describeSourceStatus({ ...source(null, 'available'), origin: 'notion' })).toMatchObject({
      label: 'Disponible',
      canUpdate: false,
    });
    expect(
      describeSourceStatus({
        ...source({ state: 'failed', errorCode: 'source_processing_failed' }),
        origin: 'notion',
      }),
    ).toMatchObject({ canRetry: true, canUpdate: false });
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

  it('keeps a source with a failed embedding available and offers Reintentar', () => {
    const embedded = {
      ...source(null, 'available'),
      semanticIndex: {
        state: 'failed' as const,
        errorCode: 'source_embedding_unavailable',
        attempts: 3,
      },
    };
    expect(describeSourceStatus(embedded)).toMatchObject({
      label: 'Disponible',
      pendingUpdate: null,
      error:
        'Se puede buscar por texto, pero el Chat aún no podrá usarla: el servicio de IA no está disponible.',
      canRetry: true,
      canUpdate: true,
    });
  });

  it('says nothing while the embedding is pending or ready', () => {
    for (const state of ['queued', 'processing', 'ready'] as const) {
      const embedded = {
        ...source(null, 'available'),
        semanticIndex: { state, errorCode: null, attempts: 1 },
      };
      expect(describeSourceStatus(embedded)).toMatchObject({ error: null, canRetry: false });
    }
  });

  it('reports a failed update before a failed embedding', () => {
    const both = {
      ...source({ state: 'failed', errorCode: 'source_processing_failed' }, 'available'),
      semanticIndex: {
        state: 'failed' as const,
        errorCode: 'source_embedding_failed',
        attempts: 1,
      },
    };
    expect(describeSourceStatus(both).error).toBe('No se pudo procesar el contenido.');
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
    sessionNumber: null,
    availability,
    lastPublishedAt: availability === 'available' ? '2026-12-10T10:00:00Z' : null,
    processing: processing
      ? { state: processing.state, errorCode: processing.errorCode ?? null, attempts: 0 }
      : null,
    semanticIndex: null,
    createdAt: '2026-12-10T09:00:00Z',
    updatedAt: '2026-12-10T09:00:00Z',
  };
}

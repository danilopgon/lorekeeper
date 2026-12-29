import { NotionSyncRunDto } from '../../../shared/api/generated/notion';
import {
  describeRunProgress,
  describeWarning,
  formatSyncTime,
  isActiveRun,
  latestRun,
  summarizeRun,
} from './notion-run';

describe('notion run', () => {
  it('reads counts sent as numeric strings', () => {
    expect(describeRunProgress(run({ state: 'reading', pagesRead: '3', pagesFound: '12' }))).toBe(
      'Leyendo páginas: 3 de 12',
    );
  });

  it('treats queued, reading and applying as active', () => {
    expect(['queued', 'reading', 'applying'].map((state) => isActiveRun(run({ state })))).toEqual([
      true,
      true,
      true,
    ]);
    expect(isActiveRun(run({ state: 'failed' }))).toBe(false);
    expect(isActiveRun(null)).toBe(false);
  });

  it('summarizes the non-zero counts with singular and plural labels', () => {
    expect(
      summarizeRun(run({ created: 1, updated: 2, unchanged: 0, removed: 1, empty: 1 })),
    ).toEqual([
      { count: 1, label: 'nueva' },
      { count: 2, label: 'actualizadas' },
      { count: 1, label: 'quitada' },
      { count: 1, label: 'sin texto' },
    ]);
  });

  it('names unsupported blocks in Spanish, unknown types by their name', () => {
    expect(
      describeWarning({
        notionPageId: 'p',
        title: 'T',
        kind: 'unsupported_blocks',
        detail: { bookmark: '1', ai_block: 2 },
      }),
    ).toBe('No se importa: 1 marcador, 2 bloques «ai_block».');
    expect(
      describeWarning({
        notionPageId: 'p',
        title: 'T',
        kind: 'unsupported_blocks',
        detail: { image: 1 },
      }),
    ).toBe('No se importa: 1 imagen. De cada imagen se guarda solo su pie.');
    expect(
      describeWarning({ notionPageId: 'p', title: 'T', kind: 'something_new', detail: null }),
    ).toBe('Notion dio un aviso sobre esta página.');
  });

  it('formats the sync time without the abbreviation dot', () => {
    expect(formatSyncTime('2026-12-23T18:01:10+00:00')).toMatch(/^23 dic 2026, \d{2}:\d{2}$/);
  });

  it('never moves a run back to an older snapshot of itself', () => {
    const finished = run({ state: 'succeeded' });
    const reading = run({ state: 'reading', pagesRead: 5 });

    expect(latestRun(finished, run({ state: 'queued' }))).toBe(finished);
    expect(latestRun(reading, run({ state: 'reading', pagesRead: 4 }))).toBe(reading);
    const ahead = run({ state: 'reading', pagesRead: 6 });
    expect(latestRun(reading, ahead)).toBe(ahead);
    const other = run({ id: 'run-2', state: 'queued' });
    expect(latestRun(finished, other)).toBe(other);
    expect(latestRun(null, reading)).toBe(reading);
    expect(latestRun(reading, run({ state: 'reading', pagesRead: 5 }))).toBe(reading);
  });

  it('follows a retried attempt that starts reading again', () => {
    const applying = run({ state: 'applying', attempts: 1, created: 30 });
    const retryQueued = run({ state: 'queued', attempts: 1 });
    const retryReading = run({ state: 'reading', attempts: 2, pagesRead: 1 });

    expect(latestRun(applying, retryQueued)).toBe(retryQueued);
    expect(latestRun(applying, retryReading)).toBe(retryReading);
    expect(latestRun(retryReading, applying)).toBe(retryReading);
    expect(
      latestRun(run({ state: 'reading', attempts: 1 }), run({ state: 'queued', attempts: 0 })),
    ).toEqual(run({ state: 'reading', attempts: 1 }));
  });

  it('keeps the later of two different runs', () => {
    const older = run({ id: 'run-1', startedAt: '2026-12-23T18:00:00+00:00' });
    const newer = run({ id: 'run-2', startedAt: '2026-12-23T19:00:00+00:00' });
    const queued = run({ id: 'run-3', state: 'queued', attempts: 0, startedAt: null });

    expect(latestRun(newer, older)).toBe(newer);
    expect(latestRun(older, newer)).toBe(newer);
    expect(latestRun(older, queued)).toBe(queued);
    expect(latestRun(queued, older)).toBe(queued);
  });
});

function run(overrides: Record<string, unknown> = {}): NotionSyncRunDto {
  return {
    id: 'run-1',
    state: 'succeeded',
    incomplete: false,
    pagesFound: 1,
    pagesRead: 1,
    created: 0,
    updated: 0,
    unchanged: 0,
    removed: 0,
    excluded: 0,
    empty: 0,
    warnings: [],
    errorCode: null,
    // A first attempt is queued with no attempts yet.
    attempts: overrides['state'] === 'queued' ? 0 : 1,
    startedAt: null,
    finishedAt: null,
    ...overrides,
  } as NotionSyncRunDto;
}

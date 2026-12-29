import { NotionSyncRunDto, NotionSyncWarningDto } from '../../../shared/api/generated/notion';

/** The API sends integers as numbers or numeric strings. */
export type ApiInt = number | string;

/** Reads an API integer as a number. */
export function toCount(value: ApiInt): number {
  return typeof value === 'number' ? value : Number(value);
}

/** A run that is queued, reading or applying; while one is, Sincronizar is unavailable. */
export function isActiveRun(run: NotionSyncRunDto | null | undefined): boolean {
  return run?.state === 'queued' || run?.state === 'reading' || run?.state === 'applying';
}

const stateOrder: Readonly<Record<NotionSyncRunDto['state'], number>> = {
  queued: 0,
  reading: 1,
  applying: 2,
  succeeded: 3,
  failed: 3,
};

function progressOf(run: NotionSyncRunDto): number {
  return [
    run.pagesRead,
    run.created,
    run.updated,
    run.unchanged,
    run.removed,
    run.excluded,
    run.empty,
  ].reduce<number>((sum, value) => sum + toCount(value), 0);
}

/** A queued run waits for its next attempt, so a retry queued after a failure sorts after it. */
function attemptOf(run: NotionSyncRunDto): number {
  return toCount(run.attempts) + (run.state === 'queued' ? 1 : 0);
}

/** The later of two different runs; one not started yet (`startedAt` null) is the newer. */
function laterRun(current: NotionSyncRunDto, incoming: NotionSyncRunDto): NotionSyncRunDto {
  if (incoming.startedAt === null || current.startedAt === null) {
    return incoming.startedAt === null ? incoming : current;
  }
  return Date.parse(incoming.startedAt) >= Date.parse(current.startedAt) ? incoming : current;
}

/**
 * The run to show when `incoming` arrives over `current`. A snapshot of the same run never moves
 * it back: within an attempt its state only advances and its counts only grow, and a retried
 * attempt starts reading again (`03`). An identical snapshot keeps `current`.
 */
export function latestRun(
  current: NotionSyncRunDto | null | undefined,
  incoming: NotionSyncRunDto,
): NotionSyncRunDto {
  if (!current) {
    return incoming;
  }
  if (current.id !== incoming.id) {
    return laterRun(current, incoming);
  }
  const order = [
    attemptOf(incoming) - attemptOf(current),
    stateOrder[incoming.state] - stateOrder[current.state],
    progressOf(incoming) - progressOf(current),
  ].find((difference) => difference !== 0);
  return order !== undefined && order > 0 ? incoming : current;
}

/** Progress of an active run in words, as `12` describes it. */
export function describeRunProgress(run: NotionSyncRunDto): string {
  switch (run.state) {
    case 'queued':
      return 'En cola.';
    case 'reading':
      return `Leyendo páginas: ${toCount(run.pagesRead)} de ${toCount(run.pagesFound)}`;
    case 'applying':
      return 'Aplicando cambios';
    default:
      return '';
  }
}

/** One count of the last sync's summary, e.g. `{ count: 3, label: 'nuevas' }`. */
export interface RunCount {
  readonly count: number;
  readonly label: string;
}

const summaryLabels: readonly [keyof NotionSyncRunDto, string, string][] = [
  ['created', 'nueva', 'nuevas'],
  ['updated', 'actualizada', 'actualizadas'],
  ['unchanged', 'sin cambios', 'sin cambios'],
  ['removed', 'quitada', 'quitadas'],
  ['excluded', 'excluida', 'excluidas'],
  ['empty', 'sin texto', 'sin texto'],
];

/** The non-zero page counts of a finished run, in a fixed order. */
export function summarizeRun(run: NotionSyncRunDto): RunCount[] {
  return summaryLabels
    .map(([key, one, many]) => {
      const count = toCount(run[key] as ApiInt);
      return { count, label: count === 1 ? one : many };
    })
    .filter((item) => item.count > 0);
}

const blockNames: Readonly<Record<string, readonly [string, string]>> = {
  image: ['imagen', 'imágenes'],
  equation: ['ecuación', 'ecuaciones'],
  file: ['archivo', 'archivos'],
  pdf: ['PDF', 'PDF'],
  video: ['vídeo', 'vídeos'],
  audio: ['audio', 'audios'],
  embed: ['contenido incrustado', 'contenidos incrustados'],
  bookmark: ['marcador', 'marcadores'],
  link_preview: ['vista previa de enlace', 'vistas previas de enlace'],
};

function blockCount(type: string, count: number): string {
  const [one, many] = blockNames[type] ?? [`bloque «${type}»`, `bloques «${type}»`];
  return `${count} ${count === 1 ? one : many}`;
}

/** What a sync warning means for that page, in one sentence. */
export function describeWarning(warning: NotionSyncWarningDto): string {
  switch (warning.kind) {
    case 'unsupported_blocks': {
      const detail = Object.entries(warning.detail ?? {}).map(
        ([type, count]) => [type, toCount(count)] as const,
      );
      const parts = detail.map(([type, count]) => blockCount(type, count)).join(', ');
      const caption = detail.some(([type]) => type === 'image')
        ? ' De cada imagen se guarda solo su pie.'
        : '';
      return `No se importa: ${parts}.${caption}`;
    }
    case 'too_large':
      return 'Tiene más de 1 MiB de texto y no se importó. Divide la página.';
    case 'became_empty':
      return 'Se ha quedado sin texto; se conserva el texto anterior.';
    case 'source_processing':
      return 'Su fuente se estaba procesando; se actualizará en la próxima sincronización.';
    case 'unreadable':
      return 'No se pudo leer; se conserva su fuente.';
    case 'database_unreadable':
      return 'Notion no devuelve esta base de datos ni sus filas, como pasa con una vista enlazada. Se ha saltado y sus fuentes se conservan.';
    case 'synced_block_unreadable':
      return 'Tiene un bloque sincronizado cuyo original no está compartido con la integración. Se ha saltado.';
    default:
      return 'Notion dio un aviso sobre esta página.';
  }
}

const syncTimeFormat = new Intl.DateTimeFormat('es', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
});

/** Local date and time of a sync, e.g. `29 dic 2026, 14:05`. */
export function formatSyncTime(isoTimestamp: string): string {
  return syncTimeFormat.format(new Date(isoTimestamp)).replace('.', '');
}

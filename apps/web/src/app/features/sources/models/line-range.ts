/** An inclusive, 1-based range of lines of a source's text. */
export interface LineRange {
  start: number;
  end: number;
}

/** Parses `start-end` (or a single line) from a URL; anything else is no range. */
export function parseLineRange(value: string | null | undefined): LineRange | undefined {
  const match = /^(\d{1,7})(?:-(\d{1,7}))?$/.exec(value ?? '');
  if (!match) {
    return undefined;
  }
  const start = Number(match[1]);
  const end = Number(match[2] ?? match[1]);
  return start >= 1 && end >= start ? { start, end } : undefined;
}

/** The lines of a text as the server numbers them: split on `\n`, without the line break or a `\r`. */
export function splitLines(text: string): string[] {
  const lines = text.split('\n').map((line) => (line.endsWith('\r') ? line.slice(0, -1) : line));
  return text.endsWith('\n') ? lines.slice(0, -1) : lines;
}

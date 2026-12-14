/** Longest source title the server accepts (`03`, Source). */
export const maxSourceTitleLength = 120;

const prefix = 'Resolución: ';

/**
 * The title Resolver proposes for a canon resolution (`12`): «Resolución: » plus the question on one line. When that is too long it
 * is cut at the last space that leaves room for «…», or at a character boundary when there is none, never inside a
 * surrogate pair.
 */
export function resolutionTitle(question: string): string {
  const full = prefix + question.trim().replace(/\s+/g, ' ');
  if (full.length <= maxSourceTitleLength) {
    return full;
  }

  const room = maxSourceTitleLength - 1;
  const space = full.lastIndexOf(' ', room);
  let cut = space > prefix.length ? space : room;
  if (isHighSurrogate(full.charCodeAt(cut - 1))) {
    cut -= 1;
  }
  return `${full.slice(0, cut).trimEnd()}…`;
}

function isHighSurrogate(code: number): boolean {
  return code >= 0xd800 && code <= 0xdbff;
}

/** A piece of an answer: plain text, or the marker of a cited fragment. */
export type AnswerSegment = { kind: 'text'; text: string } | { kind: 'citation'; number: number };

const marker = /\[(\d{1,3})\]/g;

/**
 * Splits an answer into text and citation markers. The answer is model output, so it is only ever
 * rendered as text; a marker becomes a citation only when that number is one of the turn's
 * citations, otherwise it stays as text.
 */
export function splitAnswer(answer: string, citedNumbers: ReadonlySet<number>): AnswerSegment[] {
  const segments: AnswerSegment[] = [];
  let last = 0;

  for (const match of answer.matchAll(marker)) {
    const number = Number(match[1]);
    if (!citedNumbers.has(number)) {
      continue;
    }
    if (match.index > last) {
      segments.push({ kind: 'text', text: answer.slice(last, match.index) });
    }
    segments.push({ kind: 'citation', number });
    last = match.index + match[0].length;
  }

  if (last < answer.length) {
    segments.push({ kind: 'text', text: answer.slice(last) });
  }

  return segments;
}

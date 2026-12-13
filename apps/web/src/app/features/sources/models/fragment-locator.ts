/** Where a fragment sits in its source: `El río › El vado, líneas 5–7`, or `Línea 3` without headings. */
export function fragmentLocator(
  headingPath: readonly string[],
  startLine: number | string,
  endLine: number | string,
): string {
  const lines =
    Number(startLine) === Number(endLine) ? `línea ${startLine}` : `líneas ${startLine}–${endLine}`;
  return headingPath.length > 0
    ? `${headingPath.join(' › ')}, ${lines}`
    : lines.charAt(0).toUpperCase() + lines.slice(1);
}

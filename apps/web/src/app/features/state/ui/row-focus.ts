/** Whether focus is in the row, or nowhere because the row or its control went away. */
export function holdsFocus(row: HTMLElement): boolean {
  const active = document.activeElement;
  return !active || active === document.body || row.contains(active);
}

/**
 * Moves focus to the next row's heading, or the previous one's, before a row disappears; to the
 * section heading when it was the last. Focus that the GM moved elsewhere stays there.
 * @param row The row about to go away.
 * @param heading Selector of the focusable heading each row of its kind has.
 */
export function moveFocusOut(row: HTMLElement, heading: string): void {
  if (!holdsFocus(row)) {
    return;
  }
  const own = row.querySelector<HTMLElement>(heading);
  // A row inside closed details cannot take focus; browsers without the check try anyway.
  const all = [...document.querySelectorAll<HTMLElement>(heading)].filter(
    (candidate) => candidate === own || (candidate.checkVisibility?.() ?? true),
  );
  const index = own ? all.indexOf(own) : -1;
  const neighbour = index < 0 ? undefined : (all[index + 1] ?? all[index - 1]);
  (neighbour ?? document.getElementById('workspace-section-heading'))?.focus();
}

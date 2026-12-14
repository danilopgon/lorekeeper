import { maxSourceTitleLength, resolutionTitle } from './resolution-title';

describe('resolutionTitle', () => {
  it('prefixes the trimmed question', () => {
    expect(resolutionTitle('  ¿Está vivo Tomás?  ')).toBe('Resolución: ¿Está vivo Tomás?');
  });

  it('keeps the title on one line', () => {
    expect(resolutionTitle('¿Quién\n  mató\ta Orsino?')).toBe('Resolución: ¿Quién mató a Orsino?');
  });

  it('keeps a title of exactly 120 characters and cuts one of 121', () => {
    const fits = 'a'.repeat(maxSourceTitleLength - 'Resolución: '.length);

    expect(resolutionTitle(fits)).toHaveLength(maxSourceTitleLength);
    expect(resolutionTitle(`${fits}b`)).toBe(`Resolución: ${'a'.repeat(107)}…`);
  });

  it('cuts at a space just before the limit', () => {
    const question = `${'a'.repeat(106)} bbbbbb`;

    expect(resolutionTitle(question)).toBe(`Resolución: ${'a'.repeat(106)}…`);
  });

  it('cuts a long question at the last space that leaves room for the ellipsis', () => {
    const title = resolutionTitle(`¿${'palabra '.repeat(20)}fin?`);

    expect(title.length).toBeLessThanOrEqual(maxSourceTitleLength);
    expect(title.endsWith('palabra…')).toBe(true);
  });

  it('cuts at a character when there is no space, never inside a surrogate pair', () => {
    const title = resolutionTitle('🐉'.repeat(80));

    expect(title.length).toBeLessThanOrEqual(maxSourceTitleLength);
    expect(title.endsWith('🐉…')).toBe(true);
  });
});

import { maxSourceTitleLength, resolutionTitle } from './resolution-title';

describe('resolutionTitle', () => {
  it('prefixes the trimmed question', () => {
    expect(resolutionTitle('  ¿Está vivo Tomás?  ')).toBe('Resolución: ¿Está vivo Tomás?');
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

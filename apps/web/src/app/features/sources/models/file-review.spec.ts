import { maxFileBytes, proposeTitle, reviewFile } from './file-review';

describe('reviewFile', () => {
  it('proposes the first heading as title and hashes the text without BOM', async () => {
    const reviewed = await reviewFile(file('sesion-3.md', '﻿# Sesión 3 — La carta\n\nTexto.'));

    expect(reviewed).toEqual({
      valid: true,
      fileName: 'sesion-3.md',
      format: 'markdown',
      proposedTitle: 'Sesión 3 — La carta',
      hash: await sha256('# Sesión 3 — La carta\n\nTexto.'),
    });
  });

  it('uses the file name for text files and Markdown without headings', async () => {
    expect(await reviewFile(file('notas.txt', '# no es Markdown'))).toMatchObject({
      format: 'text',
      proposedTitle: 'notas',
    });
    expect(await reviewFile(file('mapa.markdown', 'solo texto'))).toMatchObject({
      proposedTitle: 'mapa',
    });
  });

  it('rejects unsupported, oversized, non UTF-8 and empty files', async () => {
    expect(await reviewFile(file('mapa.pdf', 'x'))).toMatchObject({ problem: 'unsupported' });
    expect(await reviewFile(file('big.md', 'a'.repeat(maxFileBytes + 1)))).toMatchObject({
      problem: 'tooLarge',
    });
    expect(
      await reviewFile(new File([new Uint8Array([0x23, 0x20, 0xff, 0xfe])], 'bad.md')),
    ).toMatchObject({ problem: 'encoding' });
    expect(await reviewFile(file('nul.txt', 'a\u0000b'))).toMatchObject({ problem: 'encoding' });
    expect(await reviewFile(file('blank.txt', ' \n\t'))).toMatchObject({ problem: 'empty' });
    expect(await reviewFile(file('fm.md', '---\nsession: 1\n---\n\n'))).toMatchObject({
      problem: 'empty',
    });
  });

  it('treats whitespace and frontmatter as the server does', async () => {
    expect(await reviewFile(file('nel.txt', '\u0085'))).toMatchObject({ problem: 'empty' });
    expect((await reviewFile(file('zwnbsp.txt', '\uFEFF\uFEFF'))).valid).toBe(true);
    expect(await reviewFile(file('fm.md', '--- \nk: v\n--- \n'))).toMatchObject({
      problem: 'empty',
    });
    expect(await reviewFile(file('crlf.md', '---\r\nk: v\r\n---\r\n\r\n'))).toMatchObject({
      problem: 'empty',
    });
  });

  it('accepts a file of exactly 1 MiB plus a BOM', async () => {
    const reviewed = await reviewFile(file('max.txt', '﻿' + 'a'.repeat(1024 * 1024)));
    expect(reviewed.valid).toBe(true);
  });
});

describe('proposeTitle', () => {
  it('skips frontmatter-free code fences and closing hashes', () => {
    expect(proposeTitle('x.md', '```\n# no\n```\n## Sí ##\n')).toBe('Sí');
  });

  it('follows fence length and inline code spans like the server', () => {
    expect(proposeTitle('x.md', '````\n# no\n```\n# todavía no\n````\n# Sí')).toBe('Sí');
    expect(proposeTitle('x.md', '```js```\n# Título')).toBe('Título');
    expect(proposeTitle('x.md', '#\n# ##\n# Real')).toBe('Real');
  });

  it('cuts long titles to 120 characters', () => {
    expect([...proposeTitle('x.md', `# ${'á'.repeat(130)}`)]).toHaveLength(120);
  });
});

function file(name: string, text: string): File {
  return new File([text], name);
}

async function sha256(text: string): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text));
  return [...new Uint8Array(digest)].map((byte) => byte.toString(16).padStart(2, '0')).join('');
}

/** Largest accepted file: 1 MiB of text plus an optional UTF-8 BOM (`03`). */
export const maxFileBytes = 1024 * 1024 + 3;
/** Most files one import may carry (`06`). */
export const maxBatchFiles = 50;
export const maxTitleLength = 120;

const supportedExtensions = ['.md', '.markdown', '.txt'] as const;

/** Why a selected file cannot be imported, in the order the server checks (`06`). */
export type FileProblem = 'unsupported' | 'tooLarge' | 'encoding' | 'empty';

/** A selected file after the browser has read and checked it. */
export type ReviewedFile =
  | { valid: false; fileName: string; problem: FileProblem }
  | {
      valid: true;
      fileName: string;
      format: 'markdown' | 'text';
      proposedTitle: string;
      /** SHA-256 of the text without BOM, lowercase hex, as `03` defines `contentHash`. */
      hash: string;
    };

const problemMessages: Readonly<Record<FileProblem, string>> = {
  unsupported: 'Solo se admiten archivos .md, .markdown y .txt.',
  tooLarge: 'El archivo supera 1 MiB.',
  encoding: 'El archivo no es texto UTF-8 válido.',
  empty: 'El archivo está vacío.',
};

/** Spanish reason for a file problem. */
export function fileProblemMessage(problem: FileProblem): string {
  return problemMessages[problem];
}

/** Reads and checks one selected file; nothing is sent to the server. */
export async function reviewFile(file: File): Promise<ReviewedFile> {
  const fileName = file.name;
  const extension = extensionOf(fileName);
  if (!extension) {
    return { valid: false, fileName, problem: 'unsupported' };
  }
  if (file.size > maxFileBytes) {
    return { valid: false, fileName, problem: 'tooLarge' };
  }

  const bytes: Uint8Array<ArrayBuffer> = new Uint8Array(await file.arrayBuffer());
  const withoutBom = hasBom(bytes) ? bytes.subarray(3) : bytes;
  if (withoutBom.length > maxFileBytes - 3) {
    return { valid: false, fileName, problem: 'tooLarge' };
  }

  let text: string;
  try {
    text = new TextDecoder('utf-8', { fatal: true, ignoreBOM: true }).decode(withoutBom);
  } catch {
    return { valid: false, fileName, problem: 'encoding' };
  }
  if (text.includes('\u0000')) {
    return { valid: false, fileName, problem: 'encoding' };
  }

  const format = extension === '.txt' ? 'text' : 'markdown';
  const body = format === 'markdown' ? withoutFrontmatter(text) : text;
  if (isBlankNet(body)) {
    return { valid: false, fileName, problem: 'empty' };
  }

  return {
    valid: true,
    fileName,
    format,
    proposedTitle: proposeTitle(fileName, format === 'markdown' ? body : null),
    hash: await sha256Hex(withoutBom),
  };
}

/** First Markdown heading outside code fences, otherwise the file name without extension. */
export function proposeTitle(fileName: string, markdown: string | null): string {
  const heading = markdown ? firstHeading(markdown) : undefined;
  const title = trimNet(heading ?? fileName.replace(/\.(md|markdown|txt)$/i, ''));
  return [...title].slice(0, maxTitleLength).join('');
}

// The same CommonMark subset as the server's MarkdownSyntax: ATX headings and fenced code blocks.
const atxHeading = /^ {0,3}#{1,6}(?:[ \t]+(.*))?$/;
const closingHashes = /(?:^|[ \t]+)#+[ \t]*$/;
const fenceOpening = /^ {0,3}(`{3,}|~{3,})(.*)$/;
const fenceClosing = /^ {0,3}(`{3,}|~{3,})[ \t]*$/;

function firstHeading(markdown: string): string | undefined {
  let fence: string | undefined;
  for (const line of lines(markdown)) {
    if (fence !== undefined) {
      const closing = fenceClosing.exec(line);
      if (closing && closing[1][0] === fence[0] && closing[1].length >= fence.length) {
        fence = undefined;
      }
      continue;
    }
    const opening = fenceOpening.exec(line);
    if (opening && !(opening[1][0] === '`' && opening[2].includes('`'))) {
      fence = opening[1];
      continue;
    }
    const heading = atxHeading.exec(line);
    const text = heading ? trimNet((heading[1] ?? '').replace(closingHashes, '')) : '';
    if (text !== '') {
      return text;
    }
  }
  return undefined;
}

/** Drops YAML frontmatter: line 1 is `---` and a later line is `---` or `...`, ignoring trailing whitespace. */
function withoutFrontmatter(text: string): string {
  const all = lines(text);
  if (all.length < 2 || trimEndNet(all[0]) !== '---') {
    return text;
  }
  const end = all.findIndex(
    (line, index) => index > 0 && ['---', '...'].includes(trimEndNet(line)),
  );
  return end === -1 ? text : all.slice(end + 1).join('\n');
}

/** Lines split on `\n` without their line break, like the server's SourceLines. */
function lines(text: string): string[] {
  return text.split('\n').map((line) => (line.endsWith('\r') ? line.slice(0, -1) : line));
}

// .NET `char.IsWhiteSpace`, which the server uses: unlike JavaScript `\s` it includes U+0085
// and excludes U+FEFF.
const netWhitespace =
  '\\t\\n\\v\\f\\r \\u0085\\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000';
const leadingWhitespace = new RegExp(`^[${netWhitespace}]+`);
const trailingWhitespace = new RegExp(`[${netWhitespace}]+$`);

/** Whether the text is empty or whitespace only, as .NET `string.IsNullOrWhiteSpace`. */
export function isBlankNet(text: string): boolean {
  return trimNet(text) === '';
}

/** Trims .NET whitespace, as the server's `string.Trim()`. */
export function trimNet(text: string): string {
  return trimEndNet(text).replace(leadingWhitespace, '');
}

function trimEndNet(text: string): string {
  return text.replace(trailingWhitespace, '');
}

function extensionOf(fileName: string): (typeof supportedExtensions)[number] | undefined {
  const lower = fileName.toLowerCase();
  return supportedExtensions.find((extension) => lower.endsWith(extension));
}

function hasBom(bytes: Uint8Array): boolean {
  return bytes.length >= 3 && bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf;
}

async function sha256Hex(bytes: Uint8Array<ArrayBuffer>): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', bytes);
  return [...new Uint8Array(digest)].map((byte) => byte.toString(16).padStart(2, '0')).join('');
}

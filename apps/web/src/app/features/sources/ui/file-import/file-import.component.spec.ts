import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SourceDto } from '../../../../shared/api/generated/sources';
import { SourceListStore } from '../../state/source-list.store';
import { FileImportComponent } from './file-import.component';

const campaignId = '00000000-0000-0000-0000-0000000000aa';
const sourcesUrl = `/api/campaigns/${campaignId}/sources`;

describe('FileImportComponent', () => {
  let fixture: ComponentFixture<FileImportComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [FileImportComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), SourceListStore],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(FileImportComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.componentRef.setInput('campaignName', 'Ash Crown');
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('refuses more than 50 files and says the limit', async () => {
    select(Array.from({ length: 51 }, (_, index) => file(`n${index}.md`, '# Nota')));
    await settle();

    expect(text()).toContain('Elige como máximo 50 archivos a la vez; has elegido 51.');
    expect(text()).not.toContain('Destino');
  });

  it('reviews files in the browser: invalid ones are not sent and duplicates are excluded', async () => {
    select([
      file('sesion-3.md', '# Sesión 3\n\nLa carta.'),
      file('mapa.pdf', '%PDF'),
      file('repetida.txt', 'Ya importada.'),
    ]);

    const matches = await expectRequest('POST', `${sourcesUrl}/content-matches`);
    const hashes = (matches.request.body as { hashes: string[] }).hashes;
    expect(hashes).toHaveLength(2);
    matches.flush({ matches: [{ hash: hashes[1], sourceId: 'x', title: 'Notas viejas' }] });
    await settle();

    expect(text()).toContain('Destino: Ash Crown');
    expect(input('#import-title-0').value).toBe('Sesión 3');
    expect(text()).toContain('No se importará: Solo se admiten archivos .md, .markdown y .txt.');
    expect(text()).toContain('Mismo contenido que «Notas viejas» en esta campaña.');
    expect(checkbox(2).checked).toBe(false);
    expect(button('Importar 1 archivo')).toBeTruthy();
  });

  it('imports the included files and shows each outcome', async () => {
    select([file('a.md', '# A\n\nUno.'), file('b.md', '# B\n\nDos.')]);
    (await expectRequest('POST', `${sourcesUrl}/content-matches`)).flush({ matches: [] });
    await settle();
    selectOption('#import-knowledge-1', 'occurred');

    button('Importar 2 archivos').click();
    const request = await expectRequest('POST', `${sourcesUrl}/imports`);
    const form = request.request.body as FormData;
    expect(form.getAll('files').map((part) => (part as File).name)).toEqual(['a.md', 'b.md']);
    expect(JSON.parse(form.get('metadata') as string)).toEqual([
      { title: 'A', category: null, knowledgeStatus: 'unknown' },
      { title: 'B', category: null, knowledgeStatus: 'occurred' },
    ]);
    request.flush(
      {
        items: [
          { index: 0, fileName: 'a.md', outcome: 'accepted', source: source(), errorCode: null },
          {
            index: 1,
            fileName: 'b.md',
            outcome: 'rejected',
            source: null,
            errorCode: 'source_title_invalid',
          },
        ],
      },
      { status: 202, statusText: 'Accepted' },
    );
    await settle();

    expect(text()).toContain('Importadas: 1. Sin importar: 1.');
    expect(document.activeElement?.id).toBe('import-summary');
    expect(text()).toContain('A: Importada.');
    expect(text()).toContain('B: Escribe un título de entre 1 y 120 caracteres.');
    button('Importar más archivos').click();
    await settle();
    expect(document.activeElement?.id).toBe('import-files');
  });

  it('hides Cancelar while the import runs', async () => {
    select([file('a.md', '# A\n\nUno.')]);
    (await expectRequest('POST', `${sourcesUrl}/content-matches`)).flush({ matches: [] });
    await settle();

    button('Importar 1 archivo').click();
    await settle();
    expect(buttons()).not.toContain('Cancelar');
    expect(buttons()).toContain('Importando…');
    (await expectRequest('POST', `${sourcesUrl}/imports`)).flush({ items: [] });
    await settle();
  });

  it('excludes every file when the duplicate check fails until it is checked again', async () => {
    select([file('a.md', '# A\n\nUno.')]);
    (await expectRequest('POST', `${sourcesUrl}/content-matches`)).flush(null, {
      status: 0,
      statusText: 'Unknown Error',
    });
    await settle();

    expect(text()).toContain('No se pudo comprobar si hay duplicados');
    expect(checkbox(0).checked).toBe(false);
    expect(button('Importar 0 archivos').getAttribute('aria-disabled')).toBe('true');

    button('Volver a comprobar').click();
    (await expectRequest('POST', `${sourcesUrl}/content-matches`)).flush({ matches: [] });
    await settle();

    expect(text()).not.toContain('No se pudo comprobar si hay duplicados');
    expect(checkbox(0).checked).toBe(true);
  });

  it('asks for a title before sending a file without one', async () => {
    select([file('.md', 'Texto sin encabezado.')]);
    (await expectRequest('POST', `${sourcesUrl}/content-matches`)).flush({ matches: [] });
    await settle();

    button('Importar 1 archivo').click();
    await settle();

    const title = input('#import-title-0');
    expect(title.getAttribute('aria-invalid')).toBe('true');
    expect(element(`#${title.getAttribute('aria-describedby')}`).textContent).toContain(
      'Escribe un título de entre 1 y 120 caracteres.',
    );
    expect(document.activeElement).toBe(title);
  });

  it('keeps the review when the import request fails', async () => {
    select([file('a.md', '# A\n\nUno.')]);
    (await expectRequest('POST', `${sourcesUrl}/content-matches`)).flush({ matches: [] });
    await settle();

    button('Importar 1 archivo').click();
    (await expectRequest('POST', `${sourcesUrl}/imports`)).flush(null, {
      status: 0,
      statusText: 'Unknown Error',
    });
    await settle();

    expect(text()).toContain('Sin conexión con el servidor. Vuelve a intentarlo.');
    expect(button('Importar 1 archivo')).toBeTruthy();
  });

  async function expectRequest(method: string, url: string): Promise<TestRequest> {
    let request: TestRequest | undefined;
    await vi.waitFor(() => {
      request = http.expectOne({ method, url });
    });
    return request!;
  }

  async function settle(): Promise<void> {
    for (let i = 0; i < 3; i++) {
      await new Promise((resolve) => setTimeout(resolve));
      fixture.detectChanges();
      await fixture.whenStable();
    }
  }

  function select(files: File[]): void {
    const field = element<HTMLInputElement>('#import-files');
    Object.defineProperty(field, 'files', { value: files, configurable: true });
    field.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  function selectOption(selector: string, value: string): void {
    const field = element<HTMLSelectElement>(selector);
    field.value = value;
    field.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  function element<T extends Element = HTMLElement>(selector: string): T {
    const found = (fixture.nativeElement as HTMLElement).querySelector<T>(selector);
    if (!found) {
      throw new Error(`No element for ${selector}`);
    }
    return found;
  }

  function input(selector: string): HTMLInputElement {
    return element<HTMLInputElement>(selector);
  }

  function checkbox(index: number): HTMLInputElement {
    return element<HTMLInputElement>(`#import-include-${index}`);
  }

  function button(label: string): HTMLButtonElement {
    const found = [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')].find(
      (candidate) => candidate.textContent?.trim() === label,
    );
    if (!found) {
      throw new Error(`No button ${label}`);
    }
    return found;
  }

  function buttons(): string[] {
    return [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')].map(
      (candidate) => candidate.textContent?.trim() ?? '',
    );
  }

  function text(): string {
    return (fixture.nativeElement as HTMLElement).textContent?.replace(/\s+/g, ' ') ?? '';
  }
});

function file(name: string, content: string): File {
  return new File([content], name);
}

function source(): SourceDto {
  return {
    id: '00000000-0000-0000-0000-000000000001',
    campaignId,
    title: 'A',
    origin: 'file',
    category: null,
    knowledgeStatus: 'unknown',
    sessionNumber: null,
    availability: 'unavailable',
    lastPublishedAt: null,
    processing: { state: 'queued', errorCode: null, attempts: 0 },
    semanticIndex: null,
    createdAt: '2026-12-10T09:00:00Z',
    updatedAt: '2026-12-10T09:00:00Z',
  };
}

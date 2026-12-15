import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SourceTextDto } from '../../../../shared/api/generated/sources';
import { SourceInspectComponent } from './source-inspect.component';

const campaignId = '00000000-0000-0000-0000-0000000000aa';
const sourceId = '00000000-0000-0000-0000-000000000001';
const textUrl = `/api/campaigns/${campaignId}/sources/${sourceId}/text`;

describe('SourceInspectComponent', () => {
  let fixture: ComponentFixture<SourceInspectComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SourceInspectComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SourceInspectComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.componentRef.setInput('sourceId', sourceId);
  });

  afterEach(() => http.verify());

  it('numbers every line, marks the fragment and moves focus to it', async () => {
    show('3-4', 'tomas');
    (await expectText()).flush(sourceText());
    await settle();

    const fragment = element('#inspect-fragment');
    expect(fragment.getAttribute('aria-label')).toBe('Fragmento encontrado: Líneas 3–4');
    expect(fragment.textContent).toContain('Tomás cruza el río.');
    expect(fragment.textContent).toContain('Paga tres monedas.');
    expect(fragment.textContent).not.toContain('# Sesión 2');
    expect(document.activeElement).toBe(fragment);
    expect(text()).toContain('Líneas 3–4');
    const back = element<HTMLAnchorElement>('a');
    expect(back.textContent).toContain('Volver a la búsqueda');
    expect(back.getAttribute('href')).toBe(`/campaigns/${campaignId}/sources?q=tomas`);
  });

  it('leads back to the conversation whose citation opened it', async () => {
    show('3-4', null);
    fixture.componentRef.setInput('thread', 't1');
    (await expectText()).flush(sourceText());
    await settle();

    expect(element('#inspect-fragment').getAttribute('aria-label')).toBe(
      'Fragmento de la cita: Líneas 3–4',
    );
    const back = element<HTMLAnchorElement>('a');
    expect(back.textContent).toContain('Volver a la conversación');
    expect(back.getAttribute('href')).toBe(`/campaigns/${campaignId}/chat/t1`);
  });

  it('leads back to the state whose citation opened it', async () => {
    show('3-4', null);
    fixture.componentRef.setInput('fromState', true);
    (await expectText()).flush(sourceText());
    await settle();

    expect(element('#inspect-fragment').getAttribute('aria-label')).toBe(
      'Fragmento de la cita: Líneas 3–4',
    );
    const back = element<HTMLAnchorElement>('a');
    expect(back.textContent).toContain('Volver al estado');
    expect(back.getAttribute('href')).toBe(`/campaigns/${campaignId}/state`);
  });

  it('does not mark lines that are no longer a fragment, and says the source changed', async () => {
    show('2-4', null);
    (await expectText()).flush(sourceText());
    await settle();

    expect((fixture.nativeElement as HTMLElement).querySelector('#inspect-fragment')).toBeNull();
    expect(text()).toContain('La fuente ha cambiado desde la búsqueda');
    expect(element('a').textContent).toContain('Volver a las fuentes');
  });

  it('does not mark the same lines when the cited chunk was replaced by a new version', async () => {
    show('3-4', null, 'c-old');
    (await expectText()).flush(sourceText());
    await settle();

    expect((fixture.nativeElement as HTMLElement).querySelector('#inspect-fragment')).toBeNull();
    expect(text()).toContain('La fuente ha cambiado desde la búsqueda');
  });

  it('says when the source no longer exists or has nothing published', async () => {
    show('1-1', null);
    (await expectText()).flush(
      { code: 'source_not_found' },
      { status: 404, statusText: 'Not Found' },
    );
    await settle();
    expect(element('[role="alert"]').textContent).toContain('Esta fuente ya no existe.');
    expect(text()).not.toContain('Volver a cargar');

    fixture.componentRef.setInput('sourceId', '00000000-0000-0000-0000-000000000002');
    fixture.detectChanges();
    let request: TestRequest | undefined;
    await vi.waitFor(() => {
      request = http.expectOne((candidate) => candidate.url.endsWith('000000000002/text'));
    });
    request!.flush({ code: 'source_unpublished' }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(element('[role="alert"]').textContent).toContain(
      'Esta fuente aún no tiene una versión disponible.',
    );
  });

  it('offers to load again after a connection failure', async () => {
    show(null, null);
    (await expectText()).flush(null, { status: 0, statusText: 'Unknown Error' });
    await settle();

    expect(text()).toContain('Sin conexión con el servidor.');
    [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')]
      .find((button) => button.textContent?.includes('Volver a cargar'))!
      .click();
    (await expectText()).flush(sourceText());
    await settle();
    expect(element('h2').textContent).toContain('Sesión 2');
    expect(document.activeElement).toBe(element('#inspect-heading'));
  });

  function show(lines: string | null, query: string | null, chunk: string | null = 'c1'): void {
    fixture.componentRef.setInput('lines', lines);
    fixture.componentRef.setInput('chunk', chunk);
    fixture.componentRef.setInput('query', query);
    fixture.detectChanges();
  }

  async function expectText(): Promise<TestRequest> {
    let request: TestRequest | undefined;
    await vi.waitFor(() => {
      request = http.expectOne(textUrl);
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

  function element<T extends Element = HTMLElement>(selector: string): T {
    const found = (fixture.nativeElement as HTMLElement).querySelector<T>(selector);
    if (!found) {
      throw new Error(`No element for ${selector}`);
    }
    return found;
  }

  function text(): string {
    return (fixture.nativeElement as HTMLElement).textContent ?? '';
  }
});

function sourceText(): SourceTextDto {
  return {
    source: {
      id: sourceId,
      campaignId,
      title: 'Sesión 2',
      origin: 'file',
      category: null,
      knowledgeStatus: 'occurred',
      sessionNumber: null,
      availability: 'available',
      lastPublishedAt: '2026-12-10T09:00:00Z',
      processing: null,
      semanticIndex: null,
      createdAt: '2026-12-10T09:00:00Z',
      updatedAt: '2026-12-10T09:00:00Z',
    },
    text: '# Sesión 2\n\nTomás cruza el río.\nPaga tres monedas.\n',
    chunks: [{ id: 'c1', headingPath: ['Sesión 2'], startLine: 3, endLine: 4 }],
  };
}

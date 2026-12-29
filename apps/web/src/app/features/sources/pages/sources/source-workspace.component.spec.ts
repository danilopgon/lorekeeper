import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SourceDto } from '../../../../shared/api/generated/sources';
import { SOURCE_EVENT_SOURCE_FACTORY, SourceEventSource } from '../../api/source-events';
import { STATE_EVENT_SOURCE_FACTORY } from '../../../state/api/state-events';
import { SourceWorkspaceComponent } from './source-workspace.component';

const campaignId = '00000000-0000-0000-0000-0000000000aa';
const listUrl = `/api/campaigns/${campaignId}/sources`;
const stateSourcesUrl = `/api/campaigns/${campaignId}/state/sources`;

describe('SourceWorkspaceComponent', () => {
  let fixture: ComponentFixture<SourceWorkspaceComponent>;
  let http: HttpTestingController;
  let stream: FakeStream;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SourceWorkspaceComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: SOURCE_EVENT_SOURCE_FACTORY,
          useValue: () => (stream = new FakeStream()),
        },
        { provide: STATE_EVENT_SOURCE_FACTORY, useValue: () => new FakeStream() },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SourceWorkspaceComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.componentRef.setInput('campaignName', 'Ash Crown');
    fixture.detectChanges();
  });

  afterEach(() => {
    // What sources can propose loads beside the list; only the tests about it answer.
    http.match(stateSourcesUrl);
    http.verify();
  });

  it('loads what each source can propose and asks again when a source changes', async () => {
    await flushList([source({ title: 'Sesión 1', state: 'processing' })]);
    http.match(stateSourcesUrl).forEach((request) => request.flush({ sources: [] }));
    await settle();
    http.match(stateSourcesUrl).forEach((request) => request.flush({ sources: [] }));
    await settle();

    stream.emit('source-changed', source({ title: 'Sesión 1' }));
    await settle();
    http.expectOne(stateSourcesUrl).flush({
      sources: [
        {
          sourceId,
          proposable: 'yes',
          publishedBytes: 2000,
          estimatedNeurons: 150,
          run: null,
          pending: 0,
        },
      ],
    });
    await settle();

    expect(buttons()).toContain('Proponer cambios de estado');
  });

  it('keeps the list when what sources can propose cannot be loaded', async () => {
    await flushList([source({ title: 'Sesión 1' })]);
    // The list's own change asks for one more load after the first.
    for (let load = 0; load < 2; load++) {
      http
        .match(stateSourcesUrl)
        .forEach((request) => request.flush(null, { status: 500, statusText: 'Error' }));
      await settle();
    }
    http.expectNone(stateSourcesUrl);

    expect(rowText()).toContain('Disponible');
    expect(buttons()).not.toContain('Proponer cambios de estado');
    expect(text()).toContain('No se pudo comprobar qué fuentes pueden proponer');

    click('Volver a comprobar');
    http.expectOne(stateSourcesUrl).flush({ sources: [] });
    await settle();
    expect(text()).not.toContain('No se pudo comprobar');
  });

  it('shows loading, then the empty state with file import open', async () => {
    expect(text()).toContain('Cargando fuentes…');

    await flushList([]);

    expect(text()).toContain('Esta campaña aún no tiene fuentes.');
    expect(element<HTMLDetailsElement>('details').open).toBe(true);
    expect(element('details summary').textContent).toContain('Importar archivos');
    expect((fixture.nativeElement as HTMLElement).querySelector('.folio')).toBeNull();
  });

  it('shows a load error with a way to load again', async () => {
    http.expectOne(listUrl).flush(null, { status: 0, statusText: 'Unknown Error' });
    await settle();

    expect(text()).toContain('No se pudieron cargar las fuentes.');
    click('Volver a cargar');
    await flushList([source({ title: 'Sesión 1' })]);
    expect(text()).toContain('Sesión 1');
  });

  it('shows each state in text and updates it live, announcing the change', async () => {
    await flushList([source({ title: 'Sesión 1', state: 'queued' })]);
    expect(rowText()).toContain('En cola');

    stream.emit('source-changed', source({ title: 'Sesión 1', state: 'processing' }));
    await settle();
    expect(rowText()).toContain('Procesando');

    stream.emit('source-changed', source({ title: 'Sesión 1' }));
    await settle();
    expect(rowText()).toContain('Disponible');
    expect(element('[aria-live="polite"]').textContent).toContain('«Sesión 1»: Disponible.');
  });

  it('shows a pending update apart from the available version', async () => {
    await flushList([source({ title: 'Sesión 1', state: 'processing', available: true })]);

    expect(rowText()).toContain('Disponible');
    expect(rowText()).toContain('Procesando actualización');
    expect(buttons()).not.toContain('Actualizar contenido');
  });

  it('pastes text and lists the queued source', async () => {
    await flushList([]);
    openPaste();

    type('#paste-title', 'Sesión 2');
    type('#paste-text', 'El barquero cobra dos monedas.');
    submit('details:has(#paste-title) form');
    const request = http.expectOne({ method: 'POST', url: `${listUrl}/pastes` });
    expect(request.request.body).toEqual({
      title: 'Sesión 2',
      text: 'El barquero cobra dos monedas.',
      category: null,
      knowledgeStatus: 'unknown',
    });
    request.flush(source({ title: 'Sesión 2', state: 'queued' }), {
      status: 202,
      statusText: 'Accepted',
    });
    await settle();

    expect(rowText()).toContain('Sesión 2');
    expect(rowText()).toContain('En cola');
    expect(element<HTMLInputElement>('#paste-title').value).toBe('');
    expect(element<HTMLDetailsElement>('details:has(#paste-title)').open).toBe(true);
    expect(document.activeElement?.id).toBe('paste-title');
  });

  it('keeps text typed while a paste was being sent', async () => {
    await flushList([]);
    openPaste();

    type('#paste-title', 'Sesión 2');
    type('#paste-text', 'Primera nota.');
    submit('details:has(#paste-title) form');
    type('#paste-text', 'Segunda nota en curso.');
    http.expectOne(`${listUrl}/pastes`).flush(source({ title: 'Sesión 2', state: 'queued' }), {
      status: 202,
      statusText: 'Accepted',
    });
    await settle();

    expect(element<HTMLTextAreaElement>('#paste-text').value).toBe('Segunda nota en curso.');
  });

  it('shows a field error next to the field that failed', async () => {
    await flushList([]);
    openPaste();

    submit('details:has(#paste-title) form');
    http
      .expectOne(`${listUrl}/pastes`)
      .flush({ code: 'source_title_invalid' }, { status: 400, statusText: 'Bad Request' });
    await settle();

    const title = element<HTMLInputElement>('#paste-title');
    expect(title.getAttribute('aria-invalid')).toBe('true');
    expect(element(`#${title.getAttribute('aria-describedby')}`).textContent).toContain(
      'Escribe un título de entre 1 y 120 caracteres.',
    );
  });

  it('places an oversized text error next to the text field', async () => {
    await flushList([]);
    openPaste();

    type('#paste-title', 'Sesión 3');
    type('#paste-text', 'x');
    submit('details:has(#paste-title) form');
    http
      .expectOne(`${listUrl}/pastes`)
      .flush({ code: 'source_too_large' }, { status: 400, statusText: 'Bad Request' });
    await settle();

    const field = element('#paste-text');
    expect(field.getAttribute('aria-invalid')).toBe('true');
    expect(element(`#${field.getAttribute('aria-describedby')}`).textContent).toContain(
      'El contenido supera 1 MiB.',
    );
  });

  it('says when the list could not be refreshed', async () => {
    await flushList([source({ title: 'Sesión 1' })]);

    stream.onopen?.(new Event('open'));
    http.expectOne(listUrl).flush(null, { status: 0, statusText: 'Unknown Error' });
    await settle();

    expect(text()).toContain('No se pudo actualizar la lista; puede no estar al día.');
    expect(rowText()).toContain('Sesión 1');
  });

  it('keeps a failed update apart from the available version and retries it', async () => {
    await flushList([
      source({
        title: 'Sesión 1',
        state: 'failed',
        available: true,
        errorCode: 'source_too_large',
      }),
    ]);
    expect(rowText()).toContain('Disponible');
    expect(rowText()).toContain('La actualización falló; sigue disponible la versión anterior');
    expect(rowText()).toContain('El contenido supera 1 MiB.');

    click('Reintentar');
    http
      .expectOne({ method: 'POST', url: `${listUrl}/${sourceId}/retry` })
      .flush(source({ title: 'Sesión 1', state: 'queued', available: true }), {
        status: 202,
        statusText: 'Accepted',
      });
    await settle();

    expect(rowText()).toContain('Actualización en cola');
    expect(document.activeElement?.tagName).toBe('H3');
  });

  it('keeps a source with a failed embedding available and retries the embedding', async () => {
    await flushList([source({ title: 'Sesión 1', available: true, embedding: 'failed' })]);
    expect(rowText()).toContain('Disponible');
    expect(rowText()).toContain(
      'Se puede buscar por texto, pero el Chat aún no podrá usarla: el servicio de IA no está disponible.',
    );

    click('Reintentar');
    http
      .expectOne({ method: 'POST', url: `${listUrl}/${sourceId}/retry` })
      .flush(source({ title: 'Sesión 1', available: true, embedding: 'queued' }), {
        status: 202,
        statusText: 'Accepted',
      });
    await settle();

    expect(rowText()).not.toContain('el servicio de IA no está disponible');
    expect(buttons()).not.toContain('Reintentar');
  });

  it('shows a title error from the edit form next to the title field', async () => {
    await flushList([source({ title: 'Sesión 1' })]);

    click('Editar datos');
    await settle();
    type(`#edit-title-${sourceId}`, '');
    submit('app-source-row form');
    http
      .expectOne({ method: 'PATCH', url: `${listUrl}/${sourceId}` })
      .flush({ code: 'source_title_invalid' }, { status: 400, statusText: 'Bad Request' });
    await settle();

    const title = element(`#edit-title-${sourceId}`);
    expect(title.getAttribute('aria-invalid')).toBe('true');
    expect(element(`#${title.getAttribute('aria-describedby')}`).textContent).toContain(
      'Escribe un título de entre 1 y 120 caracteres.',
    );
  });

  it('retries a failed source', async () => {
    await flushList([
      source({ title: 'Sesión 1', state: 'failed', errorCode: 'source_processing_failed' }),
    ]);
    expect(rowText()).toContain('No se pudo procesar el contenido.');

    click('Reintentar');
    http
      .expectOne({ method: 'POST', url: `${listUrl}/${sourceId}/retry` })
      .flush(source({ title: 'Sesión 1', state: 'queued' }), {
        status: 202,
        statusText: 'Accepted',
      });
    await settle();

    expect(rowText()).toContain('En cola');
    expect(buttons()).not.toContain('Reintentar');
  });

  it('edits metadata and returns focus to the action that opened the form', async () => {
    await flushList([source({ title: 'Sesión 1' })]);

    click('Editar datos');
    await settle();
    expect(document.activeElement?.id).toBe(`edit-title-${sourceId}`);
    type(`#edit-title-${sourceId}`, 'Sesión 1: el puerto');
    submit('app-source-row form');
    const request = http.expectOne({ method: 'PATCH', url: `${listUrl}/${sourceId}` });
    expect(request.request.body).toEqual({
      title: 'Sesión 1: el puerto',
      category: null,
      knowledgeStatus: 'unknown',
      sessionNumber: null,
    });
    request.flush(source({ title: 'Sesión 1: el puerto' }));
    await settle();

    expect(rowText()).toContain('Sesión 1: el puerto');
    expect((document.activeElement as HTMLElement | null)?.textContent?.trim()).toBe(
      'Editar datos',
    );
  });

  it('marks a source as canon, sets its session and shows both in the row', async () => {
    await flushList([source({ title: 'Resolución', sessionNumber: 3 })]);
    expect(rowText()).toContain('Sesión 3');

    click('Editar datos');
    await settle();
    expect(element<HTMLInputElement>(`#edit-session-${sourceId}`).value).toBe('3');
    choose(`#edit-knowledge-${sourceId}`, 'canon');
    type(`#edit-session-${sourceId}`, '4');
    submit('app-source-row form');
    const request = http.expectOne({ method: 'PATCH', url: `${listUrl}/${sourceId}` });
    expect(request.request.body).toEqual({
      title: 'Resolución',
      category: null,
      knowledgeStatus: 'canon',
      sessionNumber: 4,
    });
    request.flush({
      ...source({ title: 'Resolución', sessionNumber: 4 }),
      knowledgeStatus: 'canon',
    });
    await settle();

    expect(rowText()).toContain('Canon');
    expect(rowText()).toContain('Sesión 4');
  });

  it('keeps the edit form open with the session error next to its field', async () => {
    await flushList([source({ title: 'Notas' })]);

    click('Editar datos');
    await settle();
    type(`#edit-session-${sourceId}`, '2.5');
    submit('app-source-row form');
    http.expectNone({ method: 'PATCH', url: `${listUrl}/${sourceId}` });
    expect(element(`#edit-session-error-${sourceId}`).textContent).toContain('entre 0 y 9999');
    expect(element(`#edit-session-${sourceId}`).getAttribute('aria-invalid')).toBe('true');

    const field = element<HTMLInputElement>(`#edit-session-${sourceId}`);
    type(`#edit-session-${sourceId}`, '');
    Object.defineProperty(field, 'validity', { configurable: true, value: { badInput: true } });
    submit('app-source-row form');
    http.expectNone({ method: 'PATCH', url: `${listUrl}/${sourceId}` });
    delete (field as { validity?: ValidityState }).validity;

    type(`#edit-session-${sourceId}`, '10000');
    submit('app-source-row form');
    http.expectOne({ method: 'PATCH', url: `${listUrl}/${sourceId}` }).flush(
      {
        status: 400,
        code: 'source_session_number_invalid',
        errors: { sessionNumber: ['source_session_number_invalid'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle();

    expect(element(`#edit-session-error-${sourceId}`).textContent).toContain('entre 0 y 9999');
  });

  it('says nothing changed when the new content equals the published one', async () => {
    await flushList([source({ title: 'Sesión 1' })]);

    click('Actualizar contenido');
    await settle();
    type(`#update-text-${sourceId}`, 'Mismo texto');
    submit('app-source-row form');
    const request = http.expectOne({ method: 'PUT', url: `${listUrl}/${sourceId}/content` });
    expect((request.request.body as FormData).get('text')).toBe('Mismo texto');
    request.flush(source({ title: 'Sesión 1' }), { status: 200, statusText: 'OK' });
    await settle();

    expect(rowText()).toContain('El contenido es igual al publicado; no ha cambiado nada.');
  });

  it('removes a source while it is processing and moves focus to the section heading', async () => {
    await flushList([source({ title: 'Sesión 1', state: 'processing' })]);

    click('Quitar');
    await settle();
    expect(rowText()).toContain('¿Quitar «Sesión 1»?');
    click('Quitar');
    http
      .expectOne({ method: 'DELETE', url: `${listUrl}/${sourceId}` })
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();

    expect(text()).toContain('Esta campaña aún no tiene fuentes.');
    expect(document.activeElement?.id).toBe('workspace-section-heading');
  });

  it('offers a Notion source no content update and says removing it excludes its page', async () => {
    await flushList([{ ...source({ title: 'Ciudad de Varn' }), origin: 'notion' }]);

    expect(rowText()).toContain('Notion ·');
    expect(buttons()).not.toContain('Actualizar contenido');
    click('Editar datos');
    await settle();
    expect(rowText()).toContain('Sincronizar dejará de escribirlos desde Notion.');
    expect(element('app-source-row button[type="submit"]').getAttribute('aria-describedby')).toBe(
      `edit-notion-note-${sourceId}`,
    );
    click('Cancelar');
    await settle();
    click('Quitar');
    await settle();

    expect(rowText()).toContain(
      'La página no se volverá a importar hasta que la incluyas de nuevo desde la vista de Notion.',
    );
  });

  it('shows neither Notion note for a pasted source', async () => {
    await flushList([source({ title: 'Sesión 1' })]);

    click('Editar datos');
    await settle();
    expect(rowText()).not.toContain('Notion');
    click('Cancelar');
    await settle();
    click('Quitar');
    await settle();

    expect(rowText()).not.toContain('Notion');
  });

  it('ignores events of another campaign', async () => {
    await flushList([]);

    stream.emit('source-changed', {
      ...source({ title: 'Ajena' }),
      campaignId: '00000000-0000-0000-0000-0000000000bb',
    });
    await settle();

    expect(text()).not.toContain('Ajena');
  });

  it('replaces the page below the search box with results while there is search text', async () => {
    await flushList([source({ title: 'Sesión 1' })]);

    type('#source-search', 'faro');
    expect(text()).not.toContain('Importar archivos');
    expect(text()).not.toContain('Sesión 1');
    let search: ReturnType<HttpTestingController['expectOne']> | undefined;
    await vi.waitFor(() => {
      search = http.expectOne((request) => request.url === `${listUrl}/search`);
    });
    search!.flush({ results: [] });
    await settle();
    expect(text()).toContain('Ningún fragmento coincide con «faro».');

    click('Borrar búsqueda');
    await settle();
    expect(text()).toContain('Sesión 1');
    expect(text()).toContain('Importar archivos');
  });

  async function flushList(sources: SourceDto[]): Promise<void> {
    http.expectOne({ method: 'GET', url: listUrl }).flush(sources);
    await settle();
  }

  async function settle(): Promise<void> {
    for (let i = 0; i < 2; i++) {
      await new Promise((resolve) => setTimeout(resolve));
      fixture.detectChanges();
      await fixture.whenStable();
    }
    fixture.detectChanges();
  }

  function openPaste(): void {
    const details = element<HTMLDetailsElement>('details:has(#paste-title)');
    details.open = true;
    details.dispatchEvent(new Event('toggle'));
    fixture.detectChanges();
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

  function rowText(): string {
    return element('app-source-row').textContent ?? '';
  }

  function buttons(): string[] {
    return [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')].map(
      (button) => button.textContent?.trim() ?? '',
    );
  }

  function click(label: string): void {
    const button = [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')]
      .filter((candidate) => candidate.textContent?.trim() === label)
      .at(-1);
    if (!button) {
      throw new Error(`No button ${label}`);
    }
    button.click();
    fixture.detectChanges();
  }

  function type(selector: string, value: string): void {
    const field = element<HTMLInputElement | HTMLTextAreaElement>(selector);
    field.value = value;
    field.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function choose(selector: string, value: string): void {
    const field = element<HTMLSelectElement>(selector);
    field.value = value;
    field.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  function submit(selector: string): void {
    element<HTMLFormElement>(selector).dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  }
});

const sourceId = '00000000-0000-0000-0000-000000000001';

function source(options: {
  title: string;
  state?: 'queued' | 'processing' | 'failed';
  errorCode?: string;
  available?: boolean;
  embedding?: 'queued' | 'ready' | 'failed';
  sessionNumber?: number;
}): SourceDto {
  const available = options.available ?? !options.state;
  return {
    id: sourceId,
    campaignId,
    title: options.title,
    origin: 'paste',
    category: null,
    knowledgeStatus: 'unknown',
    sessionNumber: options.sessionNumber ?? null,
    availability: available ? 'available' : 'unavailable',
    lastPublishedAt: available ? '2026-12-10T10:00:00Z' : null,
    processing: options.state
      ? { state: options.state, errorCode: options.errorCode ?? null, attempts: 0 }
      : null,
    semanticIndex: options.embedding
      ? {
          state: options.embedding,
          errorCode: options.embedding === 'failed' ? 'source_embedding_unavailable' : null,
          attempts: options.embedding === 'failed' ? 3 : 1,
        }
      : null,
    createdAt: '2026-12-10T09:00:00Z',
    updatedAt: '2026-12-10T09:00:00Z',
  };
}

class FakeStream implements SourceEventSource {
  readyState = 1;
  onopen: ((event: Event) => void) | null = null;
  onerror: ((event: Event) => void) | null = null;
  private readonly listeners = new Map<string, ((event: MessageEvent<string>) => void)[]>();

  addEventListener(type: string, listener: (event: MessageEvent<string>) => void): void {
    this.listeners.set(type, [...(this.listeners.get(type) ?? []), listener]);
  }

  close(): void {
    this.readyState = 2;
  }

  emit(type: string, data: unknown): void {
    for (const listener of this.listeners.get(type) ?? []) {
      listener(new MessageEvent(type, { data: JSON.stringify(data) }));
    }
  }
}

import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NotionDto, NotionSyncRunDto } from '../../../../shared/api/generated/notion';
import { SourceDto } from '../../../../shared/api/generated/sources';
import { SOURCE_EVENT_SOURCE_FACTORY, SourceEventSource } from '../../api/source-events';
import { SourceListStore } from '../../state/source-list.store';
import { NotionViewComponent, notionReviewPrompt } from './notion-view.component';

const campaignId = '00000000-0000-0000-0000-0000000000aa';
const notionUrl = `/api/campaigns/${campaignId}/notion`;
const sourcesUrl = `/api/campaigns/${campaignId}/sources`;
const pageId = '11111111-1111-1111-1111-111111111111';
const otherPageId = '22222222-2222-2222-2222-222222222222';

describe('NotionViewComponent', () => {
  let fixture: ComponentFixture<NotionViewComponent>;
  let http: HttpTestingController;
  let stream: FakeStream;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [NotionViewComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        SourceListStore,
        { provide: SOURCE_EVENT_SOURCE_FACTORY, useValue: () => (stream = new FakeStream()) },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(SourceListStore).start(campaignId);
    http.expectOne(sourcesUrl).flush([]);
    fixture = TestBed.createComponent(NotionViewComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.match(sourcesUrl);
    http.verify();
  });

  it('says that the installation has no Notion integration and offers nothing else', async () => {
    expect(text()).toContain('Cargando Notion…');
    await flushNotion(notion({ tokenConfigured: false, root: null }));

    expect(text()).toContain('Esta instalación no tiene integración con Notion.');
    expect(buttons()).toEqual([]);
    expect(element('input')).toBeNull();
  });

  it('shows a load error with a way to load again', async () => {
    http.expectOne(notionUrl).flush(null, { status: 500, statusText: 'Error' });
    await settle();

    expect(text()).toContain('No se pudo cargar la conexión con Notion.');
    click('Volver a cargar');
    await flushNotion(notion({ root: null }));
    expect(text()).toContain('Página raíz');
  });

  it('saves a root link, starts its sync and shows the progress', async () => {
    await flushNotion(notion({ root: null, lastRun: null }));
    expect(text()).toContain('«•••» → Conexiones');
    expect(buttons()).toEqual(['Guardar y sincronizar', 'Copiar mensaje']);

    type('#notion-root-page', 'https://www.notion.so/Campana-' + pageId.replaceAll('-', ''));
    submit();
    const request = http.expectOne(notionUrl + '/root');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      page: 'https://www.notion.so/Campana-' + pageId.replaceAll('-', ''),
      confirm: false,
    });
    request.flush(notion({ lastRun: run({ state: 'queued' }) }));
    await settle();

    expect(text()).toContain('Campaña');
    expect(element('a')?.getAttribute('href')).toBe('https://www.notion.so/campana');
    expect(text()).toContain('En cola.');
    expect(announcement()).toBe('Sincronización con Notion en cola.');
    expect(document.activeElement?.id).toBe('notion-sync-heading');

    stream.emit('notion-sync-changed', run({ state: 'reading', pagesFound: 12, pagesRead: 3 }));
    await settle();
    expect(text()).toContain('Leyendo páginas: 3 de 12');
    expect(text()).toContain('Puedes salir de esta pantalla');
    expect(syncButton().getAttribute('aria-disabled')).toBe('true');
    expect(syncButton().textContent).toContain('Sincronizando…');

    stream.emit('notion-sync-changed', run({ state: 'applying' }));
    await settle();
    expect(text()).toContain('Aplicando cambios');
    expect(announcement()).toBe('Aplicando los cambios de Notion.');
  });

  it('shows the field error of a root that cannot be used', async () => {
    await flushNotion(notion({ root: null, lastRun: null }));

    type('#notion-root-page', 'https://www.notion.so/base');
    submit();
    http
      .expectOne(notionUrl + '/root')
      .flush({ code: 'notion_root_not_page' }, { status: 409, statusText: 'Conflict' });
    await settle();

    const input = element('#notion-root-page')!;
    expect(input.getAttribute('aria-invalid')).toBe('true');
    expect(input.getAttribute('aria-describedby')).toContain('notion-root-error');
    expect(element('#notion-root-error')?.textContent).toContain(
      'Ese enlace es una base de datos. Elige una página.',
    );
    expect((input as HTMLInputElement).value).toBe('https://www.notion.so/base');
  });

  it('asks before changing a root that has Notion sources, and sends the confirmation', async () => {
    await flushNotion(notion({ sourceCount: 42 }));

    click('Cambiar raíz');
    await settle();
    expect(element('#notion-change-root')?.getAttribute('aria-expanded')).toBe('true');
    expect(document.activeElement?.id).toBe('notion-root-page');
    type('#notion-root-page', otherPageId);
    submit();
    http
      .expectOne(notionUrl + '/root')
      .flush({ code: 'notion_root_change_unconfirmed' }, { status: 409, statusText: 'Conflict' });
    await settle();
    http.expectOne(notionUrl).flush(notion({ sourceCount: 42 }));
    await settle();

    expect(text()).toContain(
      'Hay 42 fuentes de Notion. Las que no estén bajo la nueva raíz se quitarán al sincronizar.',
    );
    expect(document.activeElement?.id).toBe('notion-confirm-change');

    click('Cancelar');
    expect(text()).not.toContain('Hay 42 fuentes');
    expect(document.activeElement?.id).toBe('notion-root-submit');

    submit();
    http
      .expectOne(notionUrl + '/root')
      .flush({ code: 'notion_root_change_unconfirmed' }, { status: 409, statusText: 'Conflict' });
    await settle();
    http.expectOne(notionUrl).flush(notion({ sourceCount: 42 }));
    await settle();
    click('Cambiar y sincronizar');
    const confirmed = http.expectOne(notionUrl + '/root');
    expect(confirmed.request.body).toEqual({ page: otherPageId, confirm: true });
    confirmed.flush(
      notion({ root: { pageId: otherPageId, title: 'Otra', url: 'https://www.notion.so/otra' } }),
    );
    await settle();

    expect(text()).toContain('Otra');
    expect(element('#notion-root-page')).toBeNull();
  });

  it('closes the root change with Cancelar and returns focus to Cambiar raíz', async () => {
    await flushNotion(notion());

    click('Cambiar raíz');
    click('Cancelar');

    expect(element('#notion-root-page')).toBeNull();
    expect(document.activeElement?.id).toBe('notion-change-root');
  });

  it('shows the last sync summary, an incomplete sync and the warnings by page', async () => {
    await flushNotion(
      notion({
        lastRun: run({
          created: 3,
          updated: 1,
          unchanged: 109,
          removed: 0,
          excluded: 1,
          empty: 2,
          incomplete: true,
          warnings: [
            {
              notionPageId: pageId,
              title: 'Ciudad de Varn',
              kind: 'unsupported_blocks',
              detail: { equation: 1, image: 2 },
            },
            {
              notionPageId: otherPageId,
              title: 'Bestiario',
              kind: 'database_unreadable',
              detail: null,
            },
          ],
        }),
      }),
    );

    expect(text()).toContain('Última sincronización:');
    expect(element('time')?.getAttribute('datetime')).toBe('2026-12-23T18:01:10+00:00');
    expect(squash(text())).toContain(
      '3 nuevas, 1 actualizada, 109 sin cambios, 1 excluida y 2 sin texto.',
    );
    expect(text()).toContain(
      'Algunas páginas no se pudieron leer, así que no se quitó ninguna fuente.',
    );
    expect(text()).toContain('2 avisos');
    expect(text()).toContain('Ciudad de Varn');
    expect(text()).toContain(
      'No se importa: 1 ecuación, 2 imágenes. De cada imagen se guarda solo su pie.',
    );
    expect(text()).toContain('Bestiario');
    expect(text()).toContain('como pasa con una vista enlazada');
  });

  it('shows a failed sync with its error and lets the operator sync again', async () => {
    await flushNotion(
      notion({ lastRun: run({ state: 'failed', errorCode: 'notion_root_too_large' }) }),
    );

    expect(text()).toContain('La sincronización falló.');
    expect(text()).toContain('más de 500 páginas');
    expect(syncButton().getAttribute('aria-disabled')).toBeNull();

    click('Sincronizar');
    const request = http.expectOne(notionUrl + '/syncs');
    expect(request.request.method).toBe('POST');
    request.flush(run({ id: 'run-2', state: 'queued' }));
    await settle();

    expect(text()).toContain('En cola.');
    expect(text()).not.toContain('La sincronización falló.');
  });

  it('shows why a sync could not start', async () => {
    await flushNotion(notion());

    click('Sincronizar');
    http
      .expectOne(notionUrl + '/syncs')
      .flush({ code: 'notion_sync_in_progress' }, { status: 409, statusText: 'Conflict' });
    await settle();

    expect(element('[role="alert"]')?.textContent).toContain('Ya hay una sincronización en curso.');
    http.expectOne(notionUrl).flush(notion());
    await settle();
  });

  it('reloads the view when a run finishes and on every reconnection', async () => {
    await flushNotion(notion({ lastRun: run({ state: 'applying' }) }));

    stream.emit('notion-sync-changed', run({ state: 'succeeded' }));
    await settle();
    expect(announcement()).toBe('Sincronización con Notion terminada.');
    http.expectOne(notionUrl).flush(notion({ sourceCount: 7 }));
    await settle();

    stream.onopen?.(new Event('open'));
    http.match(sourcesUrl).forEach((request) => request.flush([]));
    http
      .expectOne(notionUrl)
      .flush(notion({ excluded: [{ notionPageId: pageId, title: 'Faro' }] }));
    await settle();
    expect(text()).toContain('Faro');
  });

  it('ignores a run event that does not parse', async () => {
    await flushNotion(notion());

    stream.emit('notion-sync-changed', { state: 'reading' });
    await settle();

    expect(text()).not.toContain('Leyendo páginas');
  });

  it('includes an excluded page again and moves focus to the next one', async () => {
    await flushNotion(
      notion({
        excluded: [
          { notionPageId: pageId, title: 'Faro' },
          { notionPageId: otherPageId, title: 'Puerto' },
        ],
      }),
    );
    expect(text()).toContain('2 páginas');

    click('Incluir de nuevo «Faro»');
    const request = http.expectOne(`${notionUrl}/exclusions/${pageId}`);
    expect(request.request.method).toBe('DELETE');
    request.flush(null, { status: 204, statusText: 'No Content' });
    await settle();

    expect(buttons()).not.toContain('Incluir de nuevo «Faro»');
    expect(announcement()).toBe('«Faro» se importará en la próxima sincronización.');
    expect(document.activeElement?.id).toBe(`notion-include-${otherPageId}`);

    click('Incluir de nuevo «Puerto»');
    http
      .expectOne(`${notionUrl}/exclusions/${otherPageId}`)
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    expect(text()).not.toContain('Páginas excluidas');
    expect(document.activeElement?.id).toBe('notion-sync-heading');
  });

  it('drops a page that was no longer excluded instead of showing an error', async () => {
    await flushNotion(notion({ excluded: [{ notionPageId: pageId, title: 'Faro' }] }));

    click('Incluir de nuevo «Faro»');
    http
      .expectOne(`${notionUrl}/exclusions/${pageId}`)
      .flush({ code: 'notion_exclusion_not_found' }, { status: 404, statusText: 'Not Found' });
    await settle();

    expect(buttons()).not.toContain('Incluir de nuevo «Faro»');
    expect(announcement()).toBe('«Faro» ya no estaba excluida.');
    expect(element('[role="alert"]')).toBeNull();
    http.expectOne(notionUrl).flush(notion());
    await settle();
  });

  it('asks with the current count even when the shown one is out of date', async () => {
    await flushNotion(notion({ sourceCount: 0 }));

    click('Cambiar raíz');
    await settle();
    type('#notion-root-page', otherPageId);
    submit();
    http
      .expectOne(notionUrl + '/root')
      .flush({ code: 'notion_root_change_unconfirmed' }, { status: 409, statusText: 'Conflict' });
    await settle();
    http.expectOne(notionUrl).flush(notion({ sourceCount: 5 }));
    await settle();

    expect(text()).toContain('Hay 5 fuentes de Notion.');

    type('#notion-root-page', pageId);
    expect(text()).not.toContain('Hay 5 fuentes de Notion.');
    expect(buttons()).toContain('Guardar y sincronizar');
  });

  it('confirms without a count when the campaign reports none', async () => {
    await flushNotion(notion());

    click('Cambiar raíz');
    await settle();
    type('#notion-root-page', otherPageId);
    submit();
    http
      .expectOne(notionUrl + '/root')
      .flush({ code: 'notion_root_change_unconfirmed' }, { status: 409, statusText: 'Conflict' });
    await settle();
    http.expectOne(notionUrl).flush(notion({ sourceCount: 0 }));
    await settle();

    expect(text()).toContain('Las fuentes de Notion que no estén bajo la nueva raíz se quitarán');
    expect(buttons()).toContain('Cambiar y sincronizar');
  });

  it('keeps a finished run when the queue response arrives after its events', async () => {
    await flushNotion(notion());

    click('Sincronizar');
    stream.emit('notion-sync-changed', run({ id: 'run-2', state: 'succeeded', created: 4 }));
    await settle();
    http.expectOne(notionUrl).flush(notion({ lastRun: run({ id: 'run-2', created: 4 }) }));
    await settle();
    http
      .expectOne(notionUrl + '/syncs')
      .flush(run({ id: 'run-2', state: 'queued', attempts: 0, startedAt: null }));
    await settle();

    expect(text()).not.toContain('En cola.');
    expect(syncButton().getAttribute('aria-disabled')).toBeNull();
    expect(squash(text())).toContain('4 nuevas');
  });

  it('keeps a run heard during a reload over the older one it read', async () => {
    await flushNotion(notion({ lastRun: run({ state: 'reading', pagesRead: 1 }) }));

    stream.onopen?.(new Event('open'));
    http.match(sourcesUrl).forEach((request) => request.flush([]));
    stream.emit('notion-sync-changed', run({ state: 'reading', pagesFound: 9, pagesRead: 6 }));
    http.expectOne(notionUrl).flush(notion({ lastRun: run({ state: 'reading', pagesRead: 2 }) }));
    await settle();

    expect(text()).toContain('Leyendo páginas: 6 de 9');
  });

  it('discards a reload read before a page was included, and reads again', async () => {
    await flushNotion(notion({ excluded: [{ notionPageId: pageId, title: 'Faro' }] }));

    stream.onopen?.(new Event('open'));
    http.match(sourcesUrl).forEach((request) => request.flush([]));
    const stale = http.expectOne(notionUrl);
    click('Incluir de nuevo «Faro»');
    http
      .expectOne(`${notionUrl}/exclusions/${pageId}`)
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    stale.flush(notion({ excluded: [{ notionPageId: pageId, title: 'Faro' }] }));
    await settle();

    expect(buttons()).not.toContain('Incluir de nuevo «Faro»');
    http.expectOne(notionUrl).flush(notion());
    await settle();
  });

  it('reloads the excluded pages when a Notion source is removed', async () => {
    await flushNotion(notion());
    const sources = TestBed.inject(SourceListStore);
    sources.upsert(notionSource);

    sources.delete(notionSource.id);
    http
      .expectOne(notionUrl)
      .flush(notion({ excluded: [{ notionPageId: pageId, title: 'Faro' }] }));
    await settle();

    expect(buttons()).toContain('Incluir de nuevo «Faro»');
  });

  it('follows a run that Notion made the server retry', async () => {
    await flushNotion(notion({ lastRun: run({ state: 'applying', created: 30 }) }));

    stream.emit(
      'notion-sync-changed',
      run({ state: 'queued', attempts: 1, created: 0, unchanged: 0 }),
    );
    await settle();
    expect(text()).toContain('En cola.');

    stream.emit(
      'notion-sync-changed',
      run({ state: 'reading', attempts: 2, pagesFound: 4, pagesRead: 1, created: 0, unchanged: 0 }),
    );
    await settle();
    expect(text()).toContain('Leyendo páginas: 1 de 4');
  });

  it('waits for a running reload before asking to confirm a root change', async () => {
    await flushNotion(notion({ sourceCount: 0 }));
    click('Cambiar raíz');
    await settle();
    type('#notion-root-page', otherPageId);

    stream.onopen?.(new Event('open'));
    http.match(sourcesUrl).forEach((request) => request.flush([]));
    const running = http.expectOne(notionUrl);
    submit();
    http
      .expectOne(notionUrl + '/root')
      .flush({ code: 'notion_root_change_unconfirmed' }, { status: 409, statusText: 'Conflict' });
    await settle();
    running.flush(notion({ sourceCount: 1 }));
    await settle();
    expect(text()).not.toContain('Hay ');
    http.expectOne(notionUrl).flush(notion({ sourceCount: 8 }));
    await settle();

    expect(text()).toContain('Hay 8 fuentes de Notion.');
  });

  it('reloads the excluded pages when a list reload drops a Notion source', async () => {
    await flushNotion(notion());
    const sources = TestBed.inject(SourceListStore);
    sources.upsert(notionSource);

    void sources.reload();
    http.expectOne(sourcesUrl).flush([]);
    await settle();

    http
      .expectOne(notionUrl)
      .flush(notion({ excluded: [{ notionPageId: pageId, title: 'Faro' }] }));
    await settle();
    expect(buttons()).toContain('Incluir de nuevo «Faro»');
  });

  it('does not reload again for a repeated finished run', async () => {
    await flushNotion(notion());

    stream.emit('notion-sync-changed', run());
    await settle();

    http.expectNone(notionUrl);
  });

  it('reloads the view when a sync is already in progress', async () => {
    await flushNotion(notion());

    click('Sincronizar');
    http
      .expectOne(notionUrl + '/syncs')
      .flush({ code: 'notion_sync_in_progress' }, { status: 409, statusText: 'Conflict' });
    await settle();
    http.expectOne(notionUrl).flush(notion({ lastRun: run({ state: 'applying' }) }));
    await settle();

    expect(text()).toContain('Aplicando cambios');
  });

  it('offers the guide with the review message to copy', async () => {
    await flushNotion(notion());
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });

    expect(element('details summary')?.textContent).toContain(
      'Cómo organizar la campaña en Notion',
    );
    expect(element('#notion-review-prompt')?.textContent?.trim()).toBe(notionReviewPrompt);
    click('Copiar mensaje');
    await settle();

    expect(writeText).toHaveBeenCalledWith(notionReviewPrompt);
    expect(text()).toContain('Mensaje copiado.');
  });

  async function flushNotion(body: NotionDto): Promise<void> {
    http.expectOne(notionUrl).flush(body);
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

  function element(selector: string): HTMLElement | null {
    return (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(selector);
  }

  function text(): string {
    return (fixture.nativeElement as HTMLElement).textContent ?? '';
  }

  function squash(value: string): string {
    return value.replace(/\s+/g, ' ');
  }

  function announcement(): string {
    return element('[aria-live="polite"]')?.textContent?.trim() ?? '';
  }

  function buttons(): string[] {
    return [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')].map((button) =>
      squash(button.textContent ?? '').trim(),
    );
  }

  function syncButton(): HTMLElement {
    return [...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('button')].find(
      (button) => /Sincroniza/.test(button.textContent ?? ''),
    )!;
  }

  function click(label: string): void {
    const button = [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')].find(
      (candidate) => squash(candidate.textContent ?? '').trim() === label,
    );
    if (!button) {
      throw new Error(`No button «${label}» in: ${buttons().join(' | ')}`);
    }
    button.click();
    fixture.detectChanges();
    TestBed.tick();
  }

  function type(selector: string, value: string): void {
    const input = element(selector) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function submit(): void {
    element('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  }
});

const notionSource: SourceDto = {
  id: '33333333-3333-3333-3333-333333333333',
  campaignId,
  title: 'Faro',
  origin: 'notion',
  category: null,
  knowledgeStatus: 'unknown',
  sessionNumber: null,
  availability: 'available',
  lastPublishedAt: '2026-12-23T18:00:00+00:00',
  processing: null,
  semanticIndex: null,
  createdAt: '2026-12-23T18:00:00+00:00',
  updatedAt: '2026-12-23T18:00:00+00:00',
};

function run(overrides: Partial<NotionSyncRunDto> = {}): NotionSyncRunDto {
  return {
    id: 'run-1',
    state: 'succeeded',
    incomplete: false,
    pagesFound: 120,
    pagesRead: 120,
    created: 0,
    updated: 0,
    unchanged: 120,
    removed: 0,
    excluded: 0,
    empty: 0,
    warnings: [],
    errorCode: null,
    // A first attempt is queued with no attempts yet.
    attempts: overrides.state === 'queued' ? 0 : 1,
    startedAt: '2026-12-23T18:00:00+00:00',
    finishedAt: '2026-12-23T18:01:10+00:00',
    ...overrides,
  };
}

function notion(overrides: Partial<NotionDto> = {}): NotionDto {
  return {
    tokenConfigured: true,
    root: { pageId, title: 'Campaña', url: 'https://www.notion.so/campana' },
    sourceCount: 0,
    lastRun: run(),
    excluded: [],
    ...overrides,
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

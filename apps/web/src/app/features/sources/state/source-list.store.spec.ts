import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SourceDto } from '../../../shared/api/generated/sources';
import { SOURCE_EVENT_SOURCE_FACTORY, SourceEventSource } from '../api/source-events';
import { SourceListStore } from './source-list.store';

const campaignA = '00000000-0000-0000-0000-0000000000aa';
const campaignB = '00000000-0000-0000-0000-0000000000bb';
const listUrl = `/api/campaigns/${campaignA}/sources`;

describe('SourceListStore', () => {
  let http: HttpTestingController;
  let streams: FakeEventSource[];
  let store: SourceListStore;

  beforeEach(() => {
    streams = [];
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        SourceListStore,
        {
          provide: SOURCE_EVENT_SOURCE_FACTORY,
          useValue: (url: string) => {
            const stream = new FakeEventSource(url);
            streams.push(stream);
            return stream;
          },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    store = TestBed.inject(SourceListStore);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  it('loads the list and subscribes to the campaign events', async () => {
    store.start(campaignA);
    expect(store.loadState()).toBe('loading');
    expect(streams[0].url).toBe(`${listUrl}/events`);

    await flushList([source('1', 'Sesión 1')]);

    expect(store.loadState()).toBe('ready');
    expect(store.sources().map((s) => s.title)).toEqual(['Sesión 1']);
  });

  it('reloads the list every time the stream opens', async () => {
    store.start(campaignA);
    await flushList([]);

    streams[0].open();
    expect(store.live()).toBe('live');
    await flushList([source('1', 'Sesión 1')]);

    expect(store.sources()).toHaveLength(1);
  });

  it('applies changes and removals of this campaign and announces them', async () => {
    store.start(campaignA);
    await flushList([source('1', 'Sesión 1', 'queued')]);

    streams[0].emit('source-changed', source('1', 'Sesión 1', null, 'available'));
    expect(store.sources()[0].availability).toBe('available');
    expect(store.announcement()).toBe('«Sesión 1»: Disponible.');

    streams[0].emit('source-removed', { id: '1', campaignId: campaignA });
    expect(store.sources()).toEqual([]);
    expect(store.announcement()).toBe('«Sesión 1» quitada.');
  });

  it('announces a failed embedding of an available source with its reason', async () => {
    store.start(campaignA);
    await flushList([source('1', 'Sesión 1')]);

    streams[0].emit('source-changed', {
      ...source('1', 'Sesión 1'),
      semanticIndex: { state: 'failed', errorCode: 'source_embedding_failed', attempts: 1 },
    });

    expect(store.announcement()).toBe(
      '«Sesión 1»: Se puede buscar por texto, pero el Chat aún no podrá usarla: el servicio de IA no aceptó el contenido.',
    );
  });

  it('announces a failed embedding together with a queued update', async () => {
    store.start(campaignA);
    await flushList([source('1', 'Sesión 1')]);

    streams[0].emit('source-changed', {
      ...source('1', 'Sesión 1', 'queued', 'available'),
      semanticIndex: { state: 'failed', errorCode: 'source_embedding_unavailable', attempts: 3 },
    });

    expect(store.announcement()).toBe(
      '«Sesión 1»: Actualización en cola. Se puede buscar por texto, pero el Chat aún no podrá usarla: el servicio de IA no está disponible.',
    );
  });

  it('ignores events of another campaign and malformed events', async () => {
    store.start(campaignA);
    await flushList([source('1', 'Sesión 1')]);

    streams[0].emit('source-changed', { ...source('2', 'Ajena'), campaignId: campaignB });
    streams[0].emit('source-removed', { id: '1', campaignId: campaignB });
    streams[0].emitRaw('source-changed', '{not json');

    expect(store.sources().map((s) => s.id)).toEqual(['1']);
  });

  it('reloads again when an event arrives while the list is loading', async () => {
    store.start(campaignA);
    streams[0].emit('source-changed', source('1', 'Sesión 1', 'processing'));

    await flushList([source('1', 'Sesión 1', 'queued')]);
    await flushList([source('1', 'Sesión 1', 'processing')]);

    expect(store.sources()[0].processing?.state).toBe('processing');
  });

  it('shows a load error and keeps the list after a later reload fails', async () => {
    store.start(campaignA);
    http.expectOne(listUrl).flush(null, { status: 0, statusText: 'Unknown Error' });
    await settle();
    expect(store.loadState()).toBe('error');

    void store.reload();
    await flushList([source('1', 'Sesión 1')]);
    void store.reload();
    http.expectOne(listUrl).flush(null, { status: 500, statusText: 'Server Error' });
    await settle();

    expect(store.loadState()).toBe('ready');
    expect(store.sources()).toHaveLength(1);
  });

  it('opens a refused stream again after a pause that grows', async () => {
    store.start(campaignA);
    await flushList([]);
    vi.useFakeTimers();

    streams[0].fail(true);
    expect(store.live()).toBe('offline');
    vi.advanceTimersByTime(4999);
    expect(streams).toHaveLength(1);
    vi.advanceTimersByTime(1);
    expect(streams).toHaveLength(2);

    streams[1].fail(true);
    vi.advanceTimersByTime(9999);
    expect(streams).toHaveLength(2);
    vi.advanceTimersByTime(1);
    expect(streams).toHaveLength(3);
  });

  it('announces a change that arrives while the list is reloading', async () => {
    store.start(campaignA);
    await flushList([source('1', 'Sesión 1', 'queued')]);

    streams[0].open();
    streams[0].emit('source-changed', source('1', 'Sesión 1', null, 'available'));
    await flushList([source('1', 'Sesión 1', 'queued')]);
    await flushList([source('1', 'Sesión 1', null, 'available')]);

    expect(store.announcement()).toBe('«Sesión 1»: Disponible.');
  });

  it('flags a list that could not be refreshed and clears it after a reload', async () => {
    store.start(campaignA);
    await flushList([source('1', 'Sesión 1')]);

    streams[0].open();
    http.expectOne(listUrl).flush(null, { status: 0, statusText: 'Unknown Error' });
    await settle();
    expect(store.stale()).toBe(true);
    expect(store.sources()).toHaveLength(1);

    void store.reload();
    await flushList([source('1', 'Sesión 1')]);
    expect(store.stale()).toBe(false);
  });

  it('never shows a late list of the previous campaign', async () => {
    store.start(campaignA);
    store.start(campaignB);

    http.expectOne(listUrl).flush([source('1', 'De A')]);
    http.expectOne(`/api/campaigns/${campaignB}/sources`).flush([]);
    await settle();

    expect(store.sources()).toEqual([]);
    expect(store.loadState()).toBe('ready');
  });

  it('closes the stream when started for another campaign', async () => {
    store.start(campaignA);
    await flushList([]);

    store.start(campaignB);
    http.expectOne(`/api/campaigns/${campaignB}/sources`).flush([]);
    await settle();

    expect(streams[0].closed).toBe(true);
    streams[0].emit('source-changed', source('1', 'Sesión 1'));
    expect(store.sources()).toEqual([]);
  });

  async function flushList(sources: SourceDto[]): Promise<void> {
    http.expectOne(listUrl).flush(sources);
    await settle();
  }
});

async function settle(): Promise<void> {
  await new Promise((resolve) => setTimeout(resolve));
}

class FakeEventSource implements SourceEventSource {
  readyState = 0;
  closed = false;
  onopen: ((event: Event) => void) | null = null;
  onerror: ((event: Event) => void) | null = null;
  private readonly listeners = new Map<string, ((event: MessageEvent<string>) => void)[]>();

  constructor(readonly url: string) {}

  addEventListener(type: string, listener: (event: MessageEvent<string>) => void): void {
    this.listeners.set(type, [...(this.listeners.get(type) ?? []), listener]);
  }

  close(): void {
    this.closed = true;
    this.readyState = 2;
  }

  open(): void {
    this.readyState = 1;
    this.onopen?.(new Event('open'));
  }

  fail(refused: boolean): void {
    this.readyState = refused ? 2 : 0;
    this.onerror?.(new Event('error'));
  }

  emit(type: string, data: unknown): void {
    this.emitRaw(type, JSON.stringify(data));
  }

  emitRaw(type: string, data: string): void {
    if (this.closed) {
      return;
    }
    for (const listener of this.listeners.get(type) ?? []) {
      listener(new MessageEvent(type, { data }));
    }
  }
}

function source(
  id: string,
  title: string,
  state: 'queued' | 'processing' | 'failed' | null = null,
  availability: 'available' | 'unavailable' = state ? 'unavailable' : 'available',
): SourceDto {
  return {
    id,
    campaignId: campaignA,
    title,
    origin: 'paste',
    category: null,
    knowledgeStatus: 'unknown',
    sessionNumber: null,
    availability,
    lastPublishedAt: availability === 'available' ? '2026-12-10T10:00:00Z' : null,
    processing: state ? { state, errorCode: null, attempts: 0 } : null,
    semanticIndex: null,
    createdAt: `2026-12-10T09:00:0${id}Z`,
    updatedAt: '2026-12-10T09:00:00Z',
  };
}

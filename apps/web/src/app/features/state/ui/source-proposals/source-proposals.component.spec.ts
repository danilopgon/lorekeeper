import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { EventSourceLike } from '../../../../shared/api/event-stream';
import { StateSourceDto } from '../../../../shared/api/generated/state';
import { STATE_EVENT_SOURCE_FACTORY } from '../../api/state-events';
import { StateSourcesStore } from '../../state/state-sources.store';
import { SourceProposalsComponent } from './source-proposals.component';

const campaignId = '00000000-0000-0000-0000-0000000000aa';
const listUrl = `/api/campaigns/${campaignId}/state/sources`;
const runsUrl = `${listUrl}/s1/runs`;

describe('SourceProposalsComponent', () => {
  let fixture: ComponentFixture<SourceProposalsComponent>;
  let http: HttpTestingController;
  let store: StateSourcesStore;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SourceProposalsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        StateSourcesStore,
        { provide: STATE_EVENT_SOURCE_FACTORY, useValue: () => new SilentStream() },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    store = TestBed.inject(StateSourcesStore);
    store.start(campaignId);
    fixture = TestBed.createComponent(SourceProposalsComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.componentRef.setInput('sourceId', 's1');
    fixture.componentRef.setInput('sourceTitle', 'Sesión 5');
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
    fixture.destroy();
  });

  it.each([['no'], ['not_published']] as const)(
    'shows nothing for a source that is %s',
    async (proposable) => {
      await flushList({ proposable });
      expect(text()).toBe('');
    },
  );

  it('says it needs a session number', async () => {
    await flushList({ proposable: 'no_session' });
    expect(text()).toContain('necesita un número de sesión');
    expect(button()).toBeNull();
  });

  it('says to split a source over the limit', async () => {
    await flushList({ proposable: 'too_large' });
    expect(text()).toContain('Divídela en varias fuentes.');
    expect(button()).toBeNull();
  });

  it('shows the cost only for a source that does not propose on its own', async () => {
    await flushList({ publishedBytes: 50 * 1024, estimatedNeurons: 1500 });
    expect(button()?.textContent?.trim()).toBe('Proponer cambios de estado');
    expect(text()).not.toContain('Coste');

    void store.reload();
    await flushList({ publishedBytes: 50 * 1024 + 1, estimatedNeurons: 1650 });
    expect(text()).toContain('Coste aproximado: 1650 neuronas');
  });

  it('runs on request, follows the run and links to what it left pending', async () => {
    await flushList({});
    button()?.focus();
    button()?.click();
    http.expectOne({ method: 'POST', url: runsUrl }).flush(stateSource({ run: 'queued' }));
    await settle();
    await flushList({ run: 'queued' });
    expect(text()).toContain('Cambios de estado en cola');
    expect(button()).toBeNull();
    expect(document.activeElement?.textContent).toContain('en cola');

    void store.reload();
    await flushList({ run: 'processing' });
    expect(text()).toContain('Buscando cambios de estado en la nota…');

    void store.reload();
    await flushList({ run: 'succeeded', pending: 3 });
    const link = host().querySelector('a');
    expect(link?.textContent?.trim()).toBe('3 propuestas pendientes');
    expect(link?.getAttribute('href')).toBe(`/campaigns/${campaignId}/state`);
    expect(announcement()).toBe('«Sesión 5»: 3 propuestas pendientes.');
    expect(document.activeElement).toBe(button());
  });

  it('says when a finished run left nothing pending, without announcing it on load', async () => {
    await flushList({ run: 'succeeded' });
    expect(text()).toContain('Sin propuestas pendientes');
    expect(announcement()).toBe('');
  });

  it('explains a failed run and retries it', async () => {
    await flushList({ run: 'failed', errorCode: 'state_proposals_unavailable' });
    expect(text()).toContain('el servicio de IA no está disponible');
    expect(button()?.textContent?.trim()).toBe('Reintentar las propuestas');

    button()?.click();
    http.expectOne(runsUrl).flush(stateSource({ run: 'queued' }));
    await settle();
    await flushList({ run: 'queued' });
    expect(text()).not.toContain('no está disponible');
  });

  it('shows the run in progress when one had already started', async () => {
    await flushList({});
    button()?.focus();
    button()?.click();
    http
      .expectOne(runsUrl)
      .flush({ code: 'state_run_in_progress' }, { status: 409, statusText: 'Conflict' });
    await settle();
    await flushList({ run: 'processing' });

    expect(text()).toContain('Buscando cambios de estado');
    expect(host().querySelector('[role="alert"]')).toBeNull();
    expect(document.activeElement).toBe(host().querySelector('[data-run]'));
  });

  it('leaves focus where the GM moved it while the run was requested', async () => {
    await flushList({});
    const elsewhere = document.createElement('input');
    document.body.append(elsewhere);
    button()?.click();
    elsewhere.focus();
    http.expectOne(runsUrl).flush(stateSource({ run: 'queued' }));
    await settle();
    await flushList({ run: 'queued' });

    expect(document.activeElement).toBe(elsewhere);
    elsewhere.remove();
  });

  it('says why the action was refused and reloads', async () => {
    await flushList({});
    button()?.focus();
    button()?.click();
    http
      .expectOne(runsUrl)
      .flush({ code: 'state_source_not_proposable' }, { status: 409, statusText: 'Conflict' });
    await settle();
    await flushList({ proposable: 'no' });

    expect(host().querySelector('[role="alert"]')?.textContent).toContain(
      'Esta fuente ya no puede proponer cambios de estado.',
    );
    expect(document.activeElement).toBe(host().querySelector('[role="alert"]'));

    void store.reload();
    await flushList({});
    expect(host().querySelector('[role="alert"]')).toBeNull();
  });

  async function flushList(options: Parameters<typeof stateSource>[0]): Promise<void> {
    http.expectOne({ method: 'GET', url: listUrl }).flush({ sources: [stateSource(options)] });
    await settle();
  }

  async function settle(): Promise<void> {
    for (let i = 0; i < 2; i++) {
      await new Promise((resolve) => setTimeout(resolve));
      fixture.detectChanges();
      await fixture.whenStable();
    }
  }

  function host(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function text(): string {
    return (host().textContent ?? '').replace(/\s+/g, ' ').trim();
  }

  function announcement(): string {
    return host().querySelector('[role="status"]')?.textContent ?? '';
  }

  function button(): HTMLButtonElement | null {
    return host().querySelector('button');
  }
});

function stateSource(options: {
  proposable?: StateSourceDto['proposable'];
  publishedBytes?: number;
  estimatedNeurons?: number;
  run?: 'queued' | 'processing' | 'succeeded' | 'failed';
  errorCode?: string;
  pending?: number;
}): StateSourceDto {
  return {
    sourceId: 's1',
    proposable: options.proposable ?? 'yes',
    publishedBytes: options.publishedBytes ?? 2_000,
    estimatedNeurons: options.estimatedNeurons ?? 150,
    run: options.run
      ? { state: options.run, errorCode: options.errorCode ?? null, attempts: 1 }
      : null,
    pending: options.pending ?? 0,
  };
}

class SilentStream implements EventSourceLike {
  readonly readyState = 1;
  onopen = null;
  onerror = null;
  addEventListener(): void {
    // These tests reload through the store.
  }
  close(): void {
    // Nothing to close.
  }
}

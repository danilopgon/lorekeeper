import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { EventSourceLike } from '../../../../shared/api/event-stream';
import { StateEntityDto, StateProposalDto } from '../../../../shared/api/generated/state';
import { SOURCE_EVENT_SOURCE_FACTORY } from '../../../sources/api/source-events';
import { STATE_EVENT_SOURCE_FACTORY } from '../../api/state-events';
import { StateWorkspaceComponent } from './state-workspace.component';

const campaignId = '00000000-0000-0000-0000-0000000000aa';
const stateUrl = `/api/campaigns/${campaignId}/state`;

describe('StateWorkspaceComponent', () => {
  let fixture: ComponentFixture<StateWorkspaceComponent>;
  let http: HttpTestingController;
  let stateStream: FakeStream;
  let sourceStream: FakeStream;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [StateWorkspaceComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: STATE_EVENT_SOURCE_FACTORY,
          useValue: () => (stateStream = new FakeStream()),
        },
        {
          provide: SOURCE_EVENT_SOURCE_FACTORY,
          useValue: () => (sourceStream = new FakeStream()),
        },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(StateWorkspaceComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
    fixture.destroy();
  });

  it('shows loading, then says how proposals arrive when there are none', async () => {
    expect(text()).toContain('Cargando el estado…');

    await flushState([]);

    expect(text()).toContain('No hay propuestas pendientes.');
    expect(host().querySelector('.folio')).toBeNull();
  });

  it('shows a load error with a way to load again', async () => {
    http.expectOne(`${stateUrl}/proposals`).flush(null, { status: 500, statusText: 'Error' });
    http.expectOne(`${stateUrl}/entities`).flush({ entities: [] });
    await settle();

    expect(text()).toContain('No se pudo cargar el estado.');
    button('Volver a cargar').click();
    fixture.detectChanges();
    expect(text()).toContain('Cargando el estado…');
    expect(document.activeElement?.id).toBe('workspace-section-heading');
    await flushState([proposal({ id: 'p1' })]);
    expect(text()).toContain('1 pendiente');
  });

  it('groups proposals by session and source', async () => {
    await flushState([
      proposal({ id: 'p1', sessionNumber: 4, sourceId: 's1', sourceTitle: 'La posada' }),
      proposal({ id: 'p2', sessionNumber: 4, sourceId: 's1', sourceTitle: 'La posada' }),
      proposal({ id: 'p3', sessionNumber: 5, sourceId: 's2', sourceTitle: 'El muelle' }),
    ]);

    expect([...host().querySelectorAll('h4')].map((title) => title.textContent?.trim())).toEqual([
      'La posada',
      'El muelle',
    ]);
    expect(text()).toContain('3 pendientes');
    expect(host().querySelector('ul')?.querySelectorAll('article')).toHaveLength(2);
  });

  it('shows the change, its current value and a citation that opens the fragment', async () => {
    await flushState([
      proposal({
        id: 'p1',
        matchedEntity: { id: 'e1', name: 'Mirela Vos' },
        previousValue: 'Posada del Cuervo',
      }),
    ]);

    const row = element('article');
    expect(row.textContent).toContain('Parece Mirela Vos.');
    expect(row.textContent).toContain('Puerto Gris');
    expect(row.textContent).toContain('Posada del Cuervo');
    expect(row.textContent).toContain('El muelle, líneas 5–7');
    expect(row.querySelector('a')?.getAttribute('href')).toBe(
      `/campaigns/${campaignId}/sources/s1?lines=5-7&from=state`,
    );
  });

  it('accepts a proposal into the matched entity and drops the row', async () => {
    await flushState([
      proposal({ id: 'p1', matchedEntity: { id: 'e1', name: 'Mirela Vos' } }),
      proposal({ id: 'p2', entityName: 'Tomás' }),
    ]);

    button('Aceptar').click();
    const request = http.expectOne(`${stateUrl}/proposals/p1/accept`);
    expect(request.request.body).toEqual({ entity: { id: 'e1' } });
    request.flush(entity({ id: 'e1', name: 'Mirela Vos' }));
    await settle();

    expect(host().querySelectorAll('article')).toHaveLength(1);
    expect(document.activeElement?.textContent?.trim()).toBe('Tomás');
    expect(announcement()).toBe('Aceptada: ubicación en «Mirela Vos».');
    await flushState([proposal({ id: 'p2', entityName: 'Tomás' })]);
  });

  it('creates the proposed entity when nothing matches it', async () => {
    await flushState([proposal({ id: 'p1' })]);

    button('Aceptar').click();
    const request = http.expectOne(`${stateUrl}/proposals/p1/accept`);
    expect(request.request.body).toEqual({ entity: { name: 'La posadera', kind: 'npc' } });
    request.flush(entity({ id: 'e1', name: 'La posadera' }));
    await flushAfterDecision();

    expect(document.activeElement?.id).toBe('workspace-section-heading');
  });

  it('accepts into another entity and shows the value it has now', async () => {
    await flushState(
      [proposal({ id: 'p1' })],
      [entity({ id: 'e9', name: 'Tomás', location: 'El vado' })],
    );
    expect(text()).not.toContain('Valor actual');

    choose('e9');
    expect(text()).toContain('Valor actual');
    expect(text()).toContain('El vado');

    button('Aceptar').click();
    const request = http.expectOne(`${stateUrl}/proposals/p1/accept`);
    expect(request.request.body).toEqual({ entity: { id: 'e9' } });
    request.flush(entity({ id: 'e9', name: 'Tomás' }));
    await flushAfterDecision();
  });

  it('accepts with corrections and shows field errors beside their fields', async () => {
    await flushState([proposal({ id: 'p1' })]);
    button('Editar').click();
    await settle();
    expect(document.activeElement).toBe(element('input[name="key"]'));

    type('input[name="value"]', '');
    type('input[name="name"]', 'Mirela Vos');
    submit();
    const invalid = http.expectOne(`${stateUrl}/proposals/p1/accept`);
    expect(invalid.request.body).toEqual({
      entity: { name: 'Mirela Vos', kind: 'npc' },
      key: 'ubicación',
      value: '',
    });
    invalid.flush(
      { code: 'state_fact_value_invalid', errors: { value: ['state_fact_value_invalid'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle();
    expect(element('input[name="value"]').getAttribute('aria-invalid')).toBe('true');
    expect(text()).toContain('Escribe un valor de entre 1 y 300 caracteres.');
    expect(document.activeElement).toBe(element('input[name="value"]'));

    type('input[name="value"]', 'El vado');
    submit();
    http
      .expectOne(`${stateUrl}/proposals/p1/accept`)
      .flush({ code: 'state_entity_name_conflict' }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(element('input[name="name"]').getAttribute('aria-invalid')).toBe('true');

    button('Cancelar').click();
    await settle();
    expect(document.activeElement?.textContent?.trim()).toBe('Editar');
  });

  it('rejects a proposal', async () => {
    await flushState([proposal({ id: 'p1' })]);

    button('Rechazar').click();
    http
      .expectOne(`${stateUrl}/proposals/p1/reject`)
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();

    expect(announcement()).toBe('Rechazada: ubicación de «La posadera».');
    await flushState([]);
  });

  it('drops a proposal that went stale meanwhile and says why', async () => {
    await flushState([proposal({ id: 'p1' })]);

    button('Aceptar').click();
    http
      .expectOne(`${stateUrl}/proposals/p1/accept`)
      .flush({ code: 'state_proposal_stale' }, { status: 409, statusText: 'Conflict' });
    await settle();

    expect(host().querySelector('article')).toBeNull();
    expect(announcement()).toBe('La fuente ha cambiado y esta propuesta ya no vale.');
    await flushState([]);
  });

  it('keeps the proposal and offers another destination when the entity was deleted', async () => {
    await flushState([proposal({ id: 'p1' })], [entity({ id: 'e9', name: 'Tomás' })]);
    choose('e9');

    button('Aceptar').click();
    http
      .expectOne(`${stateUrl}/proposals/p1/accept`)
      .flush({ code: 'state_entity_not_found' }, { status: 404, statusText: 'Not Found' });
    await flushAfterDecision([proposal({ id: 'p1' })]);

    expect(text()).toContain('Esa entidad ya no existe. Elige otra.');
    expect(element<HTMLSelectElement>('select').value).toBe('');
    button('Aceptar').click();
    http.expectNone(`${stateUrl}/proposals/p1/accept`);
  });

  it('keeps the destination of an edit when a reload matches the proposal', async () => {
    await flushState([proposal({ id: 'p1' })]);
    button('Editar').click();
    await settle();
    type('input[name="name"]', 'La posadera vieja');

    stateStream.emit('state-changed', { campaignId, sourceId: null });
    await flushState(
      [proposal({ id: 'p1', matchedEntity: { id: 'e1', name: 'La posadera' } })],
      [entity({ id: 'e1', name: 'La posadera' })],
    );
    submit();

    const request = http.expectOne(`${stateUrl}/proposals/p1/accept`);
    expect(request.request.body).toMatchObject({
      entity: { name: 'La posadera vieja', kind: 'npc' },
    });
    request.flush(entity({ id: 'e2', name: 'La posadera vieja' }));
    await flushAfterDecision();
  });

  it('offers the match again after cancelling an edit', async () => {
    await flushState([proposal({ id: 'p1' })]);
    button('Editar').click();
    await settle();
    button('Cancelar').click();

    stateStream.emit('state-changed', { campaignId, sourceId: null });
    await flushState([proposal({ id: 'p1', matchedEntity: { id: 'e1', name: 'La posadera' } })]);
    expect(element<HTMLSelectElement>('select').value).toBe('e1');
  });

  it('asks to pick again when the picked entity disappears', async () => {
    await flushState(
      [proposal({ id: 'p1', matchedEntity: { id: 'e1', name: 'Mirela Vos' } })],
      [entity({ id: 'e9', name: 'Tomás' })],
    );
    choose('e9');

    stateStream.emit('state-changed', { campaignId, sourceId: null });
    await flushState([proposal({ id: 'p1', matchedEntity: { id: 'e1', name: 'Mirela Vos' } })]);
    button('Aceptar').click();
    await settle();

    http.expectNone(`${stateUrl}/proposals/p1/accept`);
    expect(text()).toContain('Esa entidad ya no existe. Elige otra.');
    expect(document.activeElement).toBe(element('select'));
  });

  it('leaves focus where the GM moved it while the decision was sent', async () => {
    await flushState([proposal({ id: 'p1' }), proposal({ id: 'p2', entityName: 'Tomás' })]);
    button('Aceptar').click();
    const accept = http.expectOne(`${stateUrl}/proposals/p1/accept`);
    const other = host().querySelectorAll('select')[1];
    other.focus();

    accept.flush(entity({ id: 'e1', name: 'La posadera' }));
    await flushAfterDecision([proposal({ id: 'p2', entityName: 'Tomás' })]);

    expect(document.activeElement).toBe(other);
  });

  it('does nothing when a decision arrives after the page is gone', async () => {
    await flushState([proposal({ id: 'p1' })]);
    button('Aceptar').click();
    const accept = http.expectOne(`${stateUrl}/proposals/p1/accept`);
    fixture.destroy();
    const heading = document.createElement('h2');
    heading.id = 'workspace-section-heading';
    heading.tabIndex = -1;
    document.body.append(heading);

    accept.flush(entity({ id: 'e1', name: 'La posadera' }));
    await new Promise((resolve) => setTimeout(resolve));

    http.expectNone(`${stateUrl}/proposals`);
    expect(document.activeElement).not.toBe(heading);
    heading.remove();
  });

  it('shows a stale proposal again when its source makes it valid', async () => {
    await flushState([proposal({ id: 'p1' })]);
    button('Aceptar').click();
    http
      .expectOne(`${stateUrl}/proposals/p1/accept`)
      .flush({ code: 'state_proposal_stale' }, { status: 409, statusText: 'Conflict' });
    await flushAfterDecision();

    sourceStream.emit('source-removed', { id: 's9', campaignId });
    await flushState([proposal({ id: 'p1' })]);
    expect(host().querySelectorAll('article')).toHaveLength(1);
  });

  it('keeps the form while its corrections are being sent', async () => {
    await flushState([proposal({ id: 'p1' })]);
    button('Editar').click();
    await settle();
    submit();
    const accept = http.expectOne(`${stateUrl}/proposals/p1/accept`);

    button('Cancelar').click();
    fixture.detectChanges();
    expect(host().querySelector('form')).not.toBeNull();

    accept.flush(entity({ id: 'e1', name: 'La posadera' }));
    await flushAfterDecision();
  });

  it('drops a late answer of the campaign it left', async () => {
    const oldProposals = http.expectOne(`${stateUrl}/proposals`);
    const oldEntities = http.expectOne(`${stateUrl}/entities`);
    const nextUrl = stateUrl.replace(campaignId, 'next');
    fixture.componentRef.setInput('campaignId', 'next');
    fixture.detectChanges();
    http.expectOne(`${nextUrl}/proposals`).flush({ proposals: [] });
    http.expectOne(`${nextUrl}/entities`).flush({ entities: [] });
    await settle();

    oldProposals.flush({ proposals: [proposal({ id: 'p1' })] });
    oldEntities.flush({ entities: [] });
    await settle();
    expect(text()).toContain('No hay propuestas pendientes.');
  });

  it('keeps the row after a failure that can be retried', async () => {
    await flushState([proposal({ id: 'p1' })]);

    button('Rechazar').click();
    http
      .expectOne(`${stateUrl}/proposals/p1/reject`)
      .error(new ProgressEvent('error'), { status: 0 });
    await settle();

    expect(element('article [role="alert"]').textContent).toContain('Sin conexión');
  });

  it('reloads on state and source events and announces new proposals', async () => {
    await flushState([]);

    stateStream.emit('state-changed', { campaignId, sourceId: null });
    await flushState([proposal({ id: 'p1' }), proposal({ id: 'p2' })]);
    expect(announcement()).toBe('2 propuestas nuevas; 2 en total.');

    sourceStream.emit('source-removed', { id: 's1', campaignId });
    await flushState([]);
    expect(text()).toContain('No hay propuestas pendientes.');

    stateStream.emit('state-changed', { campaignId: 'another', sourceId: null });
    http.expectNone(`${stateUrl}/proposals`);
  });

  it('never shows a decided proposal again from a reload that began before', async () => {
    await flushState([proposal({ id: 'p1' })]);
    stateStream.emit('state-changed', { campaignId, sourceId: null });
    button('Rechazar').click();
    http
      .expectOne(`${stateUrl}/proposals/p1/reject`)
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();

    await flushState([proposal({ id: 'p1' })]);
    expect(host().querySelector('article')).toBeNull();
    await flushState([]);
  });

  it('keeps what it shows when a reload fails, and says so', async () => {
    await flushState([proposal({ id: 'p1' })]);

    stateStream.onopen?.(new Event('open'));
    http.expectOne(`${stateUrl}/proposals`).flush(null, { status: 500, statusText: 'Error' });
    http.expectOne(`${stateUrl}/entities`).flush({ entities: [] });
    await settle();

    expect(text()).toContain('No se pudo actualizar el estado');
    expect(host().querySelectorAll('article')).toHaveLength(1);

    stateStream.onerror?.(new Event('error'));
    await settle();
    expect(text()).toContain('Sin conexión en directo; reconectando…');
  });

  async function flushState(
    proposals: StateProposalDto[],
    entities: StateEntityDto[] = [],
  ): Promise<void> {
    http.expectOne(`${stateUrl}/proposals`).flush({ proposals });
    http.expectOne(`${stateUrl}/entities`).flush({ entities });
    await settle();
  }

  /** The response of a decision starts a reload one task later. */
  async function flushAfterDecision(proposals: StateProposalDto[] = []): Promise<void> {
    await settle();
    await flushState(proposals);
  }

  async function settle(): Promise<void> {
    for (let i = 0; i < 2; i++) {
      await new Promise((resolve) => setTimeout(resolve));
      fixture.detectChanges();
      await fixture.whenStable();
    }
    fixture.detectChanges();
  }

  function host(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function text(): string {
    return host().textContent ?? '';
  }

  function announcement(): string {
    return element('[aria-live="polite"]').textContent ?? '';
  }

  function element<T extends Element = HTMLElement>(selector: string): T {
    const found = host().querySelector<T>(selector);
    if (!found) {
      throw new Error(`No element for ${selector}`);
    }
    return found;
  }

  function button(label: string): HTMLButtonElement {
    const found = [...host().querySelectorAll('button')].find(
      (candidate) => candidate.textContent?.trim() === label,
    );
    if (!found) {
      throw new Error(`No button ${label}`);
    }
    return found;
  }

  function choose(value: string): void {
    const select = element<HTMLSelectElement>('select');
    select.value = value;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  function type(selector: string, value: string): void {
    const field = element<HTMLInputElement>(selector);
    field.value = value;
    field.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function submit(): void {
    element('form').dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  }
});

function proposal(options: {
  id: string;
  entityName?: string;
  matchedEntity?: StateProposalDto['matchedEntity'];
  previousValue?: string;
  sessionNumber?: number;
  sourceId?: string;
  sourceTitle?: string;
}): StateProposalDto {
  return {
    id: options.id,
    entityName: options.entityName ?? 'La posadera',
    kind: 'npc',
    key: 'ubicación',
    value: 'Puerto Gris',
    matchedEntity: options.matchedEntity ?? null,
    previousValue: options.previousValue ?? null,
    sessionNumber: options.sessionNumber ?? 5,
    knowledgeStatus: 'occurred',
    citation: citation(options.sourceId, options.sourceTitle),
    createdAt: '2026-12-15T10:00:00Z',
  };
}

function citation(sourceId = 's1', sourceTitle = 'Sesión 5'): StateProposalDto['citation'] {
  return {
    sourceId,
    sourceTitle,
    headingPath: ['El muelle'],
    startLine: 5,
    endLine: 7,
    text: 'La posadera se ha mudado a Puerto Gris.',
    sourceState: 'available',
  };
}

function entity(options: { id: string; name: string; location?: string }): StateEntityDto {
  return {
    id: options.id,
    kind: 'npc',
    name: options.name,
    aliases: [],
    facts: options.location
      ? [
          {
            id: 'f1',
            key: 'ubicación',
            value: options.location,
            sessionNumber: 2,
            knowledgeStatus: 'occurred',
            current: true,
            edited: false,
            review: null,
            citation: citation(),
            acceptedAt: '2026-12-15T10:00:00Z',
          },
        ]
      : [],
    createdAt: '2026-12-15T10:00:00Z',
    updatedAt: '2026-12-15T10:00:00Z',
  };
}

class FakeStream implements EventSourceLike {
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

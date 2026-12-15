import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { EventSourceLike } from '../../../../shared/api/event-stream';
import { StateEntityDto, StateFactDto } from '../../../../shared/api/generated/state';
import { SOURCE_EVENT_SOURCE_FACTORY } from '../../../sources/api/source-events';
import { STATE_EVENT_SOURCE_FACTORY } from '../../api/state-events';
import { CampaignStateStore } from '../../state/campaign-state.store';
import { EntityListComponent } from './entity-list.component';

const campaignId = '00000000-0000-0000-0000-0000000000aa';
const stateUrl = `/api/campaigns/${campaignId}/state`;

describe('EntityListComponent', () => {
  let fixture: ComponentFixture<EntityListComponent>;
  let http: HttpTestingController;
  let store: CampaignStateStore;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [EntityListComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        CampaignStateStore,
        { provide: STATE_EVENT_SOURCE_FACTORY, useValue: () => new SilentStream() },
        { provide: SOURCE_EVENT_SOURCE_FACTORY, useValue: () => new SilentStream() },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    store = TestBed.inject(CampaignStateStore);
    store.start(campaignId);
    fixture = TestBed.createComponent(EntityListComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
    fixture.destroy();
  });

  it('says how entities are created when there are none', async () => {
    await flushState([]);
    expect(text()).toContain('Aún no hay entidades.');
    expect(host().querySelector('input')).toBeNull();
  });

  it('groups entities by kind and filters them by name or alias without accents', async () => {
    await flushState([
      entity({ id: 'e1', name: 'Mirela Vos', aliases: ['La posadera'] }),
      entity({ id: 'e2', name: 'Tomás' }),
      entity({ id: 'e3', name: 'Puerto Gris', kind: 'place' }),
    ]);
    expect(texts('h4')).toEqual(['PNJ', 'Lugares']);
    expect(text()).toContain('3 entidades');
    expect(text()).toContain('También: La posadera');

    await type('#state-entity-filter', 'tomas');
    expect(texts('h5')).toEqual(['Tomás']);
    expect(text()).toContain('1 entidad encontrada.');

    await type('#state-entity-filter', 'POSADERA');
    expect(texts('h5')).toEqual(['Mirela Vos']);

    await type('#state-entity-filter', 'nadie');
    expect(text()).toContain('Ninguna entidad se llama así.');
  });

  it('shows current facts with their marks and keeps superseded values as history', async () => {
    await flushState([
      entity({
        id: 'e1',
        facts: [
          fact({ id: 'f1', value: 'Puerto Gris', edited: true }),
          fact({ id: 'f0', value: 'Posada del Cuervo', current: false, sessionNumber: 2 }),
        ],
      }),
    ]);

    const current = element('app-fact-row');
    expect(current.textContent).toContain('Puerto Gris');
    expect(current.textContent).toContain('Sesión 5 · Ocurrido');
    expect(current.textContent).toContain('editado');
    expect(element('details summary').textContent).toContain('Valores anteriores de ubicación (1)');
    expect(element('details app-fact-row').textContent).toContain('Posada del Cuervo');

    button('Ver la cita').click();
    fixture.detectChanges();
    expect(current.querySelector('a')?.getAttribute('href')).toContain('/sources/s1?lines=5-7');
  });

  it('edits only what changed in an entity', async () => {
    await flushState([entity({ id: 'e1', name: 'Mirela', aliases: ['La posadera'] })]);
    button('Editar entidad').click();
    await settle();
    expect(document.activeElement).toBe(element('input[name="name"]'));

    await type('textarea[name="aliases"]', 'La posadera\n\n Vos, la vieja ');
    submit();
    const request = http.expectOne({ method: 'PATCH', url: `${stateUrl}/entities/e1` });
    expect(request.request.body).toEqual({ aliases: ['La posadera', 'Vos, la vieja'] });
    const saved = entity({ id: 'e1', name: 'Mirela', aliases: ['La posadera', 'Vos, la vieja'] });
    request.flush(saved);
    await settle();

    expect(text()).toContain('También: La posadera, Vos, la vieja');
    expect(store.announcement()).toBe('«Mirela» guardada.');
    expect(document.activeElement).toBe(button('Editar entidad'));
    await flushState([saved]);
  });

  it('shows entity field errors beside their fields and a name conflict in the form', async () => {
    await flushState([entity({ id: 'e1' })]);
    button('Editar entidad').click();
    await settle();
    await type('input[name="name"]', '');
    submit();
    http.expectOne(`${stateUrl}/entities/e1`).flush(
      {
        code: 'state_entity_name_invalid',
        errors: {
          name: ['state_entity_name_invalid'],
          aliases: ['state_entity_alias_invalid'],
        },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle();
    expect(element('input[name="name"]').getAttribute('aria-invalid')).toBe('true');
    expect(text()).toContain('Cada alias tiene entre 1 y 120 caracteres.');

    submit();
    http
      .expectOne(`${stateUrl}/entities/e1`)
      .flush({ code: 'state_entity_name_conflict' }, { status: 409, statusText: 'Conflict' });
    await settle();
    expect(element('[role="alert"]').textContent).toContain('ya es de otra entidad');
  });

  it('keeps an alias added while the form was open', async () => {
    await flushState([entity({ id: 'e1', aliases: ['Vieja'] })]);
    button('Editar entidad').click();
    await settle();
    await type('textarea[name="aliases"]', 'Vos');

    void store.reload();
    const now = entity({ id: 'e1', aliases: ['Vieja', 'La posadera'] });
    await flushState([now]);
    submit();
    const request = http.expectOne({ method: 'PATCH', url: `${stateUrl}/entities/e1` });
    expect(request.request.body).toEqual({ aliases: ['Vos', 'La posadera'] });
    request.flush(now);
    await settle();
    await flushState([now]);
  });

  it('returns focus to an entity that moves to another kind', async () => {
    await flushState([entity({ id: 'e1', name: 'El Ancla' }), entity({ id: 'e2', name: 'Tomás' })]);
    button('Editar entidad').click();
    await settle();
    submit();
    const moved = entity({ id: 'e1', name: 'El Ancla', kind: 'place' });
    http.expectOne({ method: 'PATCH', url: `${stateUrl}/entities/e1` }).flush(moved);
    await settle();

    expect(texts('h4')).toEqual(['PNJ', 'Lugares']);
    expect(document.activeElement?.textContent?.trim()).toBe('El Ancla');
    await flushState([entity({ id: 'e2', name: 'Tomás' }), moved]);
  });

  it('keeps what is being written when the filter hides its entity', async () => {
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1' })] })]);
    button('Editar').click();
    await settle();
    await type('input[name="value"]', 'El vado');
    await type('#state-entity-filter', 'nadie');
    expect(host().querySelector('form')).toBeNull();

    await type('#state-entity-filter', '');
    expect((element('input[name="value"]') as HTMLInputElement).value).toBe('El vado');
  });

  it('keeps what is being written when the fact is superseded', async () => {
    const edited = fact({ id: 'f1' });
    await flushState([entity({ id: 'e1', facts: [edited] })]);
    button('Editar').click();
    await settle();
    await type('input[name="value"]', 'El vado');
    element('input[name="value"]').focus();

    void store.reload();
    const newer = fact({ id: 'f2', value: 'El faro', sessionNumber: 6 });
    await flushState([entity({ id: 'e1', facts: [newer, { ...edited, current: false }] })]);
    const field = element('details[open] input[name="value"]') as HTMLInputElement;
    expect(field.value).toBe('El vado');
    expect(document.activeElement).toBe(field);
  });

  it('keeps an open fact form when its entity moves to an earlier kind', async () => {
    const other = entity({ id: 'e2', name: 'Tomás' });
    const harbour = entity({ id: 'e3', name: 'Puerto Gris', kind: 'place' });
    const moving = entity({
      id: 'e1',
      name: 'El Ancla',
      kind: 'place',
      facts: [fact({ id: 'f1' })],
    });
    await flushState([other, moving, harbour]);
    button('Editar').click();
    await settle();
    await type('input[name="value"]', 'El vado');

    void store.reload();
    await flushState([{ ...moving, kind: 'npc' }, other, harbour]);
    expect(texts('h5')).toEqual(['El Ancla', 'Tomás', 'Puerto Gris']);
    expect((element('input[name="value"]') as HTMLInputElement).value).toBe('El vado');

    button('Cancelar').click();
    await type('#state-entity-filter', 'nadie');
    await type('#state-entity-filter', '');
    expect(host().querySelector('form')).toBeNull();
  });

  it('keeps a correction that could not be saved while its row was hidden', async () => {
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1' })] })]);
    button('Editar').click();
    await settle();
    await type('input[name="value"]', 'El vado');
    submit();
    await type('#state-entity-filter', 'nadie');
    http
      .expectOne({ method: 'PATCH', url: `${stateUrl}/facts/f1` })
      .flush(null, { status: 500, statusText: 'Error' });
    await settle();

    await type('#state-entity-filter', '');
    expect((element('input[name="value"]') as HTMLInputElement).value).toBe('El vado');
  });

  it('shows one current value when an edited key joins another history', async () => {
    const moved = { ...fact({ id: 'f1', value: 'El faro', sessionNumber: 6 }), key: 'paradero' };
    const joined = fact({ id: 'f2', value: 'Puerto Gris' });
    const elsewhere = entity({ id: 'e2', name: 'Tomás', facts: [fact({ id: 'f3' })] });
    await flushState([entity({ id: 'e1', facts: [moved, joined] }), elsewhere]);
    button('Editar').click();
    await settle();
    await type('input[name="key"]', joined.key);
    submit();
    http
      .expectOne({ method: 'PATCH', url: `${stateUrl}/facts/f1` })
      .flush({ ...moved, key: joined.key });
    await settle();

    const [first, second] = store.entities();
    expect(first.facts.filter(({ current }) => current).map(({ id }) => id)).toEqual(['f1']);
    expect(second.facts[0].current).toBe(true);
    expect(texts('details app-fact-row')).toHaveLength(1);
    await flushState([
      entity({
        id: 'e1',
        facts: [
          { ...moved, key: joined.key },
          { ...joined, current: false },
        ],
      }),
      elsewhere,
    ]);
  });

  it('shows the previous value and focuses it after deleting the current one', async () => {
    const older = fact({ id: 'f0', value: 'Posada del Cuervo', current: false });
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1' }), older] })]);
    button('Borrar').click();
    await settle();
    button('Borrar').click();
    http
      .expectOne({ method: 'DELETE', url: `${stateUrl}/facts/f1` })
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();

    expect(texts('app-fact-row')).toHaveLength(1);
    expect(document.activeElement?.textContent).toContain('Posada del Cuervo');
    await flushState([entity({ id: 'e1', facts: [{ ...older, current: true }] })]);
  });

  it('says in the history that an older value waits for review', async () => {
    await flushState([
      entity({
        id: 'e1',
        facts: [fact({ id: 'f1' }), fact({ id: 'f0', current: false, review: 'source_updated' })],
      }),
    ]);
    expect(element('summary').textContent?.replace(/\s+/g, ' ')).toContain('(1, 1 por revisar)');
  });

  it('does not open a form while it looks for a citation', async () => {
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1', review: 'source_updated' })] })]);
    button('Re-citar').click();
    button('Editar').click();
    await settle();
    expect(host().querySelector('form')).toBeNull();
    http.expectOne(`${stateUrl}/facts/f1/recite`).flush({ fact: fact({ id: 'f1' }), found: true });
    await settle();
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1' })] })]);
  });

  it('deletes an entity after confirming and moves focus to the next one', async () => {
    await flushState([entity({ id: 'e1', name: 'Mirela' }), entity({ id: 'e2', name: 'Tomás' })]);
    button('Borrar entidad').click();
    await settle();
    expect(text()).toContain('¿Borrar «Mirela»?');
    http.expectNone(`${stateUrl}/entities/e1`);

    button('Borrar entidad').click();
    http
      .expectOne({ method: 'DELETE', url: `${stateUrl}/entities/e1` })
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    expect(texts('h5')).toEqual(['Tomás']);
    expect(document.activeElement?.textContent?.trim()).toBe('Tomás');
    await flushState([entity({ id: 'e2', name: 'Tomás' })]);
  });

  it('edits a fact and returns focus to its action', async () => {
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1' })] })]);
    button('Editar').click();
    await settle();
    await type('input[name="value"]', 'El vado');
    submit();
    const request = http.expectOne({ method: 'PATCH', url: `${stateUrl}/facts/f1` });
    expect(request.request.body).toEqual({ value: 'El vado' });
    const saved = fact({ id: 'f1', value: 'El vado', edited: true });
    request.flush(saved);
    await settle();

    expect(element('app-fact-row').textContent).toContain('El vado');
    expect(document.activeElement).toBe(button('Editar'));
    await flushState([entity({ id: 'e1', facts: [saved] })]);
  });

  it('deletes a fact after confirming, without keeping the question for the older value', async () => {
    const older = fact({ id: 'f0', value: 'Posada del Cuervo', current: false });
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1' }), older] })]);
    button('Borrar').click();
    await settle();
    expect(text()).toContain('Volverá a valer el valor anterior.');

    button('Borrar').click();
    const request = http.expectOne({ method: 'DELETE', url: `${stateUrl}/facts/f1` });
    // The reload of the state event can arrive before the answer.
    void store.reload();
    await flushState([entity({ id: 'e1', facts: [{ ...older, current: true }] })]);
    request.flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    await flushState([entity({ id: 'e1', facts: [{ ...older, current: true }] })]);

    expect(element('app-fact-row').textContent).toContain('Posada del Cuervo');
    expect(text()).not.toContain('¿Borrar');
  });

  it('keeps a flagged fact', async () => {
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1', review: 'source_removed' })] })]);
    expect(text()).toContain('Hay 1 dato por revisar');
    expect(text()).toContain('Revisar: la fuente de este dato se ha quitado.');
    expect(texts('button')).not.toContain('Re-citar');

    button('Mantener').focus();
    button('Mantener').click();
    http.expectOne(`${stateUrl}/facts/f1/keep`).flush(fact({ id: 'f1' }));
    await settle();
    expect(text()).not.toContain('Revisar:');
    expect(document.activeElement).toBe(element('[data-fact]'));
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1' })] })]);
  });

  it('cites a fact again and shows the new citation', async () => {
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1', review: 'source_updated' })] })]);
    button('Re-citar').click();
    fixture.detectChanges();
    expect(texts('button')).toContain('Buscando en la fuente…');

    const cited = fact({ id: 'f1', text: 'Vive en Puerto Gris desde el invierno.' });
    http.expectOne(`${stateUrl}/facts/f1/recite`).flush({ fact: cited, found: true });
    await settle();
    expect(text()).toContain('Vive en Puerto Gris desde el invierno.');
    expect(text()).not.toContain('Revisar:');
    await flushState([entity({ id: 'e1', facts: [cited] })]);
  });

  it('says when the current version no longer states the fact', async () => {
    const flagged = fact({ id: 'f1', review: 'source_updated' });
    await flushState([entity({ id: 'e1', facts: [flagged] })]);
    button('Re-citar').click();
    http.expectOne(`${stateUrl}/facts/f1/recite`).flush({ fact: flagged, found: false });
    await settle();
    await flushState([entity({ id: 'e1', facts: [flagged] })]);

    expect(text()).toContain('No se ha encontrado este dato en la fuente; sigue marcado');
    expect(texts('button')).toContain('Re-citar');
  });

  it.each([
    ['state_source_too_large', 409, 'pasa de 200 KB'],
    ['ai_provider_unavailable', 503, 'El servicio de IA no está disponible'],
  ])('explains %s when citing again', async (code, status, message) => {
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1', review: 'source_updated' })] })]);
    button('Re-citar').click();
    http.expectOne(`${stateUrl}/facts/f1/recite`).flush({ code }, { status, statusText: 'Error' });
    await settle();
    expect(element('[role="alert"]').textContent).toContain(message);
  });

  it('drops a fact that was deleted elsewhere', async () => {
    await flushState([entity({ id: 'e1', facts: [fact({ id: 'f1', review: 'source_removed' })] })]);
    button('Mantener').click();
    http
      .expectOne(`${stateUrl}/facts/f1/keep`)
      .flush({ code: 'state_fact_not_found' }, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(text()).toContain('Sin datos.');
    expect(store.announcement()).toBe('Este dato ya no existe.');
    await flushState([entity({ id: 'e1' })]);
  });

  async function flushState(entities: StateEntityDto[]): Promise<void> {
    http.expectOne(`${stateUrl}/proposals`).flush({ proposals: [] });
    http.expectOne({ method: 'GET', url: `${stateUrl}/entities` }).flush({ entities });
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
    return (host().textContent ?? '').replace(/\s+/g, ' ');
  }

  function texts(selector: string): string[] {
    return [...host().querySelectorAll(selector)].map((found) => found.textContent?.trim() ?? '');
  }

  function element(selector: string): HTMLElement {
    const found = host().querySelector<HTMLElement>(selector);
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

  async function type(selector: string, value: string): Promise<void> {
    const field = element(selector) as HTMLInputElement;
    field.value = value;
    field.dispatchEvent(new Event('input'));
    await settle();
  }

  function submit(): void {
    element('form').dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  }
});

function entity(options: {
  id: string;
  name?: string;
  kind?: StateEntityDto['kind'];
  aliases?: string[];
  facts?: StateFactDto[];
}): StateEntityDto {
  return {
    id: options.id,
    kind: options.kind ?? 'npc',
    name: options.name ?? 'Mirela Vos',
    aliases: options.aliases ?? [],
    facts: options.facts ?? [],
    createdAt: '2026-12-15T10:00:00Z',
    updatedAt: '2026-12-15T10:00:00Z',
  };
}

function fact(options: {
  id: string;
  value?: string;
  current?: boolean;
  edited?: boolean;
  sessionNumber?: number;
  review?: StateFactDto['review'];
  text?: string;
}): StateFactDto {
  return {
    id: options.id,
    key: 'ubicación',
    value: options.value ?? 'Puerto Gris',
    sessionNumber: options.sessionNumber ?? 5,
    knowledgeStatus: 'occurred',
    current: options.current ?? true,
    edited: options.edited ?? false,
    review: options.review ?? null,
    citation: {
      sourceId: 's1',
      sourceTitle: 'Sesión 5',
      headingPath: ['El muelle'],
      startLine: 5,
      endLine: 7,
      text: options.text ?? 'La posadera se ha mudado a Puerto Gris.',
      sourceState: 'available',
    },
    acceptedAt: '2026-12-15T10:00:00Z',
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

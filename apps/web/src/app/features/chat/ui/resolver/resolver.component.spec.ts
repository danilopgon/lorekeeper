import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ChatCitationDto, ChatTurnDto } from '../../../../shared/api/generated/chat';
import { SourceDto } from '../../../../shared/api/generated/sources';
import { ResolverComponent } from './resolver.component';

const campaignId = '00000000-0000-4000-8000-0000000000aa';
const pastesUrl = `/api/campaigns/${campaignId}/sources/pastes`;

describe('ResolverComponent', () => {
  let fixture: ComponentFixture<ResolverComponent>;
  let http: HttpTestingController;
  let requested: number[];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ResolverComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ResolverComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.componentRef.setInput('turn', turn());
    requested = [];
    fixture.componentInstance.citationRequested.subscribe((number) => requested.push(number));
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('opens a form with the fragments in conflict and a proposed title', async () => {
    await start();

    expect(root().querySelector('h4')?.textContent).toContain('Resolver la contradicción');
    const conflicts = [...root().querySelectorAll('li button')].map((button) =>
      button.textContent?.replace(/\s+/g, ' ').trim(),
    );
    expect(conflicts).toEqual(['[2] Orsino · asesino: Kael · editado', '[1] Sesión 4']);
    expect(titleInput().value).toBe('Resolución: ¿Quién mató a Orsino?');
    expect(document.activeElement).toBe(textArea());
    expect(resolveButton()?.getAttribute('aria-expanded')).toBe('true');
    expect(resolveButton()?.getAttribute('aria-controls')).toBe(
      root().querySelector('section')?.id,
    );

    (root().querySelectorAll('li button')[0] as HTMLButtonElement).click();
    expect(requested).toEqual([2]);
  });

  it('saves the canonical version as a canon paste and stays offered', async () => {
    await start();
    await type(textArea(), 'Kael mató a Orsino.');

    submit();
    const request = http.expectOne(pastesUrl);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      title: 'Resolución: ¿Quién mató a Orsino?',
      text: 'Kael mató a Orsino.',
      category: null,
      knowledgeStatus: 'canon',
    });
    expect(submitButton().getAttribute('aria-disabled')).toBe('true');
    submit();
    http.expectNone(pastesUrl);
    cancelButton().click();
    expect(root().querySelector('form')).not.toBeNull();
    request.flush(source({ sessionNumber: null }));
    await settle();

    const saved = root().querySelector('[role="status"]');
    expect(saved?.textContent).toContain('Resolución guardada como fuente canon');
    expect(saved?.textContent).not.toContain('Sesión');
    expect(document.activeElement).toBe(saved);
    expect(saved?.querySelector('a')?.getAttribute('href')).toBe(
      `/campaigns/${campaignId}/sources`,
    );
    expect(resolveButton()).not.toBeNull();
    expect(root().querySelector('form')).toBeNull();
  });

  it('says which session number the resolution was given', async () => {
    await start();
    await type(textArea(), 'Kael mató a Orsino.');
    submit();
    http.expectOne(pastesUrl).flush(source({ sessionNumber: 4 }));
    await settle();

    expect(root().querySelector('[role="status"]')?.textContent).toContain(', Sesión 4.');
  });

  it('asks for the canonical version before sending anything', async () => {
    await start();

    submit();
    await settle();

    http.expectNone(pastesUrl);
    expect(textArea().getAttribute('aria-invalid')).toBe('true');
    expect(root().textContent).toContain('Escribe la versión canónica.');
  });

  it('shows a field error beside its field and keeps the text', async () => {
    await start();
    await type(textArea(), 'Kael mató a Orsino.');

    submit();
    http
      .expectOne(pastesUrl)
      .flush({ code: 'source_title_invalid' }, { status: 400, statusText: 'Bad Request' });
    await settle();

    expect(titleInput().getAttribute('aria-invalid')).toBe('true');
    expect(textArea().value).toBe('Kael mató a Orsino.');
    expect(document.activeElement).toBe(titleInput());
  });

  it('shows a content error beside the canonical version', async () => {
    await start();
    await type(textArea(), 'Kael mató a Orsino.');

    submit();
    http
      .expectOne(pastesUrl)
      .flush({ code: 'source_too_large' }, { status: 400, statusText: 'Bad Request' });
    await settle();

    expect(textArea().getAttribute('aria-invalid')).toBe('true');
    expect(root().querySelector('[role="alert"]')).toBeNull();
  });

  it('shows an error for a field the form does not have as an alert', async () => {
    await start();
    await type(textArea(), 'Kael mató a Orsino.');

    submit();
    http
      .expectOne(pastesUrl)
      .flush({ code: 'source_session_number_invalid' }, { status: 400, statusText: 'Bad Request' });
    await settle();

    expect(root().querySelector('[role="alert"]')).not.toBeNull();
    expect(titleInput().getAttribute('aria-invalid')).toBeNull();
  });

  it('shows any other failure as a recoverable message with the form still open', async () => {
    await start();
    await type(textArea(), 'Kael mató a Orsino.');

    submit();
    http.expectOne(pastesUrl).error(new ProgressEvent('error'));
    await settle();

    expect(root().querySelector('[role="alert"]')).not.toBeNull();
    expect(textArea().value).toBe('Kael mató a Orsino.');
  });

  it('closes on Cancelar and returns focus to Resolver', async () => {
    await start();

    cancelButton().click();
    await settle();

    expect(root().querySelector('form')).toBeNull();
    expect(document.activeElement).toBe(resolveButton());
    expect(resolveButton()?.getAttribute('aria-expanded')).toBe('false');
  });

  async function start(): Promise<void> {
    resolveButton()!.click();
    await settle();
  }

  async function type(field: HTMLInputElement | HTMLTextAreaElement, value: string): Promise<void> {
    field.value = value;
    field.dispatchEvent(new Event('input'));
    await settle();
  }

  function submit(): void {
    submitButton().click();
    fixture.detectChanges();
  }

  async function settle(): Promise<void> {
    // Lets a settled request's promise continue before rendering.
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function root(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function resolveButton(): HTMLButtonElement | null {
    return root().querySelector('[data-action="resolve"]');
  }

  function titleInput(): HTMLInputElement {
    return root().querySelector('input[name="title"]')!;
  }

  function textArea(): HTMLTextAreaElement {
    return root().querySelector('textarea[name="text"]')!;
  }

  function cancelButton(): HTMLButtonElement {
    return [...root().querySelectorAll('button')].find(
      (button) => button.textContent?.trim() === 'Cancelar',
    )!;
  }

  function submitButton(): HTMLButtonElement {
    return root().querySelector('button[type="submit"]')!;
  }
});

function turn(): ChatTurnDto {
  return {
    id: '00000000-0000-4000-8000-0000000000cc',
    ordinal: 1,
    question: '¿Quién mató a Orsino?',
    state: 'completed',
    answer: 'Las notas se contradicen sobre Orsino [2][1].',
    grounding: 'cited',
    contradiction: [2, 1],
    citations: [
      citation(1, 'Sesión 4'),
      citation(2, 'Notas de Orsino', {
        factId: '00000000-0000-4000-8000-000000000201',
        entity: 'Orsino',
        key: 'asesino',
        value: 'Kael',
        edited: true,
      }),
    ],
    errorCode: null,
    createdAt: '2026-12-14T10:00:00Z',
    completedAt: '2026-12-14T10:00:05Z',
  };
}

function citation(
  number: number,
  sourceTitle: string,
  fact: ChatCitationDto['fact'] = null,
): ChatCitationDto {
  return {
    id: `00000000-0000-4000-8000-00000000000${number}`,
    number,
    role: 'cited',
    sourceId: `00000000-0000-4000-8000-00000000010${number}`,
    sourceTitle,
    knowledgeStatus: 'occurred',
    sessionNumber: null,
    headingPath: [],
    startLine: 1,
    endLine: 1,
    text: 'Texto.',
    fact,
  };
}

function source(overrides: Partial<SourceDto>): SourceDto {
  return {
    id: '00000000-0000-4000-8000-0000000000ff',
    campaignId,
    title: 'Resolución: ¿Quién mató a Orsino?',
    origin: 'paste',
    category: null,
    knowledgeStatus: 'canon',
    sessionNumber: null,
    availability: 'unavailable',
    lastPublishedAt: null,
    processing: { state: 'queued', errorCode: null, attempts: 0 },
    semanticIndex: null,
    createdAt: '2026-12-14T10:01:00Z',
    updatedAt: '2026-12-14T10:01:00Z',
    ...overrides,
  };
}

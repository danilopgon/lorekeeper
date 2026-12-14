import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { ChatCitationDto, ChatThreadDto, ChatTurnDto } from '../../../../shared/api/generated/chat';
import { ChatThreadComponent } from './chat-thread.component';

const campaignId = '00000000-0000-4000-8000-0000000000aa';
const threadId = '00000000-0000-4000-8000-0000000000bb';
const threadUrl = `/api/campaigns/${campaignId}/chat/threads/${threadId}`;

describe('ChatThreadComponent', () => {
  let fixture: ComponentFixture<ChatThreadComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ChatThreadComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ChatThreadComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.componentRef.setInput('threadId', threadId);
  });

  afterEach(() => http.verify());

  it('shows each answer as text with its markers linking to the cited fragments', async () => {
    (await expectThread()).flush(
      thread([
        turn({
          answer: 'Tomás muere en el río [1]. <b>Lo</b> lloran [9].',
          citations: [citation({ number: 1 })],
        }),
      ]),
    );
    await settle();

    expect(heading()).toBe('¿Está vivo Tomás?');
    const answer = element('article p');
    expect(answer.textContent).toContain('<b>Lo</b> lloran [9].');
    expect(answer.querySelector('b')).toBeNull();
    const marker = element<HTMLButtonElement>('button[aria-label="[1] Ir a la cita"]');
    marker.click();
    const cited = element('ol[aria-label="Fragmentos citados"] li');
    expect(document.activeElement).toBe(cited);
    expect(cited.textContent).toContain('Sesión 2');
    expect(cited.textContent).toContain('El río, líneas 3–7');
    expect(cited.textContent).toContain('Ocurrido, Sesión 2');
    expect(cited.textContent).toContain('Tomás muere en el río.');
  });

  it('marks a limitation and lists the closest fragments apart from cited ones', async () => {
    (await expectThread()).flush(
      thread([
        turn({
          grounding: 'limitation',
          answer: 'Las notas no dicen quién es su hermano.',
          citations: [citation({ number: null, role: 'closest', knowledgeStatus: 'unknown' })],
        }),
      ]),
    );
    await settle();

    expect(text()).toContain('Las notas no lo recogen');
    expect(text()).toContain('Fragmentos más cercanos');
    expect(text()).toContain('Desconocido, Sesión 2');
    expect(root().querySelector('ol[aria-label="Fragmentos citados"]')).toBeNull();
  });

  it('keeps citation markers usable inside a limitation', async () => {
    (await expectThread()).flush(
      thread([
        turn({
          grounding: 'limitation',
          answer: 'Las notas no lo dicen. Mirela aparece en el puerto [1].',
          citations: [citation({ number: 1 })],
        }),
      ]),
    );
    await settle();

    expect(text()).toContain('Las notas no lo recogen');
    element<HTMLButtonElement>('button[aria-label="[1] Ir a la cita"]').click();
    expect(document.activeElement).toBe(element('ol[aria-label="Fragmentos citados"] li'));
  });

  it('never shows the previous thread while the next one loads', async () => {
    (await expectThread()).flush(thread([turn({})]));
    await settle();
    expect(heading()).toBe('¿Está vivo Tomás?');

    fixture.componentRef.setInput('threadId', '00000000-0000-4000-8000-0000000000ff');
    fixture.detectChanges();
    await vi.waitFor(() => {
      http.expectOne(
        `/api/campaigns/${campaignId}/chat/threads/00000000-0000-4000-8000-0000000000ff`,
      );
    });

    expect(heading()).toBe('Cargando conversación…');
  });

  it('shows a failed turn as an error, never as an answer', async () => {
    (await expectThread()).flush(
      thread([
        turn({
          state: 'failed',
          answer: null,
          grounding: null,
          errorCode: 'ai_response_truncated',
        }),
      ]),
    );
    await settle();

    expect(text()).toContain('La respuesta se cortó antes de terminar.');
  });

  it('renames the thread and returns focus to Renombrar', async () => {
    (await expectThread()).flush(thread([turn({})]));
    await settle();

    element<HTMLButtonElement>('#thread-rename').click();
    await settle();
    const input = element<HTMLInputElement>('#thread-title');
    input.value = 'Tomás';
    input.dispatchEvent(new Event('input'));
    element<HTMLFormElement>('form').dispatchEvent(new Event('submit'));

    const rename = await expectRequest('PATCH');
    expect(rename.request.body).toEqual({ title: 'Tomás' });
    rename.flush(summary('Tomás'));
    (await expectThread()).flush({ ...thread([turn({})]), title: 'Tomás' });
    await settle();

    expect(heading()).toBe('Tomás');
    expect(document.activeElement).toBe(element('#thread-rename'));
  });

  it('shows an invalid title next to its field', async () => {
    (await expectThread()).flush(thread([]));
    await settle();

    element<HTMLButtonElement>('#thread-rename').click();
    await settle();
    element<HTMLFormElement>('form').dispatchEvent(new Event('submit'));
    (await expectRequest('PATCH')).flush(
      { code: 'chat_thread_title_invalid' },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle();

    const input = element('#thread-title');
    expect(input.getAttribute('aria-invalid')).toBe('true');
    expect(element('#thread-title-error').textContent).toContain('entre 1 y 120 caracteres');
  });

  it('deletes the thread after confirming and goes back to the list', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    (await expectThread()).flush(thread([]));
    await settle();

    element<HTMLButtonElement>('#thread-delete').click();
    await settle();
    expect(document.activeElement).toBe(element('#thread-delete-confirm'));
    element<HTMLButtonElement>('#thread-delete-confirm').click();
    (await expectRequest('DELETE')).flush(null, { status: 204, statusText: 'No Content' });
    await settle();

    expect(navigate).toHaveBeenCalledWith(['/campaigns', campaignId, 'chat'], {
      state: { focusChatListHeading: true },
    });
  });

  it('does not leave for the list when the operator moved to another thread meanwhile', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    (await expectThread()).flush(thread([]));
    await settle();
    element<HTMLButtonElement>('#thread-delete').click();
    await settle();
    element<HTMLButtonElement>('#thread-delete-confirm').click();
    const deletion = await expectRequest('DELETE');

    fixture.componentRef.setInput('threadId', '00000000-0000-4000-8000-0000000000ff');
    deletion.flush(null, { status: 204, statusText: 'No Content' });
    await vi.waitFor(() => {
      http.expectOne(
        `/api/campaigns/${campaignId}/chat/threads/00000000-0000-4000-8000-0000000000ff`,
      );
    });

    expect(navigate).not.toHaveBeenCalled();
  });

  it('says when the thread does not exist', async () => {
    (await expectThread()).flush(
      { code: 'chat_thread_not_found' },
      { status: 404, statusText: 'Not Found' },
    );
    await settle();

    expect(heading()).toBe('Conversación no encontrada');
  });

  async function expectThread(): Promise<TestRequest> {
    return expectRequest('GET');
  }

  async function expectRequest(method: string): Promise<TestRequest> {
    fixture.detectChanges();
    let request: TestRequest | undefined;
    await vi.waitFor(() => {
      request = http.expectOne({ method, url: threadUrl });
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

  function root(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function element<T extends HTMLElement = HTMLElement>(selector: string): T {
    const found = root().querySelector<T>(selector);
    expect(found, selector).not.toBeNull();
    return found!;
  }

  function heading(): string {
    return element('h2').textContent?.trim() ?? '';
  }

  function text(): string {
    return root().textContent ?? '';
  }
});

function thread(turns: ChatTurnDto[]): ChatThreadDto {
  return { ...summary('¿Está vivo Tomás?'), turns };
}

function summary(title: string): Omit<ChatThreadDto, 'turns'> {
  return {
    id: threadId,
    campaignId,
    title,
    createdAt: '2026-12-13T10:00:00Z',
    lastActivityAt: '2026-12-13T10:00:00Z',
  };
}

function turn(overrides: Partial<ChatTurnDto>): ChatTurnDto {
  return {
    id: '00000000-0000-4000-8000-0000000000cc',
    ordinal: 1,
    question: '¿Está vivo Tomás?',
    state: 'completed',
    answer: 'Tomás muere en el río [1].',
    grounding: 'cited',
    citations: [],
    errorCode: null,
    createdAt: '2026-12-13T10:00:00Z',
    completedAt: '2026-12-13T10:00:05Z',
    ...overrides,
  };
}

function citation(overrides: Partial<ChatCitationDto>): ChatCitationDto {
  return {
    id: '00000000-0000-4000-8000-0000000000dd',
    number: 1,
    role: 'cited',
    sourceId: '00000000-0000-4000-8000-0000000000ee',
    sourceTitle: 'Sesión 2',
    knowledgeStatus: 'occurred',
    sessionNumber: 2,
    headingPath: ['El río'],
    startLine: 3,
    endLine: 7,
    text: 'Tomás muere en el río.',
    ...overrides,
  };
}

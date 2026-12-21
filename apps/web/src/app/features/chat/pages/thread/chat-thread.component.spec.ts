import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { ChatCitationDto, ChatThreadDto, ChatTurnDto } from '../../../../shared/api/generated/chat';
import { CHAT_FETCH } from '../../api/chat-turn-stream';
import { FakeChatFetch } from '../../api/fake-chat-fetch';
import { ChatDrafts } from '../../state/chat-drafts.service';
import { ChatThreadComponent } from './chat-thread.component';

const campaignId = '00000000-0000-4000-8000-0000000000aa';
const threadId = '00000000-0000-4000-8000-0000000000bb';
const threadUrl = `/api/campaigns/${campaignId}/chat/threads/${threadId}`;

describe('ChatThreadComponent', () => {
  let fixture: ComponentFixture<ChatThreadComponent>;
  let http: HttpTestingController;
  let fake: FakeChatFetch;

  beforeEach(async () => {
    fake = new FakeChatFetch();
    await TestBed.configureTestingModule({
      imports: [ChatThreadComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: CHAT_FETCH, useValue: fake.fetch },
      ],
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

  it('shows a cited fact of the state before the note it was accepted from', async () => {
    const fact = { factId: 'f1', entity: 'Tomás', key: 'estado', value: 'muerto', edited: true };
    (await expectThread()).flush(
      thread([
        turn({
          answer: 'Tomás está muerto [1] [2].',
          citations: [
            citation({ id: 'c1', number: 1, fact }),
            citation({ id: 'c2', number: 2, fact: { ...fact, edited: false } }),
          ],
        }),
      ]),
    );
    await settle();

    const [edited, accepted] = [
      ...root().querySelectorAll('ol[aria-label="Fragmentos citados"] li'),
    ].map((item) => item.textContent?.replace(/\s+/g, ' ').trim());
    expect(edited).toMatch(/^\[1\] ?Dato aceptado Tomás · estado: muerto · editado/);
    expect(edited).toContain('Aceptado de Sesión 2');
    expect(edited).toContain('Tomás muere en el río.');
    expect(accepted).not.toContain('editado');
    const link = element<HTMLAnchorElement>('ol[aria-label="Fragmentos citados"] a');
    expect(link.getAttribute('href')).toBe(`/campaigns/${campaignId}/state`);
    expect(link.getAttribute('aria-label')).toBe('Ver en Estado: Tomás, estado');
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

  it('offers Resolver only on a completed answer that marks a contradiction', async () => {
    (await expectThread()).flush(
      thread([
        turn({ id: 'a', ordinal: 1, citations: [citation({ id: 'c1', number: 1 })] }),
        turn({
          id: 'b',
          ordinal: 2,
          answer: 'Las notas se contradicen sobre Tomás [1][2].',
          contradiction: [1, 2],
          citations: [citation({ id: 'c2', number: 1 }), citation({ id: 'c3', number: 2 })],
        }),
      ]),
    );
    await settle();

    const resolvers = root().querySelectorAll('[data-action="resolve"]');
    expect(resolvers).toHaveLength(1);
    expect(resolvers[0].closest('article')?.querySelector('h3')?.id).toBe('question-b');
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

  it('streams an answer as it is written and clears the draft once the question is accepted', async () => {
    (await expectThread()).flush(thread([]));
    await settle();
    type('¿Está vivo Tomás?');
    send();
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    const body = fake.last().stream;
    expect(fake.last().url).toBe(`${threadUrl}/turns`);

    const streaming = turn({
      state: 'streaming',
      answer: null,
      grounding: null,
      completedAt: null,
    });
    body.send('turn-started', { campaignId, threadId, turn: streaming });
    await settle();
    expect(question().value).toBe('');
    expect(TestBed.inject(ChatDrafts).read(campaignId, threadId)).toBe('');
    expect(text()).toContain('Respondiendo…');
    expect(status()).toBe('Respondiendo…');
    expect(sendButton().getAttribute('aria-disabled')).toBe('true');

    body.send('citation', { campaignId, threadId, turnId: streaming.id, citation: citation({}) });
    body.send('answer-delta', { campaignId, threadId, turnId: streaming.id, text: 'Tomás muere ' });
    body.send('answer-delta', {
      campaignId,
      threadId,
      turnId: streaming.id,
      text: 'en el río [1].',
    });
    await settle();
    expect(element('article p').textContent).toContain('Tomás muere en el río');
    expect(root().querySelector('button[aria-label="[1] Ir a la cita"]')).not.toBeNull();

    const completed = turn({ citations: [citation({})] });
    body.send('turn-completed', { campaignId, threadId, turn: completed });
    body.close();
    (await expectThread()).flush(thread([completed]));
    await settle();
    expect(status()).toBe('Respuesta lista.');
    expect(text()).not.toContain('Respondiendo…');
    expect(sendButton().getAttribute('aria-disabled')).toBeNull();
  });

  it('stops showing a streaming answer when the operator switches thread', async () => {
    (await expectThread()).flush(thread([]));
    await settle();
    type('¿Está vivo Tomás?');
    send();
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    const request = fake.last();
    request.stream.send('turn-started', {
      campaignId,
      threadId,
      turn: turn({ state: 'streaming', answer: null, grounding: null }),
    });
    await settle();

    fixture.componentRef.setInput('threadId', '00000000-0000-4000-8000-0000000000ff');
    fixture.detectChanges();
    await vi.waitFor(() => {
      http
        .expectOne(`/api/campaigns/${campaignId}/chat/threads/00000000-0000-4000-8000-0000000000ff`)
        .flush({ ...thread([]), id: '00000000-0000-4000-8000-0000000000ff', title: 'Otra' });
    });
    await settle();

    expect(request.init.signal?.aborted).toBe(true);
    expect(heading()).toBe('Otra');
    expect(text()).not.toContain('¿Está vivo Tomás?');
    expect(status()).toBe('');
  });

  it('keeps the draft and says why when the question is refused', async () => {
    (await expectThread()).flush(thread([]));
    await settle();
    fake.respondWith(
      new Response(JSON.stringify({ status: 400, code: 'chat_question_invalid' }), {
        status: 400,
        headers: { 'Content-Type': 'application/problem+json' },
      }),
    );
    type('¿Está vivo Tomás?');
    send();
    (await expectThread()).flush(thread([]));
    await settle();

    expect(element('#chat-question-error').textContent).toContain(
      'Escribe una pregunta de hasta 1.000 caracteres.',
    );
    expect(question().value).toBe('¿Está vivo Tomás?');
  });

  it('does not send a blank question', async () => {
    (await expectThread()).flush(thread([]));
    await settle();
    type('   ');
    send();
    await settle();

    expect(element('#chat-question-error').textContent).toContain('Escribe una pregunta.');
    expect(fake.requests).toHaveLength(0);
  });

  it('retries a failed last turn', async () => {
    const failed = turn({
      state: 'failed',
      answer: null,
      grounding: null,
      errorCode: 'ai_provider_unavailable',
    });
    (await expectThread()).flush(thread([failed]));
    await settle();

    element<HTMLButtonElement>('article button').click();
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    expect(fake.last().url).toBe(`${threadUrl}/turns/${failed.id}/retry`);
    const body = fake.last().stream;
    body.send('turn-started', {
      campaignId,
      threadId,
      turn: { ...failed, state: 'streaming', errorCode: null },
    });
    await settle();
    expect(text()).toContain('Respondiendo…');
    expect(text()).not.toContain('Reintentar');
    expect(document.activeElement?.id).toBe(`question-${failed.id}`);

    body.send('turn-failed', {
      campaignId,
      threadId,
      turnId: failed.id,
      errorCode: 'ai_provider_unavailable',
    });
    body.close();
    (await expectThread()).flush(thread([failed]));
    await settle();
    expect(status()).toBe('El servicio de IA no está disponible ahora mismo.');
    expect(element('article button').textContent).toContain('Reintentar');
  });

  it('loads the thread again while a turn streams for another request', async () => {
    const streaming = turn({ state: 'streaming', answer: null, grounding: null });
    (await expectThread()).flush(thread([streaming]));
    await settle();
    expect(sendButton().getAttribute('aria-disabled')).toBe('true');

    await vi.waitFor(() => http.expectOne(threadUrl).flush(thread([turn({})])), { timeout: 4000 });
    await settle();

    expect(text()).not.toContain('Respondiendo…');
    expect(sendButton().getAttribute('aria-disabled')).toBeNull();
  });

  it('shows a turn that ends while the thread is still loading', async () => {
    TestBed.inject(ChatDrafts).handOver(campaignId, threadId, '¿Está vivo Tomás?');
    const first = await expectThread();
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    const failed = turn({
      state: 'failed',
      answer: null,
      grounding: null,
      errorCode: 'ai_provider_unavailable',
    });
    const body = fake.last().stream;
    body.send('turn-started', {
      campaignId,
      threadId,
      turn: { ...failed, state: 'streaming', errorCode: null },
    });
    body.send('turn-failed', {
      campaignId,
      threadId,
      turnId: failed.id,
      errorCode: 'ai_provider_unavailable',
    });
    body.close();
    await new Promise((resolve) => setTimeout(resolve));

    first.flush(thread([]));
    (await expectThread()).flush(thread([failed]));
    await settle();

    expect(text()).toContain('El servicio de IA no está disponible ahora mismo.');
    expect(element('article button').textContent).toContain('Reintentar');
  });

  it('keeps text written while the question was on its way', async () => {
    (await expectThread()).flush(thread([]));
    await settle();
    type('¿Está vivo Tomás?');
    send();
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    type('¿Y su hermano?');

    const body = fake.last().stream;
    body.send('turn-started', {
      campaignId,
      threadId,
      turn: turn({ state: 'streaming', answer: null }),
    });
    await settle();

    expect(question().value).toBe('¿Y su hermano?');
    body.close();
    (await expectThread()).flush(thread([turn({})]));
  });

  it('does not report a lost connection as a refused question once the turn has started', async () => {
    (await expectThread()).flush(thread([]));
    await settle();
    type('¿Está vivo Tomás?');
    send();
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    const streaming = turn({ state: 'streaming', answer: null, grounding: null });
    fake.last().stream.send('turn-started', { campaignId, threadId, turn: streaming });
    await settle();

    fake.last().stream.fail();
    (await expectThread()).flush(thread([streaming]));
    await settle();

    expect(root().querySelector('#chat-question-error')).toBeNull();
    expect(text()).toContain('Respondiendo…');
    await vi.waitFor(() => http.expectOne(threadUrl).flush(thread([turn({})])), { timeout: 4000 });
    await settle();
    expect(status()).toBe('Respuesta lista.');
  });

  it('asks the question handed over by a new conversation as soon as it opens', async () => {
    TestBed.inject(ChatDrafts).handOver(campaignId, threadId, '¿Está vivo Tomás?');

    (await expectThread()).flush(thread([]));
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));

    expect(fake.last().init.body).toBe('{"question":"¿Está vivo Tomás?"}');
    fake.last().stream.close();
    (await expectThread()).flush(thread([]));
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

  function question(): HTMLTextAreaElement {
    return element<HTMLTextAreaElement>('#chat-question');
  }

  function type(value: string): void {
    question().value = value;
    question().dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function sendButton(): HTMLButtonElement {
    return element<HTMLButtonElement>('app-chat-composer button[type="submit"]');
  }

  function send(): void {
    sendButton().click();
    fixture.detectChanges();
  }

  function status(): string {
    return element('#chat-announcement').textContent?.trim() ?? '';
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
    contradiction: [],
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
    fact: null,
    ...overrides,
  };
}

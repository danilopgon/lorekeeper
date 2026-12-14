import { TestBed } from '@angular/core/testing';
import {
  CHAT_FETCH,
  ChatTurnEvent,
  ChatTurnStream,
  ServerSentEventParser,
} from './chat-turn-stream';
import { FakeChatFetch } from './fake-chat-fetch';

const campaignId = '00000000-0000-4000-8000-0000000000aa';
const threadId = '00000000-0000-4000-8000-0000000000bb';
const turnId = '00000000-0000-4000-8000-0000000000cc';
const scope = { campaignId, threadId };

describe('ServerSentEventParser', () => {
  it('dispatches events whatever the chunk boundaries and line endings', () => {
    const parser = new ServerSentEventParser();

    expect(parser.push('event: answer-delta\r\nda')).toEqual([]);
    expect(parser.push('ta: {"a":1}\r\n\r')).toEqual([]);
    expect(parser.push('\nevent: x\rdata: 2\r\r\n')).toEqual([
      { event: 'answer-delta', data: '{"a":1}' },
      { event: 'x', data: '2' },
    ]);
  });

  it('dispatches an event whose last line ends the body with a carriage return', () => {
    const parser = new ServerSentEventParser();

    expect(parser.push('event: e\rdata: 1\r\r')).toEqual([]);
    expect(parser.end()).toEqual([{ event: 'e', data: '1' }]);
  });

  it('skips comments and joins several data lines', () => {
    const parser = new ServerSentEventParser();

    expect(parser.push(': ping\n\nevent: e\ndata: one\ndata: two\n\n')).toEqual([
      { event: 'e', data: 'one\ntwo' },
    ]);
  });
});

describe('ChatTurnStream', () => {
  let fake: FakeChatFetch;
  let stream: ChatTurnStream;

  beforeEach(() => {
    fake = new FakeChatFetch();
    TestBed.configureTestingModule({ providers: [{ provide: CHAT_FETCH, useValue: fake.fetch }] });
    stream = TestBed.inject(ChatTurnStream);
  });

  it('posts the question and reads its events, keeping accents split across chunks', async () => {
    const events: ChatTurnEvent[] = [];
    const done = stream.ask(campaignId, threadId, '¿Quién?', (e) => events.push(e), signal());
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    const { url, init, stream: body } = fake.last();
    expect(url).toBe(`/api/campaigns/${campaignId}/chat/threads/${threadId}/turns`);
    expect(init.method).toBe('POST');
    expect(init.body).toBe('{"question":"¿Quién?"}');

    const frame = new TextEncoder().encode(
      `event: answer-delta\ndata: ${JSON.stringify({ ...scope, turnId, text: 'Murió en Ceniza.' })}\n\n`,
    );
    const split = frame.indexOf(0xc3) + 1;
    body.bytes(frame.slice(0, split));
    body.bytes(frame.slice(split));
    body.send('turn-failed', { ...scope, turnId, errorCode: 'ai_provider_unavailable' });
    body.close();
    await done;

    expect(events).toEqual([
      { kind: 'delta', turnId, text: 'Murió en Ceniza.' },
      { kind: 'failed', turnId, errorCode: 'ai_provider_unavailable' },
    ]);
  });

  it('drops invalid events and events of another thread or campaign', async () => {
    const events: ChatTurnEvent[] = [];
    const done = stream.ask(campaignId, threadId, 'q', (e) => events.push(e), signal());
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    const body = fake.last().stream;

    body.send('answer-delta', { ...scope, threadId: 'other', turnId, text: 'ajeno' });
    body.send('answer-delta', { ...scope, campaignId: 'other', turnId, text: 'ajeno' });
    body.send('answer-delta', { ...scope, turnId });
    body.write('event: answer-delta\ndata: {no json\n\n');
    body.send('unknown', { ...scope });
    body.send('answer-delta', { ...scope, turnId, text: 'propio' });
    body.close();
    await done;

    expect(events).toEqual([{ kind: 'delta', turnId, text: 'propio' }]);
  });

  it('retries a turn at its retry route', async () => {
    const done = stream.retry(campaignId, threadId, turnId, () => undefined, signal());
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));
    expect(fake.last().url).toBe(
      `/api/campaigns/${campaignId}/chat/threads/${threadId}/turns/${turnId}/retry`,
    );
    expect(fake.last().init.body).toBeUndefined();
    fake.last().stream.close();
    await done;
  });

  it('rejects with the Problem Details code when the question is refused', async () => {
    fake.respondWith(
      new Response(JSON.stringify({ status: 400, code: 'chat_question_invalid' }), {
        status: 400,
        headers: { 'Content-Type': 'application/problem+json' },
      }),
    );

    await expect(stream.ask(campaignId, threadId, ' ', () => undefined, signal())).rejects.toEqual({
      kind: 'fieldError',
      code: 'chat_question_invalid',
      field: 'question',
    });
  });

  it('resolves without an error when aborted', async () => {
    const events: ChatTurnEvent[] = [];
    const controller = new AbortController();
    const done = stream.ask(campaignId, threadId, 'q', (e) => events.push(e), controller.signal);
    await vi.waitFor(() => expect(fake.requests).toHaveLength(1));

    controller.abort();
    await done;

    expect(events).toEqual([]);
  });
});

function signal(): AbortSignal {
  return new AbortController().signal;
}

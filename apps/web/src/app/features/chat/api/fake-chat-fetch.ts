/** A `fetch` for specs whose answers are server-sent event streams the spec writes by hand. */
export class FakeChatFetch {
  /** Every request, in order, with the body stream that answers it. */
  readonly requests: { url: string; init: RequestInit; stream: FakeEventStream }[] = [];
  private next: Response[] = [];

  /** Answers the next request with this response instead of an event stream. */
  respondWith(response: Response): void {
    this.next.push(response);
  }

  /** The `fetch` to provide as `CHAT_FETCH`. */
  readonly fetch = (input: RequestInfo | URL, init: RequestInit = {}): Promise<Response> => {
    const stream = new FakeEventStream(init.signal ?? undefined);
    this.requests.push({ url: String(input), init, stream });
    const queued = this.next.shift();
    return Promise.resolve(
      queued ?? new Response(stream.readable, { headers: { 'Content-Type': 'text/event-stream' } }),
    );
  };

  /** The latest request. */
  last(): { url: string; init: RequestInit; stream: FakeEventStream } {
    const request = this.requests.at(-1);
    if (!request) {
      throw new Error('No Chat request was sent.');
    }
    return request;
  }
}

/** One response body; aborting its request errors it, as a browser does. */
export class FakeEventStream {
  /** The body handed to the response. */
  readonly readable: ReadableStream<Uint8Array>;
  private controller!: ReadableStreamDefaultController<Uint8Array>;
  private readonly encoder = new TextEncoder();

  /** Errors the body when its request is aborted. */
  constructor(signal: AbortSignal | undefined) {
    this.readable = new ReadableStream({ start: (controller) => (this.controller = controller) });
    signal?.addEventListener('abort', () =>
      this.controller.error(new DOMException('The request was aborted.', 'AbortError')),
    );
  }

  /** Writes one event with its data as JSON. */
  send(event: string, data: unknown): void {
    this.write(`event: ${event}\ndata: ${JSON.stringify(data)}\n\n`);
  }

  /** Writes raw text, which may end anywhere. */
  write(text: string): void {
    this.bytes(this.encoder.encode(text));
  }

  /** Writes raw bytes, which may end inside a character. */
  bytes(bytes: Uint8Array): void {
    this.controller.enqueue(bytes);
  }

  /** Breaks the body, as a dropped connection does. */
  fail(): void {
    this.controller.error(new TypeError('The connection was lost.'));
  }

  /** Ends the body, as the server does after the last event. */
  close(): void {
    this.controller.close();
  }
}

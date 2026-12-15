/** Minimal EventSource surface, so tests can supply a fake stream. */
export interface EventSourceLike {
  readonly readyState: number;
  onopen: ((event: Event) => void) | null;
  onerror: ((event: Event) => void) | null;
  addEventListener(type: string, listener: (event: MessageEvent<string>) => void): void;
  close(): void;
}

/** What a stream's owner does when it opens, drops or delivers the data of a named event. */
export interface EventStreamHandlers {
  opened: () => void;
  disconnected: () => void;
  events: Readonly<Record<string, (data: unknown) => void>>;
}

const closedState = 2;
const firstReopenDelayMs = 5_000;
const maxReopenDelayMs = 60_000;

/**
 * Opens a server-sent event stream. The browser reconnects a dropped stream by itself; one the
 * server refused is opened again after a pause that doubles up to a minute. Events whose data is
 * not JSON are ignored. Returns a function that closes the connection.
 */
export function openEventStream(
  factory: (url: string) => EventSourceLike,
  url: string,
  handlers: EventStreamHandlers,
): () => void {
  let stream: EventSourceLike | undefined;
  let reopenTimer: ReturnType<typeof setTimeout> | undefined;
  let closed = false;
  let reopenDelay = firstReopenDelayMs;

  const open = (): void => {
    const current = factory(url);
    stream = current;
    current.onopen = () => {
      reopenDelay = firstReopenDelayMs;
      handlers.opened();
    };
    current.onerror = () => {
      handlers.disconnected();
      if (current.readyState === closedState && !closed) {
        reopenTimer = setTimeout(open, reopenDelay);
        reopenDelay = Math.min(reopenDelay * 2, maxReopenDelayMs);
      }
    };
    for (const [type, receive] of Object.entries(handlers.events)) {
      current.addEventListener(type, (event) => {
        const data = parseJson(event.data);
        if (data !== undefined) {
          receive(data);
        }
      });
    }
  };

  open();

  return () => {
    closed = true;
    clearTimeout(reopenTimer);
    stream?.close();
  };
}

function parseJson(data: string): unknown {
  try {
    return JSON.parse(data);
  } catch {
    return undefined;
  }
}

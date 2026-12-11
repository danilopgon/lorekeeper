import { InjectionToken } from '@angular/core';
import { SourceDto } from '../../../shared/api/generated/sources';
import { zSourceDto, zSourceRemovedEventDto } from '../../../shared/api/generated/sources/zod.gen';
import { sourcesUrl } from './source-commands.service';

/** A validated source event, or a (re)opened stream after which the list must be reloaded. */
export type SourceStreamMessage =
  | { kind: 'opened' }
  | { kind: 'changed'; source: SourceDto }
  | { kind: 'removed'; id: string; campaignId: string }
  | { kind: 'disconnected' };

/** Minimal EventSource surface, so tests can supply a fake stream. */
export interface SourceEventSource {
  readonly readyState: number;
  onopen: ((event: Event) => void) | null;
  onerror: ((event: Event) => void) | null;
  addEventListener(type: string, listener: (event: MessageEvent<string>) => void): void;
  close(): void;
}

export const SOURCE_EVENT_SOURCE_FACTORY = new InjectionToken<(url: string) => SourceEventSource>(
  'SourceEventSourceFactory',
  { providedIn: 'root', factory: () => (url: string) => new EventSource(url) },
);

const closedState = 2;
const reopenDelayMs = 5000;

/**
 * Connects to a campaign's source events. The browser reconnects a dropped stream by itself;
 * a stream the server refused is opened again after a pause. Invalid events are ignored.
 * Returns a function that closes the connection.
 */
export function connectSourceEvents(
  factory: (url: string) => SourceEventSource,
  campaignId: string,
  onMessage: (message: SourceStreamMessage) => void,
): () => void {
  let stream: SourceEventSource | undefined;
  let reopenTimer: ReturnType<typeof setTimeout> | undefined;
  let closed = false;

  const open = (): void => {
    const current = factory(`${sourcesUrl(campaignId)}/events`);
    stream = current;
    current.onopen = () => onMessage({ kind: 'opened' });
    current.onerror = () => {
      onMessage({ kind: 'disconnected' });
      if (current.readyState === closedState && !closed) {
        reopenTimer = setTimeout(open, reopenDelayMs);
      }
    };
    current.addEventListener('source-changed', (event) => {
      const source = parse(event.data, zSourceDto.safeParse);
      if (source) {
        onMessage({ kind: 'changed', source });
      }
    });
    current.addEventListener('source-removed', (event) => {
      const removed = parse(event.data, zSourceRemovedEventDto.safeParse);
      if (removed) {
        onMessage({ kind: 'removed', id: removed.id, campaignId: removed.campaignId });
      }
    });
  };

  open();

  return () => {
    closed = true;
    clearTimeout(reopenTimer);
    stream?.close();
  };
}

function parse<T>(data: string, safeParse: (value: unknown) => { data?: T }): T | undefined {
  try {
    return safeParse(JSON.parse(data)).data;
  } catch {
    return undefined;
  }
}

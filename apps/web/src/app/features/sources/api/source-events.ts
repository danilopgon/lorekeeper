import { InjectionToken } from '@angular/core';
import { EventSourceLike, openEventStream } from '../../../shared/api/event-stream';
import { NotionSyncRunDto, SourceDto } from '../../../shared/api/generated/sources';
import {
  zNotionSyncRunDto,
  zSourceDto,
  zSourceRemovedEventDto,
} from '../../../shared/api/generated/sources/zod.gen';
import { sourcesUrl } from './source-commands.service';

/** A validated source event, or a (re)opened stream after which the list must be reloaded. */
export type SourceStreamMessage =
  | { kind: 'opened' }
  | { kind: 'changed'; source: SourceDto }
  | { kind: 'removed'; id: string; campaignId: string }
  | { kind: 'notion'; run: NotionSyncRunDto }
  | { kind: 'disconnected' };

/** The stream of source events; tests supply a fake one. */
export type SourceEventSource = EventSourceLike;

export const SOURCE_EVENT_SOURCE_FACTORY = new InjectionToken<(url: string) => SourceEventSource>(
  'SourceEventSourceFactory',
  { providedIn: 'root', factory: () => (url: string) => new EventSource(url) },
);

/**
 * Connects to a campaign's source events; invalid events are ignored.
 * Returns a function that closes the connection.
 */
export function connectSourceEvents(
  factory: (url: string) => SourceEventSource,
  campaignId: string,
  onMessage: (message: SourceStreamMessage) => void,
): () => void {
  return openEventStream(factory, `${sourcesUrl(campaignId)}/events`, {
    opened: () => onMessage({ kind: 'opened' }),
    disconnected: () => onMessage({ kind: 'disconnected' }),
    events: {
      'source-changed': (data) => {
        const source = zSourceDto.safeParse(data).data;
        if (source) {
          onMessage({ kind: 'changed', source });
        }
      },
      'source-removed': (data) => {
        const removed = zSourceRemovedEventDto.safeParse(data).data;
        if (removed) {
          onMessage({ kind: 'removed', id: removed.id, campaignId: removed.campaignId });
        }
      },
      'notion-sync-changed': (data) => {
        const run = zNotionSyncRunDto.safeParse(data).data;
        if (run) {
          onMessage({ kind: 'notion', run });
        }
      },
    },
  });
}

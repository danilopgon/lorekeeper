import { InjectionToken } from '@angular/core';
import { EventSourceLike, openEventStream } from '../../../shared/api/event-stream';
import { zStateChangedEventDto } from '../../../shared/api/generated/state/zod.gen';
import { stateUrl } from './state-commands.service';

/** What a subscriber reacts to; after `opened` and `changed` it reloads what it shows. */
export type StateStreamMessage = 'opened' | 'changed' | 'disconnected';

export const STATE_EVENT_SOURCE_FACTORY = new InjectionToken<(url: string) => EventSourceLike>(
  'StateEventSourceFactory',
  { providedIn: 'root', factory: () => (url: string) => new EventSource(url) },
);

/**
 * Connects to a campaign's state events; events of another campaign or shape are ignored.
 * Returns a function that closes the connection.
 */
export function connectStateEvents(
  factory: (url: string) => EventSourceLike,
  campaignId: string,
  onMessage: (message: StateStreamMessage) => void,
): () => void {
  return openEventStream(factory, `${stateUrl(campaignId)}/events`, {
    opened: () => onMessage('opened'),
    disconnected: () => onMessage('disconnected'),
    events: {
      'state-changed': (data) => {
        if (zStateChangedEventDto.safeParse(data).data?.campaignId === campaignId) {
          onMessage('changed');
        }
      },
    },
  });
}

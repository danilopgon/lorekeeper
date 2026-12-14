import { inject, Injectable, InjectionToken } from '@angular/core';
import { ChatCitationDto, ChatTurnDto } from '../../../shared/api/generated/chat';
import {
  zChatAnswerDeltaEventDto,
  zChatCitationEventDto,
  zChatTurnCompletedEventDto,
  zChatTurnFailedEventDto,
  zChatTurnStartedEventDto,
} from '../../../shared/api/generated/chat/zod.gen';
import { ChatApiError, problemToChatApiError } from './chat-api-error';
import { threadUrl } from './chat.queries';

/** A validated event of one turn's stream (`06`, Chat). */
export type ChatTurnEvent =
  | { kind: 'started'; turn: ChatTurnDto }
  | { kind: 'delta'; turnId: string; text: string }
  | { kind: 'citation'; turnId: string; citation: ChatCitationDto }
  | { kind: 'completed'; turn: ChatTurnDto }
  | { kind: 'failed'; turnId: string; errorCode: string };

/** The `fetch` the Chat stream uses, so tests can answer with a fake stream. */
export const CHAT_FETCH = new InjectionToken<typeof fetch>('ChatFetch', {
  providedIn: 'root',
  factory: () => (input, init) => fetch(input, init),
});

/**
 * Asks a question or retries a failed turn and reads its answer as it streams. Each call resolves when the stream
 * ends, or as soon as its signal aborts; the turn itself keeps running on the server. A failure before the stream
 * starts rejects with a `ChatApiError`.
 */
@Injectable({ providedIn: 'root' })
export class ChatTurnStream {
  private readonly fetch = inject(CHAT_FETCH);

  /** Asks a question in a thread and reads the new turn's events. */
  ask(
    campaignId: string,
    threadId: string,
    question: string,
    onEvent: (event: ChatTurnEvent) => void,
    signal: AbortSignal,
  ): Promise<void> {
    const url = `${threadUrl(campaignId, threadId)}/turns`;
    return this.read(url, { question }, { campaignId, threadId }, onEvent, signal);
  }

  /** Asks a failed last turn again and reads its events. */
  retry(
    campaignId: string,
    threadId: string,
    turnId: string,
    onEvent: (event: ChatTurnEvent) => void,
    signal: AbortSignal,
  ): Promise<void> {
    const url = `${threadUrl(campaignId, threadId)}/turns/${encodeURIComponent(turnId)}/retry`;
    return this.read(url, undefined, { campaignId, threadId }, onEvent, signal);
  }

  private async read(
    url: string,
    body: unknown,
    scope: { campaignId: string; threadId: string },
    onEvent: (event: ChatTurnEvent) => void,
    signal: AbortSignal,
  ): Promise<void> {
    let response: Response;
    try {
      response = await this.fetch(url, {
        method: 'POST',
        headers: { Accept: 'text/event-stream', 'Content-Type': 'application/json' },
        body: body === undefined ? undefined : JSON.stringify(body),
        signal,
      });
    } catch {
      if (signal.aborted) {
        return;
      }
      throw networkError();
    }

    if (!response.ok || !response.headers.get('Content-Type')?.startsWith('text/event-stream')) {
      throw problemToChatApiError(response.status, await readJson(response));
    }
    if (!response.body) {
      return;
    }

    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    const parser = new ServerSentEventParser();
    try {
      while (!signal.aborted) {
        const { done, value } = await reader.read();
        for (const message of done ? parser.end() : parser.push(value)) {
          if (signal.aborted) {
            return;
          }
          const event = toTurnEvent(message, scope);
          if (event) {
            onEvent(event);
          }
        }
        if (done) {
          return;
        }
      }
    } catch {
      if (!signal.aborted) {
        throw networkError();
      }
    } finally {
      await reader.cancel().catch(() => undefined);
    }
  }
}

/** One dispatched server-sent event. */
export interface ServerSentEvent {
  event: string;
  data: string;
}

/**
 * Splits decoded text into server-sent events, whatever the chunk boundaries: lines end in CRLF, LF or CR, comment
 * lines are skipped and several `data` lines join with a line feed.
 */
export class ServerSentEventParser {
  private buffer = '';
  private event = '';
  private data: string[] = [];

  /** Adds decoded text and returns the events it completes. */
  push(text: string): ServerSentEvent[] {
    this.buffer += text;
    const events: ServerSentEvent[] = [];
    let match: RegExpExecArray | null;
    const lineEnd = /\r\n|\n|\r(?!$)/g;
    let start = 0;
    while ((match = lineEnd.exec(this.buffer)) !== null) {
      const line = this.buffer.slice(start, match.index);
      start = match.index + match[0].length;
      const dispatched = this.line(line);
      if (dispatched) {
        events.push(dispatched);
      }
    }
    this.buffer = this.buffer.slice(start);
    return events;
  }

  /** Dispatches what a final carriage return completes once the body has ended. */
  end(): ServerSentEvent[] {
    return this.buffer.endsWith('\r') ? this.push('\n') : [];
  }

  private line(line: string): ServerSentEvent | undefined {
    if (line === '') {
      const dispatched =
        this.data.length > 0
          ? { event: this.event || 'message', data: this.data.join('\n') }
          : undefined;
      this.event = '';
      this.data = [];
      return dispatched;
    }
    if (line.startsWith(':')) {
      return undefined;
    }
    const colon = line.indexOf(':');
    const field = colon === -1 ? line : line.slice(0, colon);
    const value = colon === -1 ? '' : line.slice(colon + 1).replace(/^ /, '');
    if (field === 'event') {
      this.event = value;
    } else if (field === 'data') {
      this.data.push(value);
    }
    return undefined;
  }
}

/** Validates an event and keeps it only when it belongs to the campaign and thread on screen. */
function toTurnEvent(
  message: ServerSentEvent,
  scope: { campaignId: string; threadId: string },
): ChatTurnEvent | undefined {
  let json: unknown;
  try {
    json = JSON.parse(message.data);
  } catch {
    return undefined;
  }
  const event = parseEvent(message.event, json);
  return event && event.campaignId === scope.campaignId && event.threadId === scope.threadId
    ? event.value
    : undefined;
}

function parseEvent(
  name: string,
  json: unknown,
): { campaignId: string; threadId: string; value: ChatTurnEvent } | undefined {
  switch (name) {
    case 'turn-started': {
      const data = zChatTurnStartedEventDto.safeParse(json).data;
      return data && { ...data, value: { kind: 'started', turn: data.turn } };
    }
    case 'answer-delta': {
      const data = zChatAnswerDeltaEventDto.safeParse(json).data;
      return data && { ...data, value: { kind: 'delta', turnId: data.turnId, text: data.text } };
    }
    case 'citation': {
      const data = zChatCitationEventDto.safeParse(json).data;
      return (
        data && {
          ...data,
          value: { kind: 'citation', turnId: data.turnId, citation: data.citation },
        }
      );
    }
    case 'turn-completed': {
      const data = zChatTurnCompletedEventDto.safeParse(json).data;
      return data && { ...data, value: { kind: 'completed', turn: data.turn } };
    }
    case 'turn-failed': {
      const data = zChatTurnFailedEventDto.safeParse(json).data;
      return (
        data && {
          ...data,
          value: { kind: 'failed', turnId: data.turnId, errorCode: data.errorCode },
        }
      );
    }
    default:
      return undefined;
  }
}

async function readJson(response: Response): Promise<unknown> {
  try {
    return await response.json();
  } catch {
    return undefined;
  }
}

function networkError(): ChatApiError {
  return { kind: 'recoverableError', code: 'network_error' };
}

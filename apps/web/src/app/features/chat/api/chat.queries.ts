import { httpResource, HttpResourceRef } from '@angular/common/http';
import { Signal } from '@angular/core';
import { environment } from '../../../../environments/environment';
import {
  ChatCitationViewDto,
  ChatThreadDto,
  ChatThreadListDto,
} from '../../../shared/api/generated/chat';
import {
  zGetChatCitationResponse,
  zGetChatThreadResponse,
  zListChatThreadsResponse,
} from '../../../shared/api/generated/chat/zod.gen';

/** Reads a campaign's threads, newest activity first; no request while the id is undefined. */
export function injectChatThreadListQuery(
  campaignId: Signal<string | undefined>,
): HttpResourceRef<ChatThreadListDto | undefined> {
  return httpResource(
    () => {
      const id = campaignId();
      return id === undefined ? undefined : threadsUrl(id);
    },
    { parse: zListChatThreadsResponse.parse },
  );
}

/** Reads one thread with its turns; no request while either id is undefined. */
export function injectChatThreadQuery(
  campaignId: Signal<string | undefined>,
  threadId: Signal<string | undefined>,
): HttpResourceRef<ChatThreadDto | undefined> {
  return httpResource(
    () => {
      const campaign = campaignId();
      const thread = threadId();
      return campaign === undefined || thread === undefined
        ? undefined
        : threadUrl(campaign, thread);
    },
    { parse: zGetChatThreadResponse.parse },
  );
}

/** Reads a citation with its source's current state; no request while either id is undefined. */
export function injectChatCitationQuery(
  campaignId: Signal<string | undefined>,
  citationId: Signal<string | undefined>,
): HttpResourceRef<ChatCitationViewDto | undefined> {
  return httpResource(
    () => {
      const campaign = campaignId();
      const citation = citationId();
      return campaign === undefined || citation === undefined
        ? undefined
        : `${environment.apiBaseUrl}/api/campaigns/${encodeURIComponent(campaign)}/chat/citations/${encodeURIComponent(citation)}`;
    },
    { parse: zGetChatCitationResponse.parse },
  );
}

/** Collection URL of a campaign's Chat threads. */
export function threadsUrl(campaignId: string): string {
  return `${environment.apiBaseUrl}/api/campaigns/${encodeURIComponent(campaignId)}/chat/threads`;
}

/** URL of one Chat thread. */
export function threadUrl(campaignId: string, threadId: string): string {
  return `${threadsUrl(campaignId)}/${encodeURIComponent(threadId)}`;
}

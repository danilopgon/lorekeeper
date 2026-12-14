import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ChatThreadDto, ChatThreadSummaryDto } from '../../../shared/api/generated/chat';
import {
  zCreateChatThreadResponse,
  zRenameChatThreadResponse,
} from '../../../shared/api/generated/chat/zod.gen';
import { toChatApiError } from './chat-api-error';
import { threadsUrl, threadUrl } from './chat.queries';

/** Chat thread writes for one campaign; failures reject with a `ChatApiError`. */
@Injectable({ providedIn: 'root' })
export class ChatCommands {
  private readonly http = inject(HttpClient);

  /** Creates an empty thread, as the first question of a new conversation needs one. */
  async createThread(campaignId: string): Promise<ChatThreadDto> {
    try {
      return zCreateChatThreadResponse.parse(
        await firstValueFrom(this.http.post<unknown>(threadsUrl(campaignId), null)),
      );
    } catch (error) {
      throw toChatApiError(error);
    }
  }

  /** Gives a thread a new title. */
  async renameThread(
    campaignId: string,
    threadId: string,
    title: string,
  ): Promise<ChatThreadSummaryDto> {
    try {
      return zRenameChatThreadResponse.parse(
        await firstValueFrom(this.http.patch<unknown>(threadUrl(campaignId, threadId), { title })),
      );
    } catch (error) {
      throw toChatApiError(error);
    }
  }

  /** Deletes a thread with its turns and citations. */
  async deleteThread(campaignId: string, threadId: string): Promise<void> {
    try {
      await firstValueFrom(this.http.delete(threadUrl(campaignId, threadId)));
    } catch (error) {
      throw toChatApiError(error);
    }
  }
}

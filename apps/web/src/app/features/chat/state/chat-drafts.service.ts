import { Injectable, signal } from '@angular/core';

/**
 * Unsent questions, kept in memory for this browser tab only, so they survive switching thread, section or campaign
 * and are lost on reload (US-04.10). A new conversation without a thread has one draft per campaign.
 */
@Injectable({ providedIn: 'root' })
export class ChatDrafts {
  private readonly drafts = signal<ReadonlyMap<string, string>>(new Map());
  private pending: { key: string; question: string } | undefined;

  /** The draft of a thread, or of the campaign's new conversation; empty when there is none. */
  read(campaignId: string, threadId: string | undefined): string {
    return this.drafts().get(draftKey(campaignId, threadId)) ?? '';
  }

  /** Keeps the text as that draft; empty text removes it. */
  write(campaignId: string, threadId: string | undefined, text: string): void {
    this.drafts.update((drafts) => {
      const next = new Map(drafts);
      if (text === '') {
        next.delete(draftKey(campaignId, threadId));
      } else {
        next.set(draftKey(campaignId, threadId), text);
      }
      return next;
    });
  }

  /** Removes the draft once its question has been accepted. */
  clear(campaignId: string, threadId: string | undefined): void {
    this.write(campaignId, threadId, '');
  }

  /**
   * Hands a new conversation's question to the thread just created for it: the draft moves to that thread, and the
   * thread view asks it once it opens.
   */
  handOver(campaignId: string, threadId: string, question: string): void {
    const draft = this.read(campaignId, undefined);
    this.clear(campaignId, undefined);
    this.write(campaignId, threadId, draft);
    this.pending = { key: draftKey(campaignId, threadId), question };
  }

  /** The question handed to this thread, once; later calls return nothing. */
  takeHandedOver(campaignId: string, threadId: string): string | undefined {
    if (this.pending?.key !== draftKey(campaignId, threadId)) {
      return undefined;
    }
    const { question } = this.pending;
    this.pending = undefined;
    return question;
  }
}

function draftKey(campaignId: string, threadId: string | undefined): string {
  return `${campaignId}/${threadId ?? 'new'}`;
}

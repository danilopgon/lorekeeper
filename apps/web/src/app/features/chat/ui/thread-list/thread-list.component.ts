import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  input,
  signal,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { formatCampaignDate } from '../../../campaigns/models/campaign-date';
import { injectSourceListQuery } from '../../../sources/api/source.queries';
import { chatErrorMessage, toChatApiError } from '../../api/chat-api-error';
import { ChatCommands } from '../../api/chat-commands.service';
import { injectChatThreadListQuery } from '../../api/chat.queries';
import { evidenceAvailability } from '../../models/evidence-availability';
import { ChatDrafts } from '../../state/chat-drafts.service';
import { ChatComposerComponent } from '../composer/chat-composer.component';

/** Navigation state that asks the list to focus its heading, as after deleting a conversation. */
export const focusListHeading = 'focusChatListHeading';

/**
 * The campaign's conversations, newest activity first, whether there are notes to ask about, and the field that
 * starts a new conversation.
 */
@Component({
  imports: [ChatComposerComponent, RouterLink],
  selector: 'app-chat-thread-list',
  templateUrl: './thread-list.component.html',
})
export class ChatThreadListComponent {
  readonly campaignId = input.required<string>();

  private readonly optionalCampaignId = computed<string | undefined>(() => this.campaignId());
  protected readonly threads = injectChatThreadListQuery(this.optionalCampaignId);
  private readonly sources = injectSourceListQuery(this.optionalCampaignId);

  protected readonly list = computed(() =>
    this.threads.hasValue() ? this.threads.value().threads : undefined,
  );
  protected readonly countFolio = computed(() => {
    const count = this.list()?.length ?? 0;
    if (count === 0) {
      return undefined;
    }
    return count === 1 ? '1 conversación' : `${count} conversaciones`;
  });
  protected readonly availability = computed(() =>
    this.sources.hasValue() ? evidenceAvailability(this.sources.value()) : undefined,
  );
  protected readonly sourcesFailed = computed(() => !!this.sources.error());
  protected readonly formatDate = formatCampaignDate;

  private readonly commands = inject(ChatCommands);
  private readonly drafts = inject(ChatDrafts);
  private readonly router = inject(Router);
  protected readonly starting = signal(false);
  protected readonly startError = signal<string | null>(null);
  private destroyed = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => (this.destroyed = true));
    const host = inject<ElementRef<HTMLElement>>(ElementRef);
    if (
      (globalThis.history?.state as Record<string, unknown> | null)?.[focusListHeading] === true
    ) {
      afterNextRender(() =>
        host.nativeElement.querySelector<HTMLElement>('#workspace-section-heading')?.focus(),
      );
    }
  }

  /**
   * Starts a conversation: an empty thread left by a question that was not accepted is reused unless it keeps a
   * draft of its own, otherwise one is created. The question moves to that thread, which asks it once it opens.
   */
  protected async start(question: string): Promise<void> {
    if (this.starting()) {
      return;
    }
    this.starting.set(true);
    this.startError.set(null);
    const campaignId = this.campaignId();
    try {
      const empty = this.list()?.find(
        (thread) => thread.title === null && this.drafts.read(campaignId, thread.id) === '',
      );
      const threadId = empty?.id ?? (await this.commands.createThread(campaignId)).id;
      if (this.destroyed || this.campaignId() !== campaignId) {
        return;
      }
      this.drafts.handOver(campaignId, threadId, question);
      const opened = await this.router
        .navigate(['/campaigns', campaignId, 'chat', threadId])
        .catch(() => false);
      // A question handed to a thread that never opened must not be asked the next time it does.
      if (!opened) {
        this.drafts.takeHandedOver(campaignId, threadId);
        this.drafts.write(campaignId, undefined, this.drafts.read(campaignId, threadId));
        this.drafts.clear(campaignId, threadId);
      }
    } catch (error) {
      if (!this.destroyed && this.campaignId() === campaignId) {
        this.startError.set(chatErrorMessage(toChatApiError(error).code));
      }
    } finally {
      this.starting.set(false);
    }
  }
}

import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { chatErrorMessage, toChatApiError } from '../../api/chat-api-error';
import { ChatCommands } from '../../api/chat-commands.service';
import { injectChatThreadQuery } from '../../api/chat.queries';
import { ChatTurnComponent } from '../../ui/chat-turn/chat-turn.component';
import { focusListHeading } from '../../ui/thread-list/thread-list.component';

type Panel = 'rename' | 'delete' | null;

/** One conversation: its questions and answers in order, with rename and delete. */
@Component({
  imports: [ChatTurnComponent, FormsModule, RouterLink],
  selector: 'app-chat-thread',
  templateUrl: './chat-thread.component.html',
})
export class ChatThreadComponent {
  readonly campaignId = input.required<string>();
  readonly threadId = input.required<string>();

  private readonly commands = inject(ChatCommands);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  private readonly optionalCampaignId = computed<string | undefined>(() => this.campaignId());
  private readonly optionalThreadId = computed<string | undefined>(() => this.threadId());
  protected readonly thread = injectChatThreadQuery(this.optionalCampaignId, this.optionalThreadId);

  /** The loaded thread, only while it is the one the URL names. */
  protected readonly current = computed(() => {
    if (!this.thread.hasValue()) {
      return undefined;
    }
    const thread = this.thread.value();
    return thread.id === this.threadId() && thread.campaignId === this.campaignId()
      ? thread
      : undefined;
  });
  protected readonly title = computed(() => this.current()?.title ?? 'Nueva conversación');
  protected readonly loadError = computed<'missing' | 'recoverable' | null>(() => {
    const error = this.thread.error();
    if (!error) {
      return null;
    }
    const mapped = toChatApiError(error);
    return mapped.kind === 'notFound' || mapped.code === 'chat_thread_id_invalid'
      ? 'missing'
      : 'recoverable';
  });

  protected readonly panel = signal<Panel>(null);
  protected readonly busy = signal(false);
  protected readonly titleError = signal<string | null>(null);
  protected readonly actionError = signal<string | null>(null);
  protected newTitle = '';

  private readonly loadedId = computed(() => this.current()?.id);
  /** Changes whenever a panel opens or closes, so a late reply never acts on a newer panel. */
  private panelGeneration = 0;
  private destroyed = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => (this.destroyed = true));
    // The same component shows the next thread when the URL changes: nothing of the last one stays open.
    effect(() => {
      this.threadId();
      untracked(() => {
        this.panelGeneration++;
        this.panel.set(null);
        this.newTitle = '';
        this.titleError.set(null);
        this.actionError.set(null);
      });
    });
    // A thread link disappears when it is followed, so focus moves to the heading of what it opened.
    effect(() => {
      if (this.loadedId() !== undefined) {
        untracked(() => this.focusAfterRender('#workspace-section-heading'));
      }
    });
  }

  protected open(panel: Exclude<Panel, null>): void {
    this.newTitle = this.current()?.title ?? '';
    this.titleError.set(null);
    this.actionError.set(null);
    this.panelGeneration++;
    this.panel.set(panel);
    this.focusAfterRender(panel === 'rename' ? '#thread-title' : '#thread-delete-confirm');
  }

  protected close(): void {
    const panel = this.panel();
    this.panelGeneration++;
    this.panel.set(null);
    this.focusAfterRender(panel === 'delete' ? '#thread-delete' : '#thread-rename');
  }

  protected async rename(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.titleError.set(null);
    this.actionError.set(null);
    const generation = this.panelGeneration;
    try {
      await this.commands.renameThread(this.campaignId(), this.threadId(), this.newTitle);
      this.thread.reload();
      if (generation === this.panelGeneration) {
        this.close();
      }
    } catch (error) {
      if (generation !== this.panelGeneration) {
        return;
      }
      const mapped = toChatApiError(error);
      if (mapped.kind === 'fieldError') {
        this.titleError.set(chatErrorMessage(mapped.code));
      } else {
        this.actionError.set(chatErrorMessage(mapped.code));
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.actionError.set(null);
    const threadId = this.threadId();
    try {
      await this.commands.deleteThread(this.campaignId(), threadId);
      await this.leave(threadId);
    } catch (error) {
      const mapped = toChatApiError(error);
      if (mapped.kind === 'notFound') {
        await this.leave(threadId);
        return;
      }
      if (this.destroyed || this.threadId() !== threadId) {
        return;
      }
      this.actionError.set(chatErrorMessage(mapped.code));
    } finally {
      this.busy.set(false);
    }
  }

  /** Goes back to the list, unless the operator has already left this thread. */
  private async leave(threadId: string): Promise<void> {
    if (this.destroyed || this.threadId() !== threadId) {
      return;
    }
    await this.router.navigate(['/campaigns', this.campaignId(), 'chat'], {
      state: { [focusListHeading]: true },
    });
  }

  /** Focuses an element once the panel change has rendered, since it may not exist yet. */
  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}

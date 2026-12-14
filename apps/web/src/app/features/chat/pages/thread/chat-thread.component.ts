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
import { ChatTurnDto } from '../../../../shared/api/generated/chat';
import { Router, RouterLink } from '@angular/router';
import { chatErrorMessage, toChatApiError } from '../../api/chat-api-error';
import { ChatCommands } from '../../api/chat-commands.service';
import { injectChatThreadQuery } from '../../api/chat.queries';
import { ChatTurnEvent, ChatTurnStream } from '../../api/chat-turn-stream';
import { turnErrorMessage } from '../../models/turn-error';
import { ChatDrafts } from '../../state/chat-drafts.service';
import { ChatTurnComponent } from '../../ui/chat-turn/chat-turn.component';
import { ChatComposerComponent } from '../../ui/composer/chat-composer.component';
import { focusListHeading } from '../../ui/thread-list/thread-list.component';

type Panel = 'rename' | 'delete' | null;

/** How long a turn that streams for another request waits before the thread is loaded again (`06`). */
export const streamingPollMs = 2_000;

/**
 * One conversation: its questions and answers in order, with rename and delete, and the field to ask the next
 * question. An answer streams in as it is written; leaving the thread stops showing it, not producing it.
 */
@Component({
  imports: [ChatComposerComponent, ChatTurnComponent, FormsModule, RouterLink],
  selector: 'app-chat-thread',
  templateUrl: './chat-thread.component.html',
})
export class ChatThreadComponent {
  readonly campaignId = input.required<string>();
  readonly threadId = input.required<string>();

  private readonly commands = inject(ChatCommands);
  private readonly stream = inject(ChatTurnStream);
  private readonly drafts = inject(ChatDrafts);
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

  /** The turn streaming for this view's own request; it wins over the stored one until the thread loads again. */
  private readonly live = signal<ChatTurnDto | null>(null);
  protected readonly answering = signal(false);
  /** Why the last question was not accepted, and whether the question itself was at fault. */
  protected readonly askError = signal<{ message: string; field: boolean } | null>(null);
  protected readonly announcement = signal('');
  private controller: AbortController | undefined;
  /** The stream has ended and the thread has to be loaded again once no load is in flight. */
  private readonly reloadPending = signal(false);

  protected readonly turns = computed(() => {
    const stored = this.current()?.turns ?? [];
    const live = this.live();
    if (!live) {
      return stored;
    }
    return stored.some((turn) => turn.id === live.id)
      ? stored.map((turn) => (turn.id === live.id ? live : turn))
      : [...stored, live];
  });
  /** A turn is still answering, here or for another request: the next question has to wait. */
  protected readonly busyAnswering = computed(
    () => this.answering() || this.turns().some((turn) => turn.state === 'streaming'),
  );
  protected readonly retryableId = computed(() => {
    const last = this.turns().at(-1);
    return last?.state === 'failed' && !this.busyAnswering() ? last.id : undefined;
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
    inject(DestroyRef).onDestroy(() => {
      this.destroyed = true;
      this.stopShowing();
    });
    // The same component shows the next thread when the URL changes: nothing of the last one stays open, and its
    // answer stops streaming here while it finishes on the server.
    effect(() => {
      const campaignId = this.campaignId();
      const threadId = this.threadId();
      untracked(() => {
        this.panelGeneration++;
        this.panel.set(null);
        this.newTitle = '';
        this.titleError.set(null);
        this.actionError.set(null);
        this.stopShowing();
        const handedOver = this.drafts.takeHandedOver(campaignId, threadId);
        if (handedOver !== undefined) {
          void this.ask(handedOver);
        }
      });
    });
    // After its own stream ends the thread is loaded again (`06`). A load already in flight may predate the turn,
    // and reloading is ignored while one runs, so the reload waits for it to finish.
    effect(() => {
      const status = this.thread.status();
      if (this.reloadPending() && status !== 'loading' && status !== 'reloading') {
        untracked(() => {
          this.reloadPending.set(false);
          this.thread.reload();
        });
      }
    });
    // Once that load has resolved, the stored turn is the one to show.
    effect(() => {
      if (!this.answering() && !this.reloadPending() && this.thread.status() === 'resolved') {
        untracked(() => this.live.set(null));
      }
    });
    // A turn announced as answering whose end arrived by loading the thread, not by its stream, is announced too.
    effect(() => {
      if (this.answering() || this.announcement() !== 'Respondiendo…') {
        return;
      }
      const last = this.turns().at(-1);
      if (last && last.state !== 'streaming') {
        untracked(() =>
          this.announcement.set(
            last.state === 'failed' ? turnErrorMessage(last.errorCode) : 'Respuesta lista.',
          ),
        );
      }
    });
    // A turn streaming for another request (an earlier visit, another tab) is followed by loading the thread again.
    effect((onCleanup) => {
      const waiting =
        !this.answering() && this.current()?.turns.some((turn) => turn.state === 'streaming');
      if (waiting) {
        const timer = setTimeout(() => this.thread.reload(), streamingPollMs);
        onCleanup(() => clearTimeout(timer));
      }
    });
    // A thread link disappears when it is followed, so focus moves to the heading of what it opened.
    effect(() => {
      if (this.loadedId() !== undefined) {
        untracked(() => this.focusAfterRender('#workspace-section-heading'));
      }
    });
  }

  protected ask(question: string): Promise<void> {
    const campaignId = this.campaignId();
    const threadId = this.threadId();
    return this.run(
      (onEvent, signal) => this.stream.ask(campaignId, threadId, question, onEvent, signal),
      (code) =>
        this.askError.set({
          message: chatErrorMessage(code),
          field: code === 'chat_question_invalid',
        }),
      question,
    );
  }

  protected retry(turnId: string): Promise<void> {
    const campaignId = this.campaignId();
    const threadId = this.threadId();
    // The pressed Reintentar disappears while the turn answers, so focus stays with the turn's question.
    this.focusAfterRender(`#question-${turnId}`);
    return this.run(
      (onEvent, signal) => this.stream.retry(campaignId, threadId, turnId, onEvent, signal),
      (code) => this.actionError.set(chatErrorMessage(code)),
      undefined,
    );
  }

  /**
   * Reads one turn's stream for this thread; a stream of a thread no longer shown is aborted, never applied. Only a
   * failure before the turn starts is reported: after that, loading the thread again shows how it stands.
   */
  private async run(
    start: (onEvent: (event: ChatTurnEvent) => void, signal: AbortSignal) => Promise<void>,
    showError: (code: string) => void,
    question: string | undefined,
  ): Promise<void> {
    if (this.answering()) {
      return;
    }
    const campaignId = this.campaignId();
    const threadId = this.threadId();
    const controller = new AbortController();
    this.controller = controller;
    this.answering.set(true);
    this.askError.set(null);
    this.actionError.set(null);
    let started = false;
    try {
      await start((event) => {
        if (!controller.signal.aborted) {
          started ||= event.kind === 'started';
          this.apply(event, campaignId, threadId, question);
        }
      }, controller.signal);
    } catch (error) {
      if (!controller.signal.aborted && !started) {
        showError(toChatApiError(error).code);
      }
    } finally {
      if (this.controller === controller) {
        this.controller = undefined;
        this.reloadPending.set(true);
        this.answering.set(false);
      }
    }
  }

  private apply(
    event: ChatTurnEvent,
    campaignId: string,
    threadId: string,
    question: string | undefined,
  ): void {
    switch (event.kind) {
      case 'started':
        // Text written while the question was on its way is a new draft, not the question that was accepted.
        if (question !== undefined && this.drafts.read(campaignId, threadId) === question) {
          this.drafts.clear(campaignId, threadId);
        }
        this.live.set(event.turn);
        this.announcement.set('Respondiendo…');
        break;
      case 'delta':
        this.live.update((turn) =>
          turn?.id === event.turnId ? { ...turn, answer: (turn.answer ?? '') + event.text } : turn,
        );
        break;
      case 'citation':
        this.live.update((turn) =>
          turn?.id === event.turnId &&
          !turn.citations.some((citation) => citation.id === event.citation.id)
            ? { ...turn, citations: [...turn.citations, event.citation] }
            : turn,
        );
        break;
      case 'completed':
        this.live.set(event.turn);
        this.announcement.set('Respuesta lista.');
        break;
      case 'failed':
        this.live.update((turn) =>
          turn?.id === event.turnId
            ? { ...turn, state: 'failed', answer: null, errorCode: event.errorCode }
            : turn,
        );
        this.announcement.set(turnErrorMessage(event.errorCode));
        break;
    }
  }

  /** Stops showing this view's stream; the turn goes on on the server. */
  private stopShowing(): void {
    this.controller?.abort();
    this.controller = undefined;
    this.answering.set(false);
    this.reloadPending.set(false);
    this.live.set(null);
    this.askError.set(null);
    this.announcement.set('');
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

import {
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { ChatDrafts } from '../../state/chat-drafts.service';

/**
 * The question field of a conversation, or of a new one when there is no thread yet. Its text is the draft of that
 * campaign and thread. Enter sends; Shift+Enter starts a new line.
 */
@Component({
  selector: 'app-chat-composer',
  templateUrl: './chat-composer.component.html',
})
export class ChatComposerComponent {
  readonly campaignId = input.required<string>();
  readonly threadId = input<string>();
  readonly label = input('Pregunta');
  /** A turn of this thread is still answering: the draft can be written but not sent. */
  readonly busy = input(false);
  /** Why the last question was not accepted. */
  readonly error = input<string | null>(null);
  /** The question itself was refused, not the request: the field is marked invalid. */
  readonly invalid = input(false);
  readonly asked = output<string>();

  private readonly drafts = inject(ChatDrafts);
  protected readonly text = computed(() => this.drafts.read(this.campaignId(), this.threadId()));
  protected readonly blank = signal(false);
  protected readonly fieldInvalid = computed(
    () => this.blank() || (!!this.error() && this.invalid()),
  );
  protected readonly message = computed(() =>
    this.blank() ? 'Escribe una pregunta.' : this.error(),
  );

  constructor() {
    // The same field serves the next thread when the URL changes: the last thread's warning does not follow it.
    effect(() => {
      this.campaignId();
      this.threadId();
      untracked(() => this.blank.set(false));
    });
  }

  protected edit(text: string): void {
    this.blank.set(false);
    this.drafts.write(this.campaignId(), this.threadId(), text);
  }

  protected send(): void {
    if (this.busy()) {
      return;
    }
    const question = this.text();
    if (question.trim() === '') {
      this.blank.set(true);
      return;
    }
    this.blank.set(false);
    this.asked.emit(question);
  }

  protected keydown(event: KeyboardEvent): void {
    if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
      event.preventDefault();
      this.send();
    }
  }
}

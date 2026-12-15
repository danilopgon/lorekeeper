import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  output,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ChatCitationDto, ChatTurnDto } from '../../../../shared/api/generated/chat';
import { SourceDto } from '../../../../shared/api/generated/sources';
import {
  SourceField,
  sourceErrorMessage,
  toSourceApiError,
} from '../../../sources/api/source-api-error';
import { SourceCommands } from '../../../sources/api/source-commands.service';
import { sessionLabel } from '../../../sources/models/source-status';
import { maxSourceTitleLength, resolutionTitle } from '../../models/resolution-title';

interface FieldErrors {
  title?: string;
  text?: string;
}

/**
 * Resolver (US-05.1, `12`): on an answer that marks a contradiction, the GM writes the canonical version and saves it
 * as a pasted source with knowledge status canon. The answer already given does not change; Resolver stays offered.
 */
@Component({
  imports: [FormsModule, RouterLink],
  selector: 'app-resolver',
  templateUrl: './resolver.component.html',
})
export class ResolverComponent {
  readonly campaignId = input.required<string>();
  readonly turn = input.required<ChatTurnDto>();
  /** Asks the turn to show a cited fragment, where it can be opened in its source. */
  readonly citationRequested = output<number>();

  private readonly commands = inject(SourceCommands);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly open = signal(false);
  protected readonly saving = signal(false);
  protected readonly fieldErrors = signal<FieldErrors>({});
  protected readonly error = signal<string | null>(null);
  protected readonly saved = signal<SourceDto | null>(null);
  protected title = '';
  protected text = '';

  protected readonly maxTitleLength = maxSourceTitleLength;
  protected readonly formId = computed(() => `resolver-${this.turn().id}`);
  protected readonly conflicts = computed(() => {
    const numbers = this.turn().contradiction.map(Number);
    return this.turn()
      .citations.filter(
        (citation) => citation.role === 'cited' && numbers.includes(Number(citation.number)),
      )
      .sort((a, b) => numbers.indexOf(Number(a.number)) - numbers.indexOf(Number(b.number)));
  });
  protected readonly savedMessage = computed(() => {
    const source = this.saved();
    if (!source) {
      return '';
    }
    const session = sessionLabel(source.sessionNumber);
    const named = `Resolución guardada como fuente canon «${source.title}»${session ? `, ${session}` : ''}.`;
    return `${named} Las nuevas respuestas la seguirán cuando termine de procesarse.`;
  });

  /** A fact is named by what it says: the note it was accepted from may say otherwise. */
  protected citationName({ fact, sourceTitle }: ChatCitationDto): string {
    return fact
      ? `${fact.entity} · ${fact.key}: ${fact.value}${fact.edited ? ' · editado' : ''}`
      : sourceTitle;
  }

  protected toggle(): void {
    if (this.open()) {
      this.cancel();
    } else {
      this.start();
    }
  }

  private start(): void {
    this.title = resolutionTitle(this.turn().question);
    this.text = '';
    this.fieldErrors.set({});
    this.error.set(null);
    this.saved.set(null);
    this.open.set(true);
    this.focusAfterRender(`#${this.formId()}-text`);
  }

  protected cancel(): void {
    if (this.saving()) {
      return;
    }
    this.open.set(false);
    this.focusAfterRender('[data-action="resolve"]');
  }

  protected async save(): Promise<void> {
    if (this.saving()) {
      return;
    }
    const errors: FieldErrors = {};
    if (this.title.trim() === '') {
      errors.title = 'Escribe un título.';
    }
    if (this.text.trim() === '') {
      errors.text = 'Escribe la versión canónica.';
    }
    this.fieldErrors.set(errors);
    this.error.set(null);
    if (errors.title || errors.text) {
      this.focusAfterRender(`#${this.formId()}-${errors.title ? 'title' : 'text'}`);
      return;
    }

    this.saving.set(true);
    try {
      const source = await this.commands.paste(this.campaignId(), {
        title: this.title,
        text: this.text,
        category: null,
        knowledgeStatus: 'canon',
      });
      this.saved.set(source);
      this.open.set(false);
      this.focusAfterRender(`#${this.formId()}-saved`);
    } catch (error) {
      const apiError = toSourceApiError(error);
      const field = apiError.kind === 'fieldError' ? resolverField(apiError.field) : null;
      if (apiError.kind === 'fieldError' && field) {
        this.fieldErrors.set({ [field]: sourceErrorMessage(apiError.code) });
        this.focusAfterRender(`#${this.formId()}-${field}`);
      } else {
        this.error.set(sourceErrorMessage(apiError.code));
      }
    } finally {
      this.saving.set(false);
    }
  }

  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}

/** The Resolver field a source error belongs to; other fields are not in the form. */
function resolverField(field: SourceField): keyof FieldErrors | null {
  switch (field) {
    case 'title':
      return 'title';
    case 'text':
    case 'content':
      return 'text';
    default:
      return null;
  }
}

import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, ElementRef, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ChatCitationDto, ChatTurnDto } from '../../../../shared/api/generated/chat';
import { fragmentLocator } from '../../../sources/models/fragment-locator';
import { knowledgeStatusLabel, sessionLabel } from '../../../sources/models/source-status';
import { splitAnswer } from '../../models/answer-text';
import { turnErrorMessage } from '../../models/turn-error';
import { CitationSourceComponent } from '../citation-source/citation-source.component';
import { ResolverComponent } from '../resolver/resolver.component';

/**
 * One question and its answer. The answer is shown as text only; each marker links to its cited
 * fragment, listed below with its source, knowledge status and session. A cited fact of the state goes
 * before the note it was accepted from.
 */
@Component({
  imports: [CitationSourceComponent, NgTemplateOutlet, ResolverComponent, RouterLink],
  selector: 'app-chat-turn',
  templateUrl: './chat-turn.component.html',
})
export class ChatTurnComponent {
  readonly campaignId = input.required<string>();
  readonly threadId = input.required<string>();
  readonly turn = input.required<ChatTurnDto>();
  /** The turn failed and is the thread's last one, so it can be asked again. */
  readonly retryable = input(false);
  readonly retried = output();

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly cited = computed(() =>
    this.turn().citations.filter((citation) => citation.role === 'cited'),
  );
  protected readonly closest = computed(() =>
    this.turn().citations.filter((citation) => citation.role === 'closest'),
  );
  protected readonly segments = computed(() => {
    const numbers = new Set(this.cited().map((citation) => Number(citation.number)));
    return splitAnswer(this.turn().answer ?? '', numbers);
  });
  protected readonly errorMessage = computed(() => turnErrorMessage(this.turn().errorCode));

  protected anchor(number: number | string | null): string {
    return `citation-${this.turn().id}-${number}`;
  }

  /** Moves focus to a cited fragment, which scrolls it into view. */
  protected focusCitation(number: number): void {
    this.host.nativeElement.querySelector<HTMLElement>(`#${this.anchor(number)}`)?.focus();
  }

  protected locator(citation: ChatCitationDto): string {
    return fragmentLocator(citation.headingPath, citation.startLine, citation.endLine);
  }

  protected evidence(citation: ChatCitationDto): string {
    const session = sessionLabel(citation.sessionNumber);
    const status = knowledgeStatusLabel(citation.knowledgeStatus);
    return session ? `${status}, ${session}` : status;
  }
}

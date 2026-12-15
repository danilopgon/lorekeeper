import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  signal,
  untracked,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { SourceTextDto } from '../../../../shared/api/generated/sources';
import { sourceErrorMessage, toSourceApiError } from '../../api/source-api-error';
import { SourceCommands } from '../../api/source-commands.service';
import { LineRange, parseLineRange, splitLines } from '../../models/line-range';

type InspectState =
  | { kind: 'loading' }
  | { kind: 'ready'; text: SourceTextDto }
  | { kind: 'error'; message: string; retryable: boolean };

/** Published text of one source, numbered by line, with a search result's lines marked and in view. */
@Component({
  imports: [NgTemplateOutlet, RouterLink],
  selector: 'app-source-inspect',
  templateUrl: './source-inspect.component.html',
})
export class SourceInspectComponent {
  readonly campaignId = input.required<string>();
  readonly sourceId = input.required<string>();
  /** `start-end` from the search result, 1-based and inclusive. */
  readonly lines = input<string | null>(null);
  /** The search result's chunk; chunk ids change on every publish, so a stale link marks nothing. */
  readonly chunk = input<string | null>(null);
  /** The search that led here, to return to its results. */
  readonly query = input<string | null>(null);
  /** The Chat conversation whose citation led here, to return to it. */
  readonly thread = input<string | null>(null);
  /** A citation of the campaign's state led here, to return to it. */
  readonly fromState = input(false);

  private readonly commands = inject(SourceCommands);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  protected readonly state = signal<InspectState>({ kind: 'loading' });
  protected readonly requested = computed(() => parseLineRange(this.lines()));
  protected readonly textLines = computed(() => {
    const state = this.state();
    return state.kind === 'ready' ? splitLines(state.text.text) : [];
  });
  /**
   * The marked range, only while the linked chunk is still part of the published version: after an
   * update the same line numbers may hold other text, and marking them would cite the wrong lines.
   */
  protected readonly marked = computed<LineRange | undefined>(() => {
    const state = this.state();
    const range = this.requested();
    if (state.kind !== 'ready' || !range) {
      return undefined;
    }
    const chunkId = this.chunk();
    return state.text.chunks.some(
      (chunk) =>
        (chunkId === null || chunk.id === chunkId) &&
        chunk.startLine === range.start &&
        chunk.endLine === range.end,
    )
      ? range
      : undefined;
  });
  /** The text as consecutive runs of lines, the marked range being its own run. */
  protected readonly segments = computed(() => {
    const lines = this.textLines().map((text, index) => ({ number: index + 1, text }));
    const range = this.marked();
    if (!range) {
      return [{ marked: false, lines }];
    }
    return [
      { marked: false, lines: lines.slice(0, range.start - 1) },
      { marked: true, lines: lines.slice(range.start - 1, range.end) },
      { marked: false, lines: lines.slice(range.end) },
    ].filter((segment) => segment.lines.length > 0);
  });
  protected readonly markedLabel = computed(() => {
    const range = this.marked();
    if (!range) {
      return '';
    }
    return range.start === range.end
      ? `Línea ${range.start}`
      : `Líneas ${range.start}–${range.end}`;
  });
  protected readonly moved = computed(
    () => this.state().kind === 'ready' && this.requested() !== undefined && !this.marked(),
  );
  protected readonly backParams = computed(() => {
    const q = this.query()?.trim();
    return q ? { q } : {};
  });
  private loadToken: symbol | undefined;

  constructor() {
    effect(() => {
      const campaignId = this.campaignId();
      const sourceId = this.sourceId();
      untracked(() => void this.load(campaignId, sourceId));
    });
  }

  protected retry(): void {
    void this.load(this.campaignId(), this.sourceId());
  }

  private async load(campaignId: string, sourceId: string): Promise<void> {
    const token = Symbol();
    this.loadToken = token;
    this.state.set({ kind: 'loading' });
    try {
      const text = await this.commands.text(campaignId, sourceId);
      if (this.loadToken !== token) {
        return;
      }
      this.state.set({ kind: 'ready', text });
      afterNextRender(
        () => {
          const target =
            this.host.nativeElement.querySelector<HTMLElement>('#inspect-fragment') ??
            this.host.nativeElement.querySelector<HTMLElement>('#inspect-heading');
          target?.focus();
          target?.scrollIntoView?.({ block: 'center' });
        },
        { injector: this.injector },
      );
    } catch (error) {
      if (this.loadToken !== token) {
        return;
      }
      const apiError = toSourceApiError(error);
      this.state.set({
        kind: 'error',
        message: sourceErrorMessage(apiError.code),
        retryable: apiError.kind === 'recoverableError',
      });
    }
  }
}

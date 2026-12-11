import {
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  input,
  model,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { SourceSearchResultDto } from '../../../../shared/api/generated/sources';
import { sourceErrorMessage, toSourceApiError } from '../../api/source-api-error';
import { SourceCommands } from '../../api/source-commands.service';

/** Delay between the last keystroke and the request, so typing a word sends one search. */
export const searchDebounceMs = 300;
const maxQueryLength = 200;

type SearchState =
  | { kind: 'idle' }
  | { kind: 'searching' }
  | { kind: 'results'; query: string; results: SourceSearchResultDto[] }
  | { kind: 'error'; message: string };

/** Search box of the Sources page; while it has text, its results replace the page below it (US-03). */
@Component({
  imports: [FormsModule, RouterLink],
  selector: 'app-source-search',
  templateUrl: './source-search.component.html',
})
export class SourceSearchComponent {
  readonly campaignId = input.required<string>();
  /** The search text, kept in the page URL so returning from a fragment restores the results. */
  readonly query = model<string>('');

  private readonly commands = inject(SourceCommands);
  protected readonly state = signal<SearchState>({ kind: 'idle' });
  protected readonly maxQueryLength = maxQueryLength;
  protected readonly trimmed = computed(() => this.query().trim());
  protected readonly announcement = computed(() => {
    const state = this.state();
    if (state.kind !== 'results') {
      return '';
    }
    const count = state.results.length;
    return count === 0
      ? 'Ningún fragmento coincide.'
      : count === 1
        ? '1 fragmento encontrado.'
        : `${count} fragmentos encontrados.`;
  });
  private timer: ReturnType<typeof setTimeout> | undefined;
  private inflight: symbol | undefined;

  constructor() {
    effect(() => {
      const campaignId = this.campaignId();
      const query = this.trimmed();
      clearTimeout(this.timer);
      this.inflight = undefined;
      if (query === '') {
        this.state.set({ kind: 'idle' });
        return;
      }
      if (untracked(this.state).kind !== 'searching') {
        this.state.set({ kind: 'searching' });
      }
      this.timer = setTimeout(() => void this.search(campaignId, query), searchDebounceMs);
    });
    inject(DestroyRef).onDestroy(() => clearTimeout(this.timer));
  }

  /** Runs the current search again after a failure. */
  protected retry(): void {
    const query = this.trimmed();
    if (query !== '') {
      this.state.set({ kind: 'searching' });
      void this.search(this.campaignId(), query);
    }
  }

  protected clear(): void {
    this.query.set('');
  }

  protected locator(result: SourceSearchResultDto): string {
    const lines =
      result.startLine === result.endLine
        ? `línea ${result.startLine}`
        : `líneas ${result.startLine}–${result.endLine}`;
    return result.headingPath.length > 0
      ? `${result.headingPath.join(' › ')}, ${lines}`
      : lines.charAt(0).toUpperCase() + lines.slice(1);
  }

  protected inspectParams(result: SourceSearchResultDto): Record<string, string> {
    return {
      lines: `${result.startLine}-${result.endLine}`,
      chunk: result.chunkId,
      q: this.trimmed(),
    };
  }

  private async search(campaignId: string, query: string): Promise<void> {
    if (query.length > maxQueryLength) {
      this.state.set({ kind: 'error', message: sourceErrorMessage('source_search_query_invalid') });
      return;
    }
    const token = Symbol();
    this.inflight = token;
    try {
      const results = await this.commands.search(campaignId, query);
      if (this.inflight === token) {
        this.state.set({ kind: 'results', query, results });
      }
    } catch (error) {
      if (this.inflight === token) {
        const apiError = toSourceApiError(error);
        this.state.set({
          kind: 'error',
          message: sourceErrorMessage(apiError.code),
        });
      }
    }
  }
}

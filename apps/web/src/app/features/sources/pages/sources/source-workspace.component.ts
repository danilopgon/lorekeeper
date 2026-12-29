import {
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { KnowledgeStatusDto, SourceCategoryDto } from '../../../../shared/api/generated/sources';
import { sourceErrorMessage, SourceField, toSourceApiError } from '../../api/source-api-error';
import { SourceCommands } from '../../api/source-commands.service';
import { categoryOptions, knowledgeStatusOptions } from '../../models/source-status';
import { StateSourcesStore } from '../../../state/state/state-sources.store';
import { SourceListStore } from '../../state/source-list.store';
import { FileImportComponent } from '../../ui/file-import/file-import.component';
import { NotionViewComponent } from '../../ui/notion-view/notion-view.component';
import { SourceRowComponent } from '../../ui/source-row/source-row.component';
import { SourceSearchComponent } from '../../ui/source-search/source-search.component';

/** Sources section of one campaign: import files or pasted text and follow every source live. */
@Component({
  imports: [
    FileImportComponent,
    FormsModule,
    NotionViewComponent,
    SourceRowComponent,
    SourceSearchComponent,
  ],
  providers: [SourceListStore, StateSourcesStore],
  selector: 'app-source-workspace',
  templateUrl: './source-workspace.component.html',
})
export class SourceWorkspaceComponent {
  readonly campaignId = input.required<string>();
  readonly campaignName = input.required<string>();

  protected readonly store = inject(SourceListStore);
  protected readonly stateSources = inject(StateSourcesStore);
  private readonly commands = inject(SourceCommands);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  /** Search text, mirrored in the `q` query parameter; while it has text, results replace the page below. */
  protected readonly searchQuery = signal('');
  protected readonly searching = computed(() => this.searchQuery().trim() !== '');

  protected readonly categoryOptions = categoryOptions;
  protected readonly knowledgeStatusOptions = knowledgeStatusOptions;
  protected title = '';
  protected text = '';
  protected category: SourceCategoryDto | '' = '';
  protected knowledgeStatus: KnowledgeStatusDto = 'unknown';
  protected readonly adding = signal(false);
  /** File import starts open for an empty campaign and then stays as the operator leaves it. */
  protected readonly importOpen = signal(false);
  protected readonly pasteOpen = signal(false);
  protected readonly notionOpen = signal(false);
  /** The Notion view loads when first opened and then stays, so a typed link survives closing it. */
  protected readonly notionStarted = signal(false);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly fieldErrors = signal<Partial<Record<SourceField, string>>>({});
  protected readonly addError = signal<string | null>(null);
  protected readonly countFolio = computed(() => {
    const count = this.store.sources().length;
    if (count === 0) {
      return undefined;
    }
    return count === 1 ? '1 fuente' : `${count} fuentes`;
  });

  constructor() {
    effect(() => {
      const campaignId = this.campaignId();
      untracked(() => {
        this.searchQuery.set(this.route.snapshot.queryParamMap.get('q') ?? '');
        this.importOpen.set(false);
        this.pasteOpen.set(false);
        this.notionOpen.set(false);
        this.notionStarted.set(false);
        this.store.start(campaignId);
        this.stateSources.start(campaignId);
      });
    });
    effect(() => {
      // Publishing, editing or removing a source changes what it can propose.
      if (this.store.sources().length > 0) {
        untracked(() => void this.stateSources.reload());
      }
    });
    effect(() => {
      const q = this.searchQuery().trim();
      untracked(() => {
        if ((this.route.snapshot.queryParamMap.get('q') ?? '') !== q) {
          void this.router.navigate([], {
            relativeTo: this.route,
            queryParams: { q: q === '' ? null : q },
            queryParamsHandling: 'merge',
            replaceUrl: true,
          });
        }
      });
    });
    effect(() => {
      if (this.store.loadState() === 'ready' && this.store.sources().length === 0) {
        this.importOpen.set(true);
      }
    });
  }

  /** The button goes away while it loads, so focus moves to the section heading. */
  protected retryStateSources(): void {
    document.getElementById('workspace-section-heading')?.focus();
    this.stateSources.retry();
  }

  protected togglePaste(event: Event): void {
    this.pasteOpen.set((event.target as HTMLDetailsElement).open);
  }

  protected toggleNotion(event: Event): void {
    const open = (event.target as HTMLDetailsElement).open;
    this.notionOpen.set(open);
    if (open) {
      this.notionStarted.set(true);
    }
  }

  protected toggleImport(event: Event): void {
    this.importOpen.set((event.target as HTMLDetailsElement).open);
  }

  /** Adds the pasted text as a new source of this campaign. */
  protected async paste(): Promise<void> {
    if (this.adding()) {
      return;
    }
    const campaignId = this.campaignId();
    this.adding.set(true);
    this.fieldErrors.set({});
    this.addError.set(null);

    const sent = { title: this.title, text: this.text };
    try {
      const source = await this.commands.paste(campaignId, {
        title: sent.title,
        text: sent.text,
        category: this.category === '' ? null : this.category,
        knowledgeStatus: this.knowledgeStatus,
      });
      this.store.upsert(source);
      // Clear only what was sent; anything typed while the request ran is kept.
      if (this.title === sent.title && this.text === sent.text) {
        this.title = '';
        this.text = '';
        this.category = '';
        this.knowledgeStatus = 'unknown';
      }
      this.host.nativeElement.querySelector<HTMLElement>('#paste-title')?.focus();
    } catch (error) {
      const apiError = toSourceApiError(error);
      if (apiError.kind === 'fieldError') {
        const field = apiError.field === 'content' ? 'text' : apiError.field;
        this.fieldErrors.set({ [field]: sourceErrorMessage(apiError.code) });
      } else {
        this.addError.set(sourceErrorMessage(apiError.code));
      }
    } finally {
      this.adding.set(false);
    }
  }
}

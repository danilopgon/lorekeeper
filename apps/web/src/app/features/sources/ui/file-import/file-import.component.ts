import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { KnowledgeStatusDto, SourceCategoryDto } from '../../../../shared/api/generated/sources';
import { sourceErrorMessage, toSourceApiError } from '../../api/source-api-error';
import { SourceCommands } from '../../api/source-commands.service';
import {
  fileProblemMessage,
  isBlankNet,
  trimNet,
  maxBatchFiles,
  maxTitleLength,
  reviewFile,
  ReviewedFile,
} from '../../models/file-review';
import { categoryOptions, knowledgeStatusOptions } from '../../models/source-status';
import { SourceListStore } from '../../state/source-list.store';

/** One selected file in the review, with the metadata the operator confirms. */
interface ImportRow {
  file: File;
  review: ReviewedFile;
  title: string;
  category: SourceCategoryDto | '';
  knowledgeStatus: KnowledgeStatusDto;
  include: boolean;
  /** Titles of this campaign's sources with the same content. */
  duplicateOf: string[];
  titleError: string | null;
  outcome: { accepted: boolean; message: string } | null;
}

type Phase = 'select' | 'reading' | 'review' | 'importing' | 'done';

/** Selects Markdown and text files, reviews them in the browser and imports the chosen ones. */
@Component({
  imports: [FormsModule],
  host: { '(dragover)': '$event.preventDefault()', '(drop)': '$event.preventDefault()' },
  selector: 'app-file-import',
  templateUrl: './file-import.component.html',
})
export class FileImportComponent {
  readonly campaignId = input.required<string>();
  readonly campaignName = input.required<string>();

  private readonly commands = inject(SourceCommands);
  private readonly store = inject(SourceListStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly categoryOptions = categoryOptions;
  protected readonly knowledgeStatusOptions = knowledgeStatusOptions;
  protected readonly problemMessage = fileProblemMessage;
  protected readonly phase = signal<Phase>('select');
  protected readonly rows = signal<ImportRow[]>([]);
  protected readonly selectionError = signal<string | null>(null);
  protected readonly importError = signal<string | null>(null);
  /** The duplicate check failed: every file starts excluded until it succeeds or is ticked. */
  protected readonly matchesFailed = signal(false);
  protected readonly rechecking = signal(false);
  protected readonly dragging = signal(false);
  protected readonly includedCount = signal(0);
  protected readonly summary = computed(() => {
    const rows = this.rows();
    const imported = rows.filter((row) => row.outcome?.accepted).length;
    return `Importadas: ${imported}. Sin importar: ${rows.length - imported}.`;
  });

  protected onSelect(event: Event): void {
    const input = event.target as HTMLInputElement;
    void this.review([...(input.files ?? [])]);
    input.value = '';
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    event.stopPropagation();
    this.dragging.set(false);
    void this.review([...(event.dataTransfer?.files ?? [])]);
  }

  protected onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  protected countIncluded(): void {
    this.includedCount.set(this.rows().filter((row) => row.include).length);
  }

  protected reset(): void {
    if (this.phase() === 'importing') {
      return;
    }
    this.rows.set([]);
    this.selectionError.set(null);
    this.importError.set(null);
    this.matchesFailed.set(false);
    this.phase.set('select');
    this.focusAfterRender('#import-files');
  }

  /** Runs the duplicate check again for the files under review. */
  protected async recheck(): Promise<void> {
    if (this.rechecking() || this.phase() !== 'review') {
      return;
    }
    const rows = this.rows();
    this.rechecking.set(true);
    const duplicates = await this.findDuplicates(
      rows.flatMap((row) => (row.review.valid ? [row.review.hash] : [])),
    );
    this.rechecking.set(false);
    if (!duplicates || this.phase() !== 'review' || this.rows() !== rows) {
      return;
    }
    for (const row of rows) {
      row.duplicateOf = row.review.valid ? (duplicates.get(row.review.hash) ?? []) : [];
      row.include = row.review.valid && row.duplicateOf.length === 0;
    }
    this.rows.set([...rows]);
    this.countIncluded();
  }

  /** Imports the included files into the campaign selected when the review was confirmed. */
  protected async confirm(): Promise<void> {
    const included = this.rows().filter((row) => row.include && row.review.valid);
    if (this.phase() !== 'review' || included.length === 0) {
      return;
    }
    for (const row of this.rows()) {
      row.titleError =
        row.include && (isBlankNet(row.title) || [...trimNet(row.title)].length > maxTitleLength)
          ? `Escribe un título de entre 1 y ${maxTitleLength} caracteres.`
          : null;
    }
    this.rows.set([...this.rows()]);
    const invalid = included.findIndex((row) => row.titleError);
    if (invalid !== -1) {
      this.focusAfterRender(`#import-title-${this.rows().indexOf(included[invalid])}`);
      return;
    }
    const campaignId = this.campaignId();
    this.phase.set('importing');
    this.importError.set(null);

    try {
      const items = await this.commands.importFiles(
        campaignId,
        included.map((row) => ({
          file: row.file,
          title: row.title,
          category: row.category === '' ? null : row.category,
          knowledgeStatus: row.knowledgeStatus,
        })),
      );
      for (const item of items) {
        const row = included[Number(item.index)];
        if (!row) {
          continue;
        }
        row.outcome =
          item.outcome === 'accepted'
            ? { accepted: true, message: 'Importada.' }
            : { accepted: false, message: sourceErrorMessage(item.errorCode) };
        if (item.source) {
          this.store.upsert(item.source);
        }
      }
      this.rows.set([...this.rows()]);
      this.phase.set('done');
      this.focusAfterRender('#import-summary');
    } catch (error) {
      this.importError.set(sourceErrorMessage(toSourceApiError(error).code));
      this.phase.set('review');
    }
  }

  private async review(files: File[]): Promise<void> {
    if (files.length === 0 || this.phase() === 'reading' || this.phase() === 'importing') {
      return;
    }
    this.importError.set(null);
    if (files.length > maxBatchFiles) {
      this.rows.set([]);
      this.phase.set('select');
      this.selectionError.set(
        `Elige como máximo ${maxBatchFiles} archivos a la vez; has elegido ${files.length}.`,
      );
      return;
    }
    this.selectionError.set(null);
    this.phase.set('reading');

    // One file at a time keeps memory bounded with 50 files of 1 MiB.
    const reviews: ReviewedFile[] = [];
    for (const file of files) {
      reviews.push(await reviewFile(file));
    }
    this.matchesFailed.set(false);
    const duplicates =
      (await this.findDuplicates(
        reviews.flatMap((review) => (review.valid ? [review.hash] : [])),
      )) ?? undefined;

    this.rows.set(
      reviews.map((review, index) => {
        const duplicateOf = review.valid ? (duplicates?.get(review.hash) ?? []) : [];
        return {
          file: files[index],
          review,
          title: review.valid ? review.proposedTitle : '',
          category: '',
          knowledgeStatus: 'unknown',
          include: review.valid && duplicates !== undefined && duplicateOf.length === 0,
          duplicateOf,
          titleError: null,
          outcome: null,
        };
      }),
    );
    this.countIncluded();
    this.phase.set('review');
  }

  /** Titles of this campaign's sources by content hash, or `undefined` when the check failed. */
  private async findDuplicates(hashes: string[]): Promise<Map<string, string[]> | undefined> {
    const unique = [...new Set(hashes)];
    if (unique.length === 0) {
      return new Map();
    }
    try {
      const matches = await this.commands.findContentMatches(this.campaignId(), unique);
      this.matchesFailed.set(false);
      return matches.reduce(
        (byHash, match) => byHash.set(match.hash, [...(byHash.get(match.hash) ?? []), match.title]),
        new Map<string, string[]>(),
      );
    } catch {
      this.matchesFailed.set(true);
      return undefined;
    }
  }

  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}

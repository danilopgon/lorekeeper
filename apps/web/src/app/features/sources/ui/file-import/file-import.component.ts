import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { KnowledgeStatusDto, SourceCategoryDto } from '../../../../shared/api/generated/sources';
import { sourceErrorMessage, toSourceApiError } from '../../api/source-api-error';
import { SourceCommands } from '../../api/source-commands.service';
import {
  fileProblemMessage,
  maxBatchFiles,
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
  outcome: { accepted: boolean; message: string } | null;
}

type Phase = 'select' | 'reading' | 'review' | 'importing' | 'done';

/** Selects Markdown and text files, reviews them in the browser and imports the chosen ones. */
@Component({
  imports: [FormsModule],
  selector: 'app-file-import',
  templateUrl: './file-import.component.html',
})
export class FileImportComponent {
  readonly campaignId = input.required<string>();
  readonly campaignName = input.required<string>();

  private readonly commands = inject(SourceCommands);
  private readonly store = inject(SourceListStore);

  protected readonly categoryOptions = categoryOptions;
  protected readonly knowledgeStatusOptions = knowledgeStatusOptions;
  protected readonly problemMessage = fileProblemMessage;
  protected readonly phase = signal<Phase>('select');
  protected readonly rows = signal<ImportRow[]>([]);
  protected readonly selectionError = signal<string | null>(null);
  protected readonly importError = signal<string | null>(null);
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
    this.rows.set([]);
    this.selectionError.set(null);
    this.importError.set(null);
    this.phase.set('select');
  }

  /** Imports the included files into the campaign selected when the review was confirmed. */
  protected async confirm(): Promise<void> {
    const included = this.rows().filter((row) => row.include && row.review.valid);
    if (this.phase() !== 'review' || included.length === 0) {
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

    const campaignId = this.campaignId();
    const reviews = await Promise.all(files.map((file) => reviewFile(file)));
    const hashes = [...new Set(reviews.flatMap((review) => (review.valid ? [review.hash] : [])))];
    let duplicates = new Map<string, string[]>();
    if (hashes.length > 0) {
      try {
        const matches = await this.commands.findContentMatches(campaignId, hashes);
        duplicates = matches.reduce(
          (byHash, match) =>
            byHash.set(match.hash, [...(byHash.get(match.hash) ?? []), match.title]),
          new Map<string, string[]>(),
        );
      } catch {
        this.importError.set(
          'No se pudo comprobar si hay duplicados; revisa la lista antes de importar.',
        );
      }
    }

    this.rows.set(
      reviews.map((review, index) => {
        const duplicateOf = review.valid ? (duplicates.get(review.hash) ?? []) : [];
        return {
          file: files[index],
          review,
          title: review.valid ? review.proposedTitle : '',
          category: '',
          knowledgeStatus: 'unknown',
          include: review.valid && duplicateOf.length === 0,
          duplicateOf,
          outcome: null,
        };
      }),
    );
    this.countIncluded();
    this.phase.set('review');
  }
}

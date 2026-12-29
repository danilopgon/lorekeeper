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
import { formatCampaignDate } from '../../../campaigns/models/campaign-date';
import { SourceProposalsComponent } from '../../../state/ui/source-proposals/source-proposals.component';
import {
  KnowledgeStatusDto,
  SourceCategoryDto,
  SourceDto,
} from '../../../../shared/api/generated/sources';
import { sourceErrorMessage, toSourceApiError } from '../../api/source-api-error';
import { SourceCommands } from '../../api/source-commands.service';
import {
  categoryLabel,
  categoryOptions,
  describeSourceStatus,
  knowledgeStatusLabel,
  knowledgeStatusOptions,
  originLabel,
  sessionLabel,
} from '../../models/source-status';
import { SourceListStore } from '../../state/source-list.store';

type Mode = 'view' | 'edit' | 'update' | 'remove';

/** One source: its state and the actions to retry, edit, update or remove it. */
@Component({
  imports: [FormsModule, SourceProposalsComponent],
  selector: 'app-source-row',
  templateUrl: './source-row.component.html',
})
export class SourceRowComponent {
  readonly source = input.required<SourceDto>();
  readonly campaignId = input.required<string>();

  private readonly commands = inject(SourceCommands);
  private readonly store = inject(SourceListStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly status = computed(() => describeSourceStatus(this.source()));
  protected readonly fromNotion = computed(() => this.source().origin === 'notion');
  protected readonly mode = signal<Mode>('view');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  /** A title error from the edit form, shown next to the title field. */
  protected readonly titleError = signal<string | null>(null);
  /** A session number error from the edit form, shown next to its field. */
  protected readonly sessionError = signal<string | null>(null);
  protected readonly statusTone = computed(() => {
    switch (this.status().label) {
      case 'Disponible':
        return 'text-ink-primary';
      case 'Error':
        return 'text-pimenton-deep';
      default:
        return 'text-ink-secondary';
    }
  });
  protected readonly notice = signal<string | null>(null);
  protected readonly categoryOptions = categoryOptions;
  protected readonly knowledgeStatusOptions = knowledgeStatusOptions;
  protected readonly categoryLabel = categoryLabel;
  protected readonly knowledgeStatusLabel = knowledgeStatusLabel;
  protected readonly originLabel = originLabel;
  protected readonly sessionLabel = sessionLabel;
  protected readonly formatDate = formatCampaignDate;

  protected editTitle = '';
  protected editCategory: SourceCategoryDto | '' = '';
  protected editKnowledgeStatus: KnowledgeStatusDto = 'unknown';
  /** Bound to a number input: a number, or null when the field is empty or not a number. */
  protected editSessionNumber: number | null = null;
  protected replacementText = '';
  protected replacementFile: File | null = null;

  protected open(mode: Exclude<Mode, 'view'>): void {
    const source = this.source();
    this.error.set(null);
    this.titleError.set(null);
    this.sessionError.set(null);
    this.notice.set(null);
    this.editTitle = source.title;
    this.editCategory = source.category ?? '';
    this.editKnowledgeStatus = source.knowledgeStatus;
    this.editSessionNumber = source.sessionNumber === null ? null : Number(source.sessionNumber);
    this.replacementText = '';
    this.replacementFile = null;
    this.mode.set(mode);
    this.focusAfterRender('[data-autofocus]');
  }

  protected close(): void {
    const opened = this.mode();
    this.mode.set('view');
    this.error.set(null);
    this.titleError.set(null);
    this.sessionError.set(null);
    this.focusAfterRender(`[data-action="${opened}"]`);
  }

  protected chooseFile(event: Event): void {
    this.replacementFile = (event.target as HTMLInputElement).files?.item(0) ?? null;
  }

  protected retry(): Promise<void> {
    return this.run(async () => {
      this.store.upsert(await this.commands.retry(this.campaignId(), this.source().id));
      this.focusAfterRender('[data-action="retry"]');
    });
  }

  protected saveMetadata(): Promise<void> {
    const sessionNumber = this.editSessionNumber;
    const sessionField = this.host.nativeElement.querySelector<HTMLInputElement>(
      `#edit-session-${this.source().id}`,
    );
    // Text a number input cannot parse ("1e") reads as empty; it must not silently clear the session.
    if (
      sessionField?.validity.badInput ||
      (sessionNumber !== null && !Number.isInteger(sessionNumber))
    ) {
      this.sessionError.set(sourceErrorMessage('source_session_number_invalid'));
      return Promise.resolve();
    }
    return this.run(async () => {
      const updated = await this.commands.edit(this.campaignId(), this.source().id, {
        title: this.editTitle,
        category: this.editCategory === '' ? null : this.editCategory,
        knowledgeStatus: this.editKnowledgeStatus,
        sessionNumber,
      });
      this.store.upsert(updated);
      this.close();
    });
  }

  protected updateContent(): Promise<void> {
    const content = this.replacementFile
      ? { file: this.replacementFile }
      : { text: this.replacementText };
    if (!this.replacementFile && this.replacementText.trim() === '') {
      this.error.set('Escribe el texto nuevo o elige un archivo.');
      return Promise.resolve();
    }
    return this.run(async () => {
      const result = await this.commands.updateContent(
        this.campaignId(),
        this.source().id,
        content,
      );
      this.store.upsert(result.source);
      this.close();
      if (result.unchanged) {
        this.notice.set('El contenido es igual al publicado; no ha cambiado nada.');
      }
    });
  }

  protected remove(): Promise<void> {
    return this.run(async () => {
      await this.commands.remove(this.campaignId(), this.source().id);
      // The row is about to disappear: move focus to the section heading first.
      document.getElementById('workspace-section-heading')?.focus();
      this.store.delete(this.source().id);
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.titleError.set(null);
    this.sessionError.set(null);
    try {
      await action();
    } catch (error) {
      const apiError = toSourceApiError(error);
      if (apiError.kind === 'notFound' && apiError.code === 'source_not_found') {
        document.getElementById('workspace-section-heading')?.focus();
        this.store.delete(this.source().id);
        return;
      }
      if (apiError.kind === 'fieldError' && apiError.field === 'title') {
        this.titleError.set(sourceErrorMessage(apiError.code));
        return;
      }
      if (apiError.kind === 'fieldError' && apiError.field === 'sessionNumber') {
        this.sessionError.set(sourceErrorMessage(apiError.code));
        return;
      }
      this.error.set(sourceErrorMessage(apiError.code));
    } finally {
      this.busy.set(false);
    }
  }

  /** Focuses the given control, or the row heading when that control is no longer shown. */
  private focusAfterRender(selector: string): void {
    afterNextRender(
      () => {
        const row = this.host.nativeElement;
        (row.querySelector<HTMLElement>(selector) ?? row.querySelector<HTMLElement>('h3'))?.focus();
      },
      { injector: this.injector },
    );
  }
}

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
import { FormsModule } from '@angular/forms';
import { NotionApiError, notionErrorMessage, rootFieldCodes } from '../../api/notion-api-error';
import {
  describeRunProgress,
  describeWarning,
  formatSyncTime,
  isActiveRun,
  summarizeRun,
  toCount,
} from '../../models/notion-run';
import { NotionStore } from '../../state/notion.store';

/** The message the operator can give their own agent to review the campaign (`12`). */
export const notionReviewPrompt =
  'Estoy preparando mi campaña de rol en Notion para importarla en Lorekeeper, una herramienta que responde preguntas citando mis notas. Revisa la estructura de la página raíz de la campaña y sus subpáginas y propón cambios, sin aplicarlos, según estas pautas: una página por sesión, lugar, personaje o tema; títulos de sesión con la forma «Sesión N: …» o una propiedad numérica `Sesión`; una propiedad de selección `Estado` con Preparación u Ocurrido; encabezados para separar escenas y temas dentro de una página; el texto importante escrito como texto y no solo en imágenes, archivos o enlaces incrustados; páginas de menos de 1 MiB de texto; y como mucho 500 páginas bajo la raíz. Dime qué páginas incumplen cada pauta y qué cambiarías primero.';

/** Notion inside Sources: the root page, its sync, warnings, excluded pages and the guide. */
@Component({
  imports: [FormsModule],
  providers: [NotionStore],
  selector: 'app-notion-view',
  templateUrl: './notion-view.component.html',
})
export class NotionViewComponent {
  readonly campaignId = input.required<string>();

  protected readonly store = inject(NotionStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly reviewPrompt = notionReviewPrompt;
  protected rootPage = '';
  /** The root form is open over a configured root. */
  protected readonly changing = signal(false);
  /** Sources that a root change may remove, while the operator is asked to confirm it. */
  protected readonly confirming = signal<number | null>(null);
  protected readonly saving = signal(false);
  protected readonly rootError = signal<{ message: string; field: boolean } | null>(null);
  protected readonly requesting = signal(false);
  protected readonly syncError = signal<string | null>(null);
  protected readonly including = signal<ReadonlySet<string>>(new Set());
  protected readonly includeErrors = signal<Readonly<Record<string, string>>>({});
  protected readonly copyStatus = signal('');

  protected readonly run = computed(() => this.store.notion()?.lastRun ?? null);
  protected readonly active = computed(() => isActiveRun(this.run()));
  protected readonly progress = computed(() => {
    const run = this.run();
    return run && this.active() ? describeRunProgress(run) : '';
  });
  protected readonly summary = computed(() => {
    const run = this.run();
    const counts = run?.state === 'succeeded' ? summarizeRun(run) : [];
    return counts.map((item, index) => ({
      ...item,
      after: index === counts.length - 1 ? '.' : index === counts.length - 2 ? ' y' : ',',
    }));
  });
  protected readonly finishedAt = computed(() => {
    const run = this.run();
    const at = run && !this.active() ? (run.finishedAt ?? run.startedAt) : null;
    return at ? { iso: at, text: formatSyncTime(at) } : null;
  });
  protected readonly warnings = computed(() =>
    (this.run()?.warnings ?? []).map((warning) => ({
      title: warning.title,
      text: describeWarning(warning),
    })),
  );
  protected readonly errorMessage = notionErrorMessage;

  constructor() {
    effect(() => {
      const campaignId = this.campaignId();
      untracked(() => {
        this.resetForm();
        this.store.start(campaignId);
      });
    });
  }

  protected folio(count: number, one: string, many: string): string {
    return `${count} ${count === 1 ? one : many}`;
  }

  protected confirmText(count: number): string {
    if (count === 0) {
      return 'Las fuentes de Notion que no estén bajo la nueva raíz se quitarán al sincronizar.';
    }
    return count === 1
      ? 'Hay 1 fuente de Notion. Si no está bajo la nueva raíz, se quitará al sincronizar.'
      : `Hay ${count} fuentes de Notion. Las que no estén bajo la nueva raíz se quitarán al sincronizar.`;
  }

  protected toggleChange(): void {
    if (this.changing()) {
      this.closeChange();
      return;
    }
    this.changing.set(true);
    this.focusAfterRender('notion-root-page');
  }

  protected closeChange(): void {
    if (this.saving()) {
      return;
    }
    this.resetForm();
    this.focusAfterRender('notion-change-root');
  }

  protected cancelConfirm(): void {
    if (this.saving()) {
      return;
    }
    this.confirming.set(null);
    this.focusAfterRender('notion-root-submit');
  }

  /** Saves the root and starts a sync; another root with Notion sources asks first. */
  protected async saveRoot(confirm = false): Promise<void> {
    if (this.saving()) {
      return;
    }
    this.saving.set(true);
    this.rootError.set(null);
    try {
      await this.store.saveRoot(this.rootPage, confirm);
      this.resetForm();
      this.focusAfterRender('notion-sync-heading');
    } catch (error) {
      const code = (error as NotionApiError).code;
      if (code === 'notion_root_change_unconfirmed') {
        // The count shown may predate the last sync; ask with the current one.
        await this.store.reload();
        this.confirming.set(toCount(this.store.notion()?.sourceCount ?? 0));
        this.focusAfterRender('notion-confirm-change');
      } else {
        this.confirming.set(null);
        this.rootError.set({ message: notionErrorMessage(code), field: rootFieldCodes.has(code) });
        this.focusAfterRender(
          rootFieldCodes.has(code) ? '#notion-root-page' : '#notion-root-submit',
        );
      }
    } finally {
      this.saving.set(false);
    }
  }

  protected async sync(): Promise<void> {
    if (this.requesting() || this.active()) {
      return;
    }
    this.requesting.set(true);
    this.syncError.set(null);
    try {
      await this.store.sync();
    } catch (error) {
      const code = (error as NotionApiError).code;
      this.syncError.set(notionErrorMessage(code));
      if (code === 'notion_sync_in_progress') {
        // Its events may have been missed; show the run that is in progress.
        void this.store.reload();
      }
    } finally {
      this.requesting.set(false);
    }
  }

  /** Includes a page again; focus moves to the next page's action, or to the section heading. */
  protected async include(notionPageId: string): Promise<void> {
    if (this.including().has(notionPageId)) {
      return;
    }
    const excluded = this.store.notion()?.excluded ?? [];
    const index = excluded.findIndex((page) => page.notionPageId === notionPageId);
    const neighbour = excluded[index + 1] ?? excluded[index - 1];
    this.including.update((current) => new Set(current).add(notionPageId));
    this.includeErrors.update((current) => {
      const next = { ...current };
      delete next[notionPageId];
      return next;
    });
    try {
      await this.store.include(notionPageId);
      this.focusAfterRender(
        neighbour ? `notion-include-${neighbour.notionPageId}` : 'notion-sync-heading',
      );
    } catch (error) {
      const message = notionErrorMessage((error as NotionApiError).code);
      this.includeErrors.update((current) => ({ ...current, [notionPageId]: message }));
    } finally {
      this.including.update((current) => {
        const next = new Set(current);
        next.delete(notionPageId);
        return next;
      });
    }
  }

  protected async copyPrompt(): Promise<void> {
    try {
      await navigator.clipboard.writeText(notionReviewPrompt);
      this.copyStatus.set('Mensaje copiado.');
    } catch {
      this.copyStatus.set('No se pudo copiar. Selecciona el texto y cópialo a mano.');
    }
  }

  private resetForm(): void {
    this.rootPage = '';
    this.changing.set(false);
    this.confirming.set(null);
    this.rootError.set(null);
  }

  /** Editing the link after a confirmation request asks again for the new link. */
  protected linkChanged(): void {
    this.confirming.set(null);
  }

  /** Focuses an element by id once the change has rendered, since it may not exist yet. */
  private focusAfterRender(id: string): void {
    afterNextRender(() => this.host.nativeElement.ownerDocument.getElementById(id)?.focus(), {
      injector: this.injector,
    });
  }
}

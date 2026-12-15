import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  input,
  OnInit,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EditStateFactRequest, StateFactDto } from '../../../../shared/api/generated/state';
import { knowledgeStatusLabel } from '../../../sources/models/source-status';
import { StateApiError, stateErrorMessage, toStateApiError } from '../../api/state-api-error';
import { StateCommands } from '../../api/state-commands.service';
import { CampaignStateStore } from '../../state/campaign-state.store';
import { FactDraft } from '../../state/drafts';
import { holdsFocus, moveFocusOut } from '../row-focus';
import { StateCitationComponent } from '../state-citation/state-citation.component';

type Mode = 'view' | 'edit' | 'remove';
type Field = 'key' | 'value';

const formFields: ReadonlySet<string> = new Set<Field>(['key', 'value']);

/** One accepted fact: its value and session, its citation on request, and its review after a change. */
@Component({
  imports: [FormsModule, StateCitationComponent],
  selector: 'app-fact-row',
  templateUrl: './fact-row.component.html',
})
export class FactRowComponent implements OnInit {
  readonly fact = input.required<StateFactDto>();
  readonly campaignId = input.required<string>();
  readonly entityName = input.required<string>();
  /** Whether an earlier value becomes the current one when this fact is deleted. */
  readonly replaces = input(false);

  private readonly commands = inject(StateCommands);
  private readonly store = inject(CampaignStateStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly knowledgeStatusLabel = knowledgeStatusLabel;
  /** The open form, which outlives this row when the list builds it again. */
  protected readonly draft = computed(() => this.store.factDrafts.get(this.fact().id));
  private readonly removing = signal(false);
  protected readonly mode = computed<Mode>(() =>
    this.draft() ? 'edit' : this.removing() ? 'remove' : 'view',
  );
  protected readonly citationOpen = signal(false);
  /** The change being sent; looking for a citation takes a few seconds and says so. */
  protected readonly busy = signal<'change' | 'recite' | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly fieldErrors = signal<Partial<Record<Field, string>>>({});
  protected readonly reviewReason = computed(() => {
    switch (this.fact().review) {
      case 'source_updated':
        return 'Revisar: la fuente se ha actualizado desde que aceptaste este dato.';
      case 'source_removed':
        return 'Revisar: la fuente de este dato se ha quitado.';
      default:
        return null;
    }
  });

  /** A form left open in a value that has since been superseded must not stay folded away. */
  ngOnInit(): void {
    if (this.draft()) {
      afterNextRender(() => this.host.nativeElement.closest('details')?.setAttribute('open', ''), {
        injector: this.injector,
      });
    }
  }

  protected open(mode: Exclude<Mode, 'view'>): void {
    if (this.busy()) {
      return;
    }
    const fact = this.fact();
    this.clearMessages();
    if (mode === 'edit') {
      this.store.factDrafts.open(fact.id, { key: fact.key, value: fact.value, opened: fact });
    } else {
      this.removing.set(true);
    }
    this.focusAfterRender('[data-autofocus]');
  }

  protected close(): void {
    if (this.busy()) {
      return;
    }
    const opened = this.mode();
    this.clearMessages();
    this.removing.set(false);
    this.store.factDrafts.close(this.fact().id);
    this.focusAfterRender(`[data-action="${opened}"]`);
  }

  protected save(draft: FactDraft): Promise<void> {
    const { opened } = draft;
    const request: EditStateFactRequest = {
      ...(draft.key !== opened.key && { key: draft.key }),
      ...(draft.value !== opened.value && { value: draft.value }),
    };
    return this.run('change', async (campaignId, { id }) => {
      const fact = await this.commands.editFact(campaignId, id, request);
      return () => {
        const returnFocus = holdsFocus(this.host.nativeElement);
        this.store.factDrafts.close(id);
        this.store.updateFact(
          fact,
          `Guardado en «${this.entityName()}»: ${fact.key}, ${fact.value}.`,
        );
        if (returnFocus) {
          this.focusAfterRender('[data-action="edit"]');
        }
      };
    });
  }

  protected remove(): Promise<void> {
    return this.run('change', async (campaignId, { id, key }) => {
      await this.commands.deleteFact(campaignId, id);
      return () => this.leave(id, `Borrado de «${this.entityName()}»: ${key}.`);
    });
  }

  protected keep(): Promise<void> {
    return this.run('change', async (campaignId, { id }) => {
      const fact = await this.commands.keepFact(campaignId, id);
      return () => this.reviewed(fact, `Mantenido en «${this.entityName()}»: ${fact.key}.`);
    });
  }

  protected recite(): Promise<void> {
    return this.run('recite', async (campaignId, { id }) => {
      const { fact, found } = await this.commands.reciteFact(campaignId, id);
      return () => {
        if (found) {
          this.citationOpen.set(true);
          this.reviewed(fact, `Cita actualizada en «${this.entityName()}»: ${fact.key}.`);
        } else {
          // It is also not found when the fact or its source changed during the search (`06`).
          this.notice.set(
            fact.review
              ? 'No se ha encontrado este dato en la fuente; sigue marcado para revisar.'
              : 'El dato ha cambiado mientras se buscaba.',
          );
          void this.store.reload();
        }
      };
    });
  }

  /** The review actions go away with the flag, so focus moves to the fact. */
  private reviewed(fact: StateFactDto, announcement: string): void {
    if (holdsFocus(this.host.nativeElement)) {
      this.host.nativeElement.querySelector<HTMLElement>('[data-fact]')?.focus();
    }
    this.store.updateFact(fact, announcement);
  }

  /** Sends a change and applies its result only while the page still shows this campaign. */
  private async run(
    kind: 'change' | 'recite',
    change: (campaignId: string, fact: StateFactDto) => Promise<() => void>,
  ): Promise<void> {
    if (this.busy()) {
      return;
    }
    const campaignId = this.campaignId();
    const fact = this.fact();
    this.busy.set(kind);
    this.clearMessages();
    try {
      const apply = await change(campaignId, fact);
      if (this.store.isShowing(campaignId)) {
        apply();
      }
    } catch (error) {
      if (this.store.isShowing(campaignId)) {
        this.fail(fact.id, toStateApiError(error));
      }
    } finally {
      this.busy.set(null);
    }
  }

  private fail(factId: string, { code, fields }: StateApiError): void {
    if (code === 'state_fact_not_found') {
      this.leave(factId, stateErrorMessage(code));
      return;
    }
    if (code === 'state_fact_not_flagged' || code === 'state_fact_not_updated') {
      void this.store.reload();
    }
    const names = Object.keys(fields);
    if (names.length > 0 && names.every((name) => formFields.has(name))) {
      this.fieldErrors.set(
        Object.fromEntries(
          Object.entries(fields).map(([field, fieldCode]) => [field, stateErrorMessage(fieldCode)]),
        ),
      );
      if (holdsFocus(this.host.nativeElement)) {
        this.focusAfterRender('[aria-invalid="true"]');
      }
      return;
    }
    this.error.set(
      code === 'state_source_too_large'
        ? 'La versión actual de la fuente pasa de 200 KB y no se puede buscar el dato en ella.'
        : stateErrorMessage(code),
    );
  }

  private leave(factId: string, announcement: string): void {
    moveFocusOut(this.host.nativeElement, '[data-fact]');
    this.store.factDrafts.close(factId);
    this.store.removeFact(factId, announcement);
  }

  private clearMessages(): void {
    this.error.set(null);
    this.notice.set(null);
    this.fieldErrors.set({});
  }

  private focusAfterRender(selector: string): void {
    if (this.destroyRef.destroyed) {
      return;
    }
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}

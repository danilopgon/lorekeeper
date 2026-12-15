import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  input,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EditStateEntityRequest, StateEntityDto } from '../../../../shared/api/generated/state';
import { StateApiError, stateErrorMessage, toStateApiError } from '../../api/state-api-error';
import { StateCommands } from '../../api/state-commands.service';
import { factHistories } from '../../models/entity-groups';
import { entityKindOptions } from '../../models/entity-kind';
import { CampaignStateStore } from '../../state/campaign-state.store';
import { EntityDraft } from '../../state/drafts';
import { FactRowComponent } from '../fact-row/fact-row.component';
import { holdsFocus, moveFocusOut } from '../row-focus';

type Mode = 'view' | 'edit' | 'remove';
type Field = 'name' | 'aliases' | 'kind';

const formFields: ReadonlySet<string> = new Set<Field>(['name', 'aliases', 'kind']);

/** One entity: its aliases, its current facts with their history, and how to correct or delete it. */
@Component({
  imports: [FactRowComponent, FormsModule],
  selector: 'app-entity-row',
  templateUrl: './entity-row.component.html',
})
export class EntityRowComponent {
  readonly entity = input.required<StateEntityDto>();
  readonly campaignId = input.required<string>();

  private readonly commands = inject(StateCommands);
  private readonly store = inject(CampaignStateStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly kindOptions = entityKindOptions;
  protected readonly histories = computed(() => factHistories(this.entity().facts));
  protected readonly aliases = computed(() => this.entity().aliases.join(', '));
  /** The open form, which outlives this row when the list builds it again. */
  protected readonly draft = computed(() => this.store.entityDrafts.get(this.entity().id));
  private readonly removing = signal(false);
  protected readonly mode = computed<Mode>(() =>
    this.draft() ? 'edit' : this.removing() ? 'remove' : 'view',
  );
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly fieldErrors = signal<Partial<Record<Field, string>>>({});

  protected open(mode: Exclude<Mode, 'view'>): void {
    const entity = this.entity();
    this.clearErrors();
    if (mode === 'edit') {
      this.store.entityDrafts.open(entity.id, {
        name: entity.name,
        aliases: entity.aliases.join('\n'),
        kind: entity.kind,
        opened: entity,
      });
    } else {
      this.removing.set(true);
    }
    this.focusAfterRender('[data-entity-autofocus]');
  }

  protected close(): void {
    if (this.busy()) {
      return;
    }
    const opened = this.mode();
    this.clearErrors();
    this.removing.set(false);
    this.store.entityDrafts.close(this.entity().id);
    this.focusAfterRender(`[data-entity-action="${opened}"]`);
  }

  protected save(draft: EntityDraft): Promise<void> {
    const { opened } = draft;
    const written = draft.aliases
      .split('\n')
      .map((alias) => alias.trim())
      .filter((alias) => alias !== '');
    // Accepting a proposal can add an alias while the form is open, and the list is sent whole.
    const addedMeanwhile = this.entity().aliases.filter(
      (alias) => !opened.aliases.includes(alias) && !written.includes(alias),
    );
    const request: EditStateEntityRequest = {
      ...(draft.name !== opened.name && { name: draft.name }),
      ...(written.join('\n') !== opened.aliases.join('\n') && {
        aliases: [...written, ...addedMeanwhile],
      }),
      ...(draft.kind !== opened.kind && { kind: draft.kind }),
    };
    return this.run(async (campaignId, { id }) => {
      const entity = await this.commands.editEntity(campaignId, id, request);
      return () => {
        const returnFocus = this.formHoldsFocus();
        this.store.entityDrafts.close(id);
        this.store.updateEntity(entity, `«${entity.name}» guardada.`);
        if (returnFocus) {
          this.focusAfterRender('[data-entity-action="edit"]');
        }
      };
    });
  }

  protected remove(): Promise<void> {
    return this.run(async (campaignId, { id, name }) => {
      await this.commands.deleteEntity(campaignId, id);
      return () => this.leave(id, `«${name}» borrada.`);
    });
  }

  /** Sends a change and applies its result only while the page still shows this campaign. */
  private async run(
    change: (campaignId: string, entity: StateEntityDto) => Promise<() => void>,
  ): Promise<void> {
    if (this.busy()) {
      return;
    }
    const campaignId = this.campaignId();
    const entity = this.entity();
    this.busy.set(true);
    this.clearErrors();
    try {
      const apply = await change(campaignId, entity);
      if (this.store.isShowing(campaignId)) {
        apply();
      }
    } catch (error) {
      if (this.store.isShowing(campaignId)) {
        this.fail(entity.id, toStateApiError(error));
      }
    } finally {
      this.busy.set(false);
    }
  }

  private fail(entityId: string, { code, fields }: StateApiError): void {
    if (code === 'state_entity_not_found') {
      this.leave(entityId, 'Esa entidad ya no existe.');
      return;
    }
    const names = Object.keys(fields);
    if (names.length > 0 && names.every((name) => formFields.has(name))) {
      this.fieldErrors.set(
        Object.fromEntries(
          Object.entries(fields).map(([field, fieldCode]) => [field, stateErrorMessage(fieldCode)]),
        ),
      );
      if (this.formHoldsFocus()) {
        this.focusAfterRender('[aria-invalid="true"]');
      }
      return;
    }
    this.error.set(
      code === 'state_entity_name_conflict'
        ? 'Ese nombre o alguno de los alias ya es de otra entidad.'
        : stateErrorMessage(code),
    );
  }

  private leave(entityId: string, announcement: string): void {
    moveFocusOut(this.host.nativeElement, '[data-entity]');
    this.store.entityDrafts.close(entityId);
    this.store.removeEntity(entityId, announcement);
  }

  /** Focus on one of the entity's facts belongs to that fact, not to this form. */
  private formHoldsFocus(): boolean {
    return holdsFocus(this.host.nativeElement) && !document.activeElement?.closest('app-fact-row');
  }

  private clearErrors(): void {
    this.error.set(null);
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

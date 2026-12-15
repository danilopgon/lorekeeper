import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  OnDestroy,
  OnInit,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  EditStateEntityRequest,
  StateEntityDto,
  StateEntityKindDto,
} from '../../../../shared/api/generated/state';
import { StateApiError, stateErrorMessage, toStateApiError } from '../../api/state-api-error';
import { StateCommands } from '../../api/state-commands.service';
import { factHistories } from '../../models/entity-groups';
import { entityKindOptions } from '../../models/entity-kind';
import { CampaignStateStore } from '../../state/campaign-state.store';
import { FactRowComponent } from '../fact-row/fact-row.component';
import { holdsFocus, moveFocusOut } from '../row-focus';

type Mode = 'view' | 'edit' | 'remove';
type Field = 'name' | 'aliases' | 'kind';

interface Draft {
  name: string;
  aliases: string;
  kind: StateEntityKindDto;
  opened: StateEntityDto;
}

const formFields: ReadonlySet<string> = new Set<Field>(['name', 'aliases', 'kind']);

/** One entity: its aliases, its current facts with their history, and how to correct or delete it. */
@Component({
  imports: [FactRowComponent, FormsModule],
  selector: 'app-entity-row',
  templateUrl: './entity-row.component.html',
})
export class EntityRowComponent implements OnInit, OnDestroy {
  readonly entity = input.required<StateEntityDto>();
  readonly campaignId = input.required<string>();

  private readonly commands = inject(StateCommands);
  private readonly store = inject(CampaignStateStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly kindOptions = entityKindOptions;
  protected readonly histories = computed(() => factHistories(this.entity().facts));
  protected readonly aliases = computed(() => this.entity().aliases.join(', '));
  protected readonly mode = signal<Mode>('view');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly fieldErrors = signal<Partial<Record<Field, string>>>({});

  protected editName = '';
  /** One alias per line, because a name may contain commas. */
  protected editAliases = '';
  protected editKind: StateEntityKindDto = 'npc';
  /** The entity as it was when the form opened: only what the GM changed is sent. */
  private opened: StateEntityDto | undefined;

  /** Opens again the form that was open when this row was last built. */
  ngOnInit(): void {
    const draft = this.store.drafts.get(this.entity().id) as Draft | undefined;
    if (draft) {
      this.store.drafts.delete(this.entity().id);
      this.editName = draft.name;
      this.editAliases = draft.aliases;
      this.editKind = draft.kind;
      this.opened = draft.opened;
      this.mode.set('edit');
    }
  }

  /** Keeps an open form for when the row is built again. */
  ngOnDestroy(): void {
    if (this.mode() === 'edit' && !this.busy() && this.opened) {
      const draft: Draft = {
        name: this.editName,
        aliases: this.editAliases,
        kind: this.editKind,
        opened: this.opened,
      };
      this.store.drafts.set(this.entity().id, draft);
    }
  }

  protected open(mode: Exclude<Mode, 'view'>): void {
    const entity = this.entity();
    this.opened = entity;
    this.editName = entity.name;
    this.editAliases = entity.aliases.join('\n');
    this.editKind = entity.kind;
    this.clearErrors();
    this.mode.set(mode);
    this.focusAfterRender('[data-entity-autofocus]');
  }

  protected close(): void {
    if (this.busy()) {
      return;
    }
    const opened = this.mode();
    this.clearErrors();
    this.mode.set('view');
    this.focusAfterRender(`[data-entity-action="${opened}"]`);
  }

  protected save(): Promise<void> {
    const opened = this.opened ?? this.entity();
    const written = this.editAliases
      .split('\n')
      .map((alias) => alias.trim())
      .filter((alias) => alias !== '');
    // Accepting a proposal can add an alias while the form is open, and the list is sent whole.
    const addedMeanwhile = this.entity().aliases.filter(
      (alias) => !opened.aliases.includes(alias) && !written.includes(alias),
    );
    const request: EditStateEntityRequest = {
      ...(this.editName !== opened.name && { name: this.editName }),
      ...(written.join('\n') !== opened.aliases.join('\n') && {
        aliases: [...written, ...addedMeanwhile],
      }),
      ...(this.editKind !== opened.kind && { kind: this.editKind }),
    };
    return this.run(async (campaignId, { id }) => {
      const entity = await this.commands.editEntity(campaignId, id, request);
      return () => {
        const returnFocus = this.formHoldsFocus();
        this.mode.set('view');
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
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}

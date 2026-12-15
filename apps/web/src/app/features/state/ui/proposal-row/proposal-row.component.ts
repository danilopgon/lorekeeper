import { NgTemplateOutlet } from '@angular/common';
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
import {
  AcceptStateProposalRequest,
  StateEntityChoiceRequest,
  StateEntityKindDto,
  StateProposalDto,
} from '../../../../shared/api/generated/state';
import { StateApiError, stateErrorMessage, toStateApiError } from '../../api/state-api-error';
import { StateCommands } from '../../api/state-commands.service';
import { entityKindLabel, entityKindOptions } from '../../models/entity-kind';
import { CampaignStateStore } from '../../state/campaign-state.store';
import { StateCitationComponent } from '../state-citation/state-citation.component';

/** Destination value for an entity created from the proposal; any other value is an entity's id. */
const newEntity = 'new';

/** Codes after which the proposal cannot be decided any more, so its row goes away. */
const settledCodes = new Set(['state_proposal_decided', 'state_proposal_not_found']);

/** Request fields as the API names them. */
type Field = 'entity.id' | 'entity.name' | 'entity.kind' | 'key' | 'value';

const formFields: ReadonlySet<string> = new Set<Field>([
  'entity.id',
  'entity.name',
  'entity.kind',
  'key',
  'value',
]);

/** One pending proposal: what it changes, the entity it goes to and the fragment it comes from. */
@Component({
  imports: [FormsModule, NgTemplateOutlet, StateCitationComponent],
  selector: 'app-proposal-row',
  templateUrl: './proposal-row.component.html',
})
export class ProposalRowComponent {
  readonly proposal = input.required<StateProposalDto>();
  readonly campaignId = input.required<string>();

  private readonly commands = inject(StateCommands);
  private readonly store = inject(CampaignStateStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly newEntity = newEntity;
  protected readonly kindLabel = entityKindLabel;
  protected readonly kindOptions = entityKindOptions;
  protected readonly editing = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly fieldErrors = signal<Partial<Record<Field, string>>>({});

  /**
   * What the GM picked, or had on screen when they began to edit; until then the matched entity is
   * offered, or a new one without a match.
   */
  private readonly picked = signal<string | null>(null);
  protected readonly matched = computed(() => this.proposal().matchedEntity);
  protected readonly otherEntities = computed(() =>
    this.store.entities().filter((entity) => entity.id !== this.matched()?.id),
  );
  /** Empty when the picked entity no longer exists: the GM must pick again. */
  protected readonly destination = computed(() => {
    const matchedId = this.matched()?.id;
    const picked = this.picked();
    const exists =
      picked === newEntity ||
      picked === matchedId ||
      this.otherEntities().some((entity) => entity.id === picked);
    if (picked !== null) {
      return exists ? picked : '';
    }
    return matchedId ?? newEntity;
  });
  /** The value the destination has now for this key. */
  protected readonly currentValue = computed(() => {
    const { key, previousValue } = this.proposal();
    const destination = this.destination();
    if (destination === this.matched()?.id) {
      return previousValue;
    }
    const entity = this.store.entities().find(({ id }) => id === destination);
    return entity?.facts.find((fact) => fact.current && fact.key === key)?.value ?? null;
  });

  protected editKey = '';
  protected editValue = '';
  protected editName = '';
  protected editKind: StateEntityKindDto = 'npc';

  protected pick(destination: string): void {
    this.picked.set(destination);
    this.clearErrors();
  }

  protected edit(): void {
    const proposal = this.proposal();
    this.editKey = proposal.key;
    this.editValue = proposal.value;
    this.editName = proposal.entityName;
    this.editKind = proposal.kind;
    // A reload may match an entity meanwhile; it must not change where this edit goes.
    this.picked.set(this.destination());
    this.clearErrors();
    this.editing.set(true);
    this.focusAfterRender('[data-autofocus]');
  }

  protected cancel(): void {
    if (this.busy()) {
      return;
    }
    this.clearErrors();
    this.editing.set(false);
    this.focusAfterRender('[data-action="edit"]');
  }

  protected accept(): Promise<void> {
    if (this.destination() === '') {
      this.showFieldErrors({ 'entity.id': 'state_entity_not_found' });
      return Promise.resolve();
    }
    const request = this.request();
    return this.run(async (campaignId, { id, key }) => {
      const entity = await this.commands.accept(campaignId, id, request);
      return `Aceptada: ${request.key ?? key} en «${entity.name}».`;
    });
  }

  protected reject(): Promise<void> {
    return this.run(async (campaignId, { id, key, entityName }) => {
      await this.commands.reject(campaignId, id);
      return `Rechazada: ${key} de «${entityName}».`;
    });
  }

  /** The proposal as it is, or with the corrections while editing. */
  private request(): AcceptStateProposalRequest {
    const { entityName, kind } = this.proposal();
    const destination = this.destination();
    const created: StateEntityChoiceRequest = this.editing()
      ? { name: this.editName, kind: this.editKind }
      : { name: entityName, kind };
    const entity = destination === newEntity ? created : { id: destination };
    return this.editing() ? { entity, key: this.editKey, value: this.editValue } : { entity };
  }

  /** Sends a decision; its result announces it once the row leaves the list. */
  private async run(
    decide: (campaignId: string, proposal: StateProposalDto) => Promise<string>,
  ): Promise<void> {
    if (this.busy()) {
      return;
    }
    const campaignId = this.campaignId();
    const proposal = this.proposal();
    this.busy.set(true);
    this.clearErrors();
    try {
      const announcement = await decide(campaignId, proposal);
      if (this.store.isShowing(campaignId)) {
        this.moveFocusOut();
        this.store.settle(proposal.id, announcement);
      }
    } catch (error) {
      if (this.store.isShowing(campaignId)) {
        this.fail(proposal.id, toStateApiError(error));
      }
    } finally {
      this.busy.set(false);
    }
  }

  private fail(proposalId: string, { code, fields }: StateApiError): void {
    if (settledCodes.has(code)) {
      this.moveFocusOut();
      this.store.settle(proposalId, stateErrorMessage(code));
      return;
    }
    if (code === 'state_proposal_stale') {
      this.moveFocusOut();
      this.store.drop(proposalId, stateErrorMessage(code));
      return;
    }
    if (code === 'state_entity_not_found') {
      void this.store.reload();
      this.showFieldErrors({ 'entity.id': code });
      return;
    }
    if (
      this.editing() &&
      this.destination() === newEntity &&
      code === 'state_entity_name_conflict'
    ) {
      this.showFieldErrors({ 'entity.name': code });
      return;
    }
    const names = Object.keys(fields);
    if (this.editing() && names.length > 0 && names.every((name) => formFields.has(name))) {
      this.showFieldErrors(fields);
      return;
    }
    this.error.set(stateErrorMessage(code));
  }

  private showFieldErrors(codes: Readonly<Record<string, string>>): void {
    this.fieldErrors.set(
      Object.fromEntries(
        Object.entries(codes).map(([field, code]) => [field, stateErrorMessage(code)]),
      ),
    );
    if (this.holdsFocus()) {
      this.focusAfterRender('[aria-invalid="true"]');
    }
  }

  /** Moves focus to a neighbouring proposal before the row disappears, unless it is elsewhere. */
  private moveFocusOut(): void {
    if (!this.holdsFocus()) {
      return;
    }
    const own = this.host.nativeElement.querySelector<HTMLElement>('[data-proposal]');
    const all = [...document.querySelectorAll<HTMLElement>('[data-proposal]')];
    const index = own ? all.indexOf(own) : -1;
    const neighbour = index < 0 ? undefined : (all[index + 1] ?? all[index - 1]);
    (neighbour ?? document.getElementById('workspace-section-heading'))?.focus();
  }

  /** Whether focus is in the row, or nowhere because the row or its control went away. */
  private holdsFocus(): boolean {
    const active = document.activeElement;
    return !active || active === document.body || this.host.nativeElement.contains(active);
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

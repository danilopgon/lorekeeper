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
const settledCodes = new Set([
  'state_proposal_decided',
  'state_proposal_stale',
  'state_proposal_not_found',
]);

/** Request fields as the API names them. */
type Field = 'entity.id' | 'entity.name' | 'entity.kind' | 'key' | 'value';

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

  /** What the GM picked; until then the matched entity is offered, or a new one without a match. */
  private readonly picked = signal<string | null>(null);
  protected readonly matched = computed(() => this.proposal().matchedEntity);
  protected readonly otherEntities = computed(() =>
    this.store.entities().filter((entity) => entity.id !== this.matched()?.id),
  );
  protected readonly destination = computed(() => {
    const matchedId = this.matched()?.id;
    const picked = this.picked();
    const exists =
      picked === newEntity ||
      picked === matchedId ||
      this.otherEntities().some((entity) => entity.id === picked);
    return picked !== null && exists ? picked : (matchedId ?? newEntity);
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
    this.clearErrors();
    this.editing.set(true);
    this.focusAfterRender('[data-autofocus]');
  }

  protected cancel(): void {
    this.clearErrors();
    this.editing.set(false);
    this.focusAfterRender('[data-action="edit"]');
  }

  protected accept(): Promise<void> {
    const request = this.request();
    return this.run(async () => {
      const entity = await this.commands.accept(this.campaignId(), this.proposal().id, request);
      this.leave(`Propuesta aceptada en «${entity.name}».`);
    });
  }

  protected reject(): Promise<void> {
    return this.run(async () => {
      await this.commands.reject(this.campaignId(), this.proposal().id);
      this.leave('Propuesta rechazada.');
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

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.clearErrors();
    try {
      await action();
    } catch (error) {
      this.fail(toStateApiError(error));
    } finally {
      this.busy.set(false);
    }
  }

  private fail({ code, fields }: StateApiError): void {
    if (settledCodes.has(code)) {
      this.leave(stateErrorMessage(code));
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
    if (this.editing() && Object.keys(fields).length > 0) {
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
    this.focusAfterRender('[aria-invalid="true"]');
  }

  /** Takes the row off the list, moving focus to a neighbouring proposal before it disappears. */
  private leave(announcement: string): void {
    const own = this.host.nativeElement.querySelector<HTMLElement>('[data-proposal]');
    const all = [...document.querySelectorAll<HTMLElement>('[data-proposal]')];
    const index = own ? all.indexOf(own) : -1;
    const neighbour = all[index + 1] ?? all[index - 1];
    (neighbour ?? document.getElementById('workspace-section-heading'))?.focus();
    this.store.settle(this.proposal().id, announcement);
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

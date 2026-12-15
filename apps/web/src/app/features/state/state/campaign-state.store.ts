import { computed, DestroyRef, inject, Injectable, signal, WritableSignal } from '@angular/core';
import {
  StateEntityDto,
  StateFactDto,
  StateProposalDto,
} from '../../../shared/api/generated/state';
import { connectSourceEvents, SOURCE_EVENT_SOURCE_FACTORY } from '../../sources/api/source-events';
import { StateCommands } from '../api/state-commands.service';
import { connectStateEvents, STATE_EVENT_SOURCE_FACTORY } from '../api/state-events';
import { Drafts, EntityDraft, FactDraft } from './drafts';

type Connection = 'connecting' | 'live' | 'offline';

/**
 * The live state of one campaign: its pending proposals and its entities. Both are reloaded after
 * every state event, and after every source event too, because updating or removing a source makes
 * its proposals stale and flags its facts (`03`). Provide it per page so it ends with the page.
 */
@Injectable()
export class CampaignStateStore {
  private readonly commands = inject(StateCommands);
  private readonly stateEventSourceFactory = inject(STATE_EVENT_SOURCE_FACTORY);
  private readonly sourceEventSourceFactory = inject(SOURCE_EVENT_SOURCE_FACTORY);

  private campaignId: string | undefined;
  private connections: (() => void)[] = [];
  /** The running request; `start` drops it so a new campaign loads at once. */
  private inflight: symbol | undefined;
  private reloadAgain = false;
  private readonly loadedProposals = signal<readonly StateProposalDto[]>([]);
  /** Decided here: a reload that began before the decision must not show them again. */
  private readonly decided = signal<ReadonlySet<string>>(new Set());
  private readonly stateStream = signal<Connection>('connecting');
  private readonly sourceStream = signal<Connection>('connecting');

  /** Pending proposals, by session, source and fragment. */
  readonly proposals = computed(() =>
    this.loadedProposals().filter((proposal) => !this.decided().has(proposal.id)),
  );
  /** Entities with their facts, by kind and name. */
  readonly entities = signal<readonly StateEntityDto[]>([]);
  readonly loadState = signal<'loading' | 'ready' | 'error'>('loading');
  /** A reload of an already shown state failed, so it may be out of date. */
  readonly stale = signal(false);
  readonly offline = computed(
    () => this.stateStream() === 'offline' || this.sourceStream() === 'offline',
  );
  readonly entityDrafts = new Drafts<EntityDraft>();
  readonly factDrafts = new Drafts<FactDraft>();
  /** Latest change, for a polite live region. */
  readonly announcement = signal('');

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.disconnect();
      this.campaignId = undefined;
    });
  }

  /** Loads the campaign's state and follows its changes. */
  start(campaignId: string): void {
    this.disconnect();
    this.campaignId = campaignId;
    this.inflight = undefined;
    this.reloadAgain = false;
    this.loadedProposals.set([]);
    this.decided.set(new Set());
    this.entityDrafts.clear();
    this.factDrafts.clear();
    this.entities.set([]);
    this.loadState.set('loading');
    this.stale.set(false);
    this.announcement.set('');
    this.stateStream.set('connecting');
    this.sourceStream.set('connecting');
    void this.reload();
    this.connections = [
      connectStateEvents(this.stateEventSourceFactory, campaignId, (message) =>
        this.receive(this.stateStream, message),
      ),
      connectSourceEvents(this.sourceEventSourceFactory, campaignId, (message) =>
        this.receive(this.sourceStream, message.kind),
      ),
    ];
  }

  /** Reloads both lists; a request made while one is running reloads once more afterwards. */
  async reload(): Promise<void> {
    const campaignId = this.campaignId;
    if (!campaignId) {
      return;
    }
    if (this.inflight) {
      this.reloadAgain = true;
      return;
    }

    const request = Symbol('reload');
    this.inflight = request;
    try {
      const [proposals, entities] = await Promise.all([
        this.commands.proposals(campaignId),
        this.commands.entities(campaignId),
      ]);
      if (this.inflight === request) {
        this.announceNew(proposals);
        this.loadedProposals.set(proposals);
        this.entities.set(entities);
        this.loadState.set('ready');
        this.stale.set(false);
      }
    } catch {
      if (this.inflight === request) {
        if (this.loadState() === 'ready') {
          this.stale.set(true);
        } else {
          this.loadState.set('error');
        }
      }
    } finally {
      if (this.inflight === request) {
        this.inflight = undefined;
      }
    }

    if (this.inflight === undefined && this.reloadAgain) {
      this.reloadAgain = false;
      await this.reload();
    }
  }

  /** Reloads on the GM's request, saying so again if it fails again. */
  retry(): void {
    this.stale.set(false);
    if (this.loadState() === 'error') {
      this.loadState.set('loading');
    }
    void this.reload();
  }

  /** Whether the page still shows this campaign, for an answer that arrives late. */
  isShowing(campaignId: string): boolean {
    return this.campaignId === campaignId;
  }

  /** Takes a decided proposal off the list for good and reloads what it may have changed. */
  settle(proposalId: string, announcement: string): void {
    this.decided.update((decided) => new Set(decided).add(proposalId));
    this.announcement.set(announcement);
    void this.reload();
  }

  /** Takes a stale proposal off the list; a reload shows it again if its source makes it valid. */
  drop(proposalId: string, announcement: string): void {
    this.loadedProposals.update((proposals) => proposals.filter(({ id }) => id !== proposalId));
    this.announcement.set(announcement);
    void this.reload();
  }

  /** Shows an edited entity at once and reloads, because a new name can match proposals. */
  updateEntity(entity: StateEntityDto, announcement: string): void {
    this.entities.update((entities) =>
      entities.map((current) => (current.id === entity.id ? entity : current)),
    );
    this.announcement.set(announcement);
    void this.reload();
  }

  /** Takes a deleted entity off the list and reloads. */
  removeEntity(entityId: string, announcement: string): void {
    this.entities.update((entities) => entities.filter(({ id }) => id !== entityId));
    this.announcement.set(announcement);
    void this.reload();
  }

  /** Shows a changed fact at once and reloads, because its key decides which value is current. */
  updateFact(fact: StateFactDto, announcement: string): void {
    this.changeFacts((facts) =>
      facts.some(({ id }) => id === fact.id)
        ? facts.map((other) => {
            if (other.id === fact.id) {
              return fact;
            }
            // Under its new key the fact can supersede the value that was current there.
            return fact.current && other.key === fact.key ? { ...other, current: false } : other;
          })
        : facts,
    );
    this.announcement.set(announcement);
    void this.reload();
  }

  /** Takes a deleted fact off its entity and reloads. */
  removeFact(factId: string, announcement: string): void {
    this.changeFacts((facts) => facts.filter(({ id }) => id !== factId));
    this.announcement.set(announcement);
    void this.reload();
  }

  private changeFacts(change: (facts: StateFactDto[]) => StateFactDto[]): void {
    this.entities.update((entities) =>
      entities.map((entity) => ({ ...entity, facts: withCurrentValues(change(entity.facts)) })),
    );
  }

  private receive(stream: WritableSignal<Connection>, message: string): void {
    if (message === 'disconnected') {
      stream.set('offline');
      return;
    }
    if (message === 'opened') {
      stream.set('live');
    }
    void this.reload();
  }

  private announceNew(proposals: readonly StateProposalDto[]): void {
    if (this.loadState() !== 'ready') {
      return;
    }
    const known = new Set(this.loadedProposals().map((proposal) => proposal.id));
    const added = proposals.filter((proposal) => !known.has(proposal.id)).length;
    if (added > 0) {
      const label = added === 1 ? '1 propuesta nueva' : `${added} propuestas nuevas`;
      this.announcement.set(`${label}; ${proposals.length} en total.`);
    }
  }

  private disconnect(): void {
    this.connections.forEach((close) => close());
    this.connections = [];
  }
}

/** Makes the latest superseded fact current for a key that has lost its current one. */
function withCurrentValues(facts: StateFactDto[]): StateFactDto[] {
  const keys = new Set(facts.filter((fact) => fact.current).map((fact) => fact.key));
  return facts.map((fact) => {
    if (keys.has(fact.key)) {
      return fact;
    }
    keys.add(fact.key);
    return { ...fact, current: true };
  });
}

import { computed, DestroyRef, inject, Injectable, signal, WritableSignal } from '@angular/core';
import { StateEntityDto, StateProposalDto } from '../../../shared/api/generated/state';
import { connectSourceEvents, SOURCE_EVENT_SOURCE_FACTORY } from '../../sources/api/source-events';
import { StateCommands } from '../api/state-commands.service';
import { connectStateEvents, STATE_EVENT_SOURCE_FACTORY } from '../api/state-events';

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
  /** Latest change, for a polite live region. */
  readonly announcement = signal('');

  constructor() {
    inject(DestroyRef).onDestroy(() => this.disconnect());
  }

  /** Loads the campaign's state and follows its changes. */
  start(campaignId: string): void {
    this.disconnect();
    this.campaignId = campaignId;
    this.inflight = undefined;
    this.reloadAgain = false;
    this.loadedProposals.set([]);
    this.decided.set(new Set());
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

  /** Takes a proposal that is no longer pending off the list and reloads what it may have changed. */
  settle(proposalId: string, announcement: string): void {
    this.decided.update((decided) => new Set(decided).add(proposalId));
    this.announcement.set(announcement);
    void this.reload();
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
      this.announcement.set(added === 1 ? '1 propuesta nueva.' : `${added} propuestas nuevas.`);
    }
  }

  private disconnect(): void {
    this.connections.forEach((close) => close());
    this.connections = [];
  }
}

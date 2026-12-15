import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { StateSourceDto } from '../../../shared/api/generated/state';
import { StateCommands } from '../api/state-commands.service';
import { connectStateEvents, STATE_EVENT_SOURCE_FACTORY } from '../api/state-events';

/**
 * What each source of one campaign can propose: whether it may, its run and its pending proposals.
 * It complements the source list, which still works when this fails to load.
 * Provide it per page so it ends with the page.
 */
@Injectable()
export class StateSourcesStore {
  private readonly commands = inject(StateCommands);
  private readonly eventSourceFactory = inject(STATE_EVENT_SOURCE_FACTORY);

  private campaignId: string | undefined;
  private disconnect: (() => void) | undefined;
  /** The running request; `start` drops it so a new campaign loads at once. */
  private inflight: symbol | undefined;
  private reloadAgain = false;
  private settled: Promise<void> = Promise.resolve();

  /** By source id; empty until loaded. */
  readonly sources = signal<ReadonlyMap<string, StateSourceDto>>(new Map());

  /** The last load failed, so what is shown may be missing or out of date. */
  readonly stale = signal(false);

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.disconnect?.();
      this.campaignId = undefined;
    });
  }

  /** Loads the campaign's sources and follows their runs and proposals. */
  start(campaignId: string): void {
    this.disconnect?.();
    this.campaignId = campaignId;
    this.inflight = undefined;
    this.reloadAgain = false;
    this.sources.set(new Map());
    this.stale.set(false);
    void this.reload();
    this.disconnect = connectStateEvents(this.eventSourceFactory, campaignId, (message) => {
      if (message !== 'disconnected') {
        void this.reload();
      }
    });
  }

  /** Reloads on the GM's request, saying so again if it fails again. */
  retry(): void {
    this.stale.set(false);
    void this.reload();
  }

  /**
   * Reloads every source; a request made while one is running reloads once more afterwards.
   * Resolves once nothing is left to reload.
   */
  reload(): Promise<void> {
    if (this.inflight) {
      this.reloadAgain = true;
    } else {
      this.settled = this.load();
    }
    return this.settled;
  }

  private async load(): Promise<void> {
    const campaignId = this.campaignId;
    if (!campaignId) {
      return;
    }

    const request = Symbol('reload');
    this.inflight = request;
    try {
      const sources = await this.commands.sources(campaignId);
      if (this.inflight === request) {
        this.sources.set(new Map(sources.map((source) => [source.sourceId, source])));
        this.stale.set(false);
      }
    } catch {
      if (this.inflight === request) {
        this.stale.set(true);
      }
    }
    if (this.inflight !== request) {
      return;
    }
    this.inflight = undefined;
    if (this.reloadAgain) {
      this.reloadAgain = false;
      await this.load();
    }
  }

  /** Starts a proposal run of the source's published version and shows it at once. */
  async propose(campaignId: string, sourceId: string): Promise<void> {
    const source = await this.commands.propose(campaignId, sourceId);
    if (campaignId !== this.campaignId) {
      return;
    }
    this.sources.update((current) => new Map(current).set(sourceId, source));
    // The run may have moved on while its answer was on the way.
    void this.reload();
  }
}

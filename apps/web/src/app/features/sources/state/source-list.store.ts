import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { NotionSyncRunDto, SourceDto } from '../../../shared/api/generated/sources';
import { SourceCommands } from '../api/source-commands.service';
import {
  connectSourceEvents,
  SOURCE_EVENT_SOURCE_FACTORY,
  SourceStreamMessage,
} from '../api/source-events';
import { describeSourceStatus } from '../models/source-status';

/** What the Notion view hears from the source stream: each (re)connection and each run change. */
export interface NotionStreamListener {
  opened(): void;
  run(run: NotionSyncRunDto): void;
  /** A Notion source left the list, so its page became excluded. */
  notionSourceRemoved(): void;
}

/**
 * The live source list of one campaign: loaded over HTTP, kept current by source events and
 * reloaded after every (re)connection. Provide it per page so it ends with the page.
 */
@Injectable()
export class SourceListStore {
  private readonly commands = inject(SourceCommands);
  private readonly eventSourceFactory = inject(SOURCE_EVENT_SOURCE_FACTORY);

  private campaignId: string | undefined;
  private disconnect: (() => void) | undefined;
  /** The running list request; `start` drops it so a new campaign loads at once. */
  private inflight: symbol | undefined;
  private reloadAgain = false;
  private readonly notionListeners = new Set<NotionStreamListener>();
  private readonly byId = signal<ReadonlyMap<string, SourceDto>>(new Map());

  /** Sources, newest first. */
  readonly sources = computed(() =>
    [...this.byId().values()].sort((a, b) => b.createdAt.localeCompare(a.createdAt)),
  );
  readonly loadState = signal<'loading' | 'ready' | 'error'>('loading');
  /** A reload of an already shown list failed, so the list may be out of date. */
  readonly stale = signal(false);
  readonly live = signal<'connecting' | 'live' | 'offline'>('connecting');
  /** Latest progress change, for a polite live region. */
  readonly announcement = signal('');

  constructor() {
    inject(DestroyRef).onDestroy(() => this.disconnect?.());
  }

  /** Loads the campaign's sources and follows their changes. */
  start(campaignId: string): void {
    this.disconnect?.();
    this.campaignId = campaignId;
    this.inflight = undefined;
    this.reloadAgain = false;
    this.byId.set(new Map());
    this.loadState.set('loading');
    this.stale.set(false);
    this.live.set('connecting');
    void this.reload();
    this.disconnect = connectSourceEvents(this.eventSourceFactory, campaignId, (message) =>
      this.receive(message),
    );
  }

  /** Shares the campaign's stream with the Notion view; returns a function that stops sharing. */
  followNotion(listener: NotionStreamListener): () => void {
    this.notionListeners.add(listener);
    return () => this.notionListeners.delete(listener);
  }

  /** Reloads the list; a request made while one is running reloads once more afterwards. */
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
      const sources = await this.commands.list(campaignId);
      if (campaignId === this.campaignId) {
        const previous = this.byId();
        const next = new Map(sources.map((source) => [source.id, source]));
        this.byId.set(next);
        // A removal heard while this list was read only marked it for reloading.
        if (
          [...previous.values()].some(
            (source) => source.origin === 'notion' && !next.has(source.id),
          )
        ) {
          this.notionListeners.forEach((listener) => listener.notionSourceRemoved());
        }
        this.loadState.set('ready');
        this.stale.set(false);
        for (const source of sources) {
          const before = previous.get(source.id);
          if (before) {
            this.announceChange(before, source);
          }
        }
      }
    } catch {
      if (campaignId === this.campaignId) {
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

  /** Records a source returned by a command, so the row updates before its event arrives. */
  upsert(source: SourceDto): void {
    if (source.campaignId !== this.campaignId) {
      return;
    }
    const previous = this.byId().get(source.id);
    this.byId.update((current) => new Map(current).set(source.id, source));
    this.announceChange(previous, source);
  }

  /** Drops a removed source from the list. */
  delete(sourceId: string): void {
    const removed = this.byId().get(sourceId);
    if (!removed) {
      return;
    }
    this.byId.update((current) => {
      const next = new Map(current);
      next.delete(sourceId);
      return next;
    });
    this.announcement.set(`«${removed.title}» quitada.`);
    if (removed.origin === 'notion') {
      this.notionListeners.forEach((listener) => listener.notionSourceRemoved());
    }
  }

  private receive(message: SourceStreamMessage): void {
    switch (message.kind) {
      case 'opened':
        this.live.set('live');
        void this.reload();
        this.notionListeners.forEach((listener) => listener.opened());
        return;
      case 'notion':
        this.notionListeners.forEach((listener) => listener.run(message.run));
        return;
      case 'disconnected':
        this.live.set('offline');
        return;
      case 'changed':
        if (message.source.campaignId !== this.campaignId) {
          return;
        }
        if (this.inflight) {
          this.reloadAgain = true;
          return;
        }
        this.upsert(message.source);
        return;
      case 'removed':
        if (message.campaignId !== this.campaignId) {
          return;
        }
        if (this.inflight) {
          this.reloadAgain = true;
          return;
        }
        this.delete(message.id);
        return;
    }
  }

  private announceChange(previous: SourceDto | undefined, next: SourceDto): void {
    const before = previous ? describeSourceStatus(previous) : undefined;
    const after = describeSourceStatus(next);
    const changed =
      before?.label !== after.label ||
      before.pendingUpdate !== after.pendingUpdate ||
      before.error !== after.error;
    if (changed) {
      // An available source can also carry a failed embedding; its reason is announced with any pending update.
      const embeddingError =
        after.label === 'Disponible' && next.processing?.state !== 'failed' ? after.error : null;
      const details = [after.pendingUpdate, embeddingError]
        .filter((detail): detail is string => !!detail)
        .map((detail) => detail.replace(/\.$/, ''));
      this.announcement.set(
        `«${next.title}»: ${details.length ? details.join('. ') : after.label}.`,
      );
    }
  }
}

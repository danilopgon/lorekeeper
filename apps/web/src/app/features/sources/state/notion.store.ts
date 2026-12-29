import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { NotionDto, NotionSyncRunDto } from '../../../shared/api/generated/notion';
import { NotionCommands } from '../api/notion-commands.service';
import { notionErrorMessage } from '../api/notion-api-error';
import { isActiveRun, latestRun } from '../models/notion-run';
import { SourceListStore } from './source-list.store';

/**
 * The Notion view of one campaign: loaded over HTTP, kept current by the runs on the source
 * stream, and reloaded after every (re)connection, when a run finishes and when a Notion source
 * is removed. Provide it per view.
 *
 * Runs reach the view on two channels, events and command responses, in any order, so a run
 * never replaces a more advanced snapshot of itself (`latestRun`).
 */
@Injectable()
export class NotionStore {
  private readonly commands = inject(NotionCommands);
  private readonly sources = inject(SourceListStore);

  private campaignId: string | undefined;
  private inflight: symbol | undefined;
  /** Settles when the running reload, and any it chains, has finished. */
  private reloading: Promise<void> = Promise.resolve();
  private reloadAgain = false;
  /** Bumped by every command that changes the view, so a reload read before it is discarded. */
  private changes = 0;
  /** The latest run event heard while a reload was in flight. */
  private runDuringReload: NotionSyncRunDto | undefined;
  private stopFollowing: (() => void) | undefined;

  readonly notion = signal<NotionDto | undefined>(undefined);
  readonly loadState = signal<'loading' | 'ready' | 'error'>('loading');
  /** A reload of an already shown view failed, so it may be out of date. */
  readonly stale = signal(false);
  /** Latest run change, for a polite live region. */
  readonly announcement = signal('');

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stopFollowing?.());
  }

  /** Loads the campaign's Notion view and follows its runs. */
  start(campaignId: string): void {
    this.stopFollowing?.();
    this.campaignId = campaignId;
    this.inflight = undefined;
    this.reloadAgain = false;
    this.runDuringReload = undefined;
    this.notion.set(undefined);
    this.loadState.set('loading');
    this.stale.set(false);
    this.stopFollowing = this.sources.followNotion({
      opened: () => void this.reload(),
      run: (run) => this.receive(run),
      // Removing a Notion source excludes its page (`03`).
      notionSourceRemoved: () => void this.reload(),
    });
    void this.reload();
  }

  /**
   * Reloads the view; a request made while one is running reloads once more afterwards. The
   * promise settles once the view holds data read after the call.
   */
  reload(): Promise<void> {
    if (this.inflight) {
      this.reloadAgain = true;
      return this.reloading;
    }
    this.reloading = this.load();
    return this.reloading;
  }

  private async load(): Promise<void> {
    const campaignId = this.campaignId;
    if (!campaignId) {
      return;
    }
    const request = Symbol('reload');
    const changes = this.changes;
    this.inflight = request;
    this.runDuringReload = undefined;
    try {
      const notion = await this.commands.get(campaignId);
      if (campaignId === this.campaignId && this.inflight === request) {
        if (changes !== this.changes) {
          this.reloadAgain = true;
        } else {
          const heard = this.runDuringReload;
          this.notion.set(
            heard ? { ...notion, lastRun: latestRun(notion.lastRun, heard) } : notion,
          );
          this.loadState.set('ready');
          this.stale.set(false);
        }
      }
    } catch {
      if (campaignId === this.campaignId && this.inflight === request) {
        if (this.loadState() === 'ready') {
          this.stale.set(true);
        } else {
          this.loadState.set('error');
        }
      }
    } finally {
      if (this.inflight === request) {
        this.inflight = undefined;
        this.runDuringReload = undefined;
      }
    }
    if (this.inflight === undefined && this.reloadAgain) {
      this.reloadAgain = false;
      await this.load();
    }
  }

  /** Saves the root and starts its sync; rejects with a `NotionApiError`. */
  async saveRoot(page: string, confirm: boolean): Promise<void> {
    const notion = await this.commands.configureRoot(this.requireCampaign(), page, confirm);
    this.changes++;
    const previous = this.notion()?.lastRun;
    const run = notion.lastRun ? latestRun(previous, notion.lastRun) : notion.lastRun;
    this.notion.set({ ...notion, lastRun: run });
    if (run) {
      this.announceRun(previous, run);
    }
  }

  /** Starts a sync of the configured root; rejects with a `NotionApiError`. */
  async sync(): Promise<void> {
    const run = await this.commands.sync(this.requireCampaign());
    this.receive(run);
  }

  /** Includes an excluded page again; one that is no longer excluded leaves the list as well. */
  async include(notionPageId: string): Promise<void> {
    const page = this.notion()?.excluded.find((item) => item.notionPageId === notionPageId);
    try {
      await this.commands.include(this.requireCampaign(), notionPageId);
    } catch (error) {
      if ((error as { code?: string }).code !== 'notion_exclusion_not_found') {
        throw error;
      }
      this.forgetExclusion(notionPageId);
      this.announcement.set(
        page ? `«${page.title}» ya no estaba excluida.` : 'Esa página ya no está excluida.',
      );
      void this.reload();
      return;
    }
    this.forgetExclusion(notionPageId);
    if (page) {
      this.announcement.set(`«${page.title}» se importará en la próxima sincronización.`);
    }
  }

  private forgetExclusion(notionPageId: string): void {
    this.changes++;
    const current = this.notion();
    if (current) {
      this.notion.set({
        ...current,
        excluded: current.excluded.filter((item) => item.notionPageId !== notionPageId),
      });
    }
  }

  private receive(run: NotionSyncRunDto): void {
    if (this.inflight) {
      this.runDuringReload = latestRun(this.runDuringReload, run);
    }
    const current = this.notion();
    if (!current) {
      return;
    }
    const previous = current.lastRun;
    const next = latestRun(previous, run);
    if (next === previous) {
      return;
    }
    this.notion.set({ ...current, lastRun: next });
    this.announceRun(previous, next);
    // A finished run changes the root title, the source count and the excluded pages.
    if (!isActiveRun(next)) {
      void this.reload();
    }
  }

  private announceRun(previous: NotionSyncRunDto | null | undefined, run: NotionSyncRunDto): void {
    if (previous?.id === run.id && previous.state === run.state) {
      return;
    }
    switch (run.state) {
      case 'queued':
        this.announcement.set('Sincronización con Notion en cola.');
        return;
      case 'reading':
        this.announcement.set('Leyendo páginas de Notion.');
        return;
      case 'applying':
        this.announcement.set('Aplicando los cambios de Notion.');
        return;
      case 'succeeded':
        this.announcement.set('Sincronización con Notion terminada.');
        return;
      case 'failed':
        this.announcement.set(`La sincronización falló. ${notionErrorMessage(run.errorCode)}`);
        return;
    }
  }

  private requireCampaign(): string {
    if (!this.campaignId) {
      throw new Error('NotionStore.start was not called.');
    }
    return this.campaignId;
  }
}

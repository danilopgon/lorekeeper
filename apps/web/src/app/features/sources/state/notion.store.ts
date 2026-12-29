import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { NotionDto, NotionSyncRunDto } from '../../../shared/api/generated/notion';
import { NotionCommands } from '../api/notion-commands.service';
import { notionErrorMessage } from '../api/notion-api-error';
import { isActiveRun } from '../models/notion-run';
import { SourceListStore } from './source-list.store';

/**
 * The Notion view of one campaign: loaded over HTTP, kept current by the runs on the source
 * stream and reloaded after every (re)connection and when a run finishes. Provide it per view.
 */
@Injectable()
export class NotionStore {
  private readonly commands = inject(NotionCommands);
  private readonly sources = inject(SourceListStore);

  private campaignId: string | undefined;
  private inflight: symbol | undefined;
  private reloadAgain = false;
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
    this.notion.set(undefined);
    this.loadState.set('loading');
    this.stale.set(false);
    this.stopFollowing = this.sources.followNotion({
      opened: () => void this.reload(),
      run: (run) => this.receive(run),
    });
    void this.reload();
  }

  /** Reloads the view; a request made while one is running reloads once more afterwards. */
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
      const notion = await this.commands.get(campaignId);
      if (campaignId === this.campaignId) {
        this.notion.set(notion);
        this.loadState.set('ready');
        this.stale.set(false);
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

  /** Saves the root and starts its sync; rejects with a `NotionApiError`. */
  async saveRoot(page: string, confirm: boolean): Promise<void> {
    const notion = await this.commands.configureRoot(this.requireCampaign(), page, confirm);
    this.notion.set(notion);
    if (notion.lastRun) {
      this.announceRun(undefined, notion.lastRun);
    }
  }

  /** Starts a sync of the configured root; rejects with a `NotionApiError`. */
  async sync(): Promise<void> {
    const run = await this.commands.sync(this.requireCampaign());
    this.receive(run);
  }

  /** Includes an excluded page again and drops it from the excluded list. */
  async include(notionPageId: string): Promise<void> {
    await this.commands.include(this.requireCampaign(), notionPageId);
    const current = this.notion();
    const page = current?.excluded.find((item) => item.notionPageId === notionPageId);
    if (current) {
      this.notion.set({
        ...current,
        excluded: current.excluded.filter((item) => item.notionPageId !== notionPageId),
      });
    }
    if (page) {
      this.announcement.set(`«${page.title}» se importará en la próxima sincronización.`);
    }
  }

  private receive(run: NotionSyncRunDto): void {
    if (this.inflight) {
      this.reloadAgain = true;
      return;
    }
    const current = this.notion();
    if (!current) {
      return;
    }
    const previous = current.lastRun;
    this.notion.set({ ...current, lastRun: run });
    this.announceRun(previous, run);
    // A finished run changes the root title, the source count and the excluded pages.
    if (!isActiveRun(run) && (previous?.id !== run.id || isActiveRun(previous))) {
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

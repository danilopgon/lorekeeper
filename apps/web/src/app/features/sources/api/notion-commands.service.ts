import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { firstValueFrom, Observable } from 'rxjs';
import { environment } from '../../../../environments/environment';
import { NotionDto, NotionSyncRunDto } from '../../../shared/api/generated/notion';
import {
  zConfigureNotionRootResponse,
  zGetNotionResponse,
  zQueueNotionSyncResponse,
} from '../../../shared/api/generated/notion/zod.gen';
import { toNotionApiError } from './notion-api-error';

/** Notion reads and writes for one campaign; failures reject with a `NotionApiError`. */
@Injectable({ providedIn: 'root' })
export class NotionCommands {
  private readonly http = inject(HttpClient);

  /** The campaign's Notion root, its latest run and its excluded pages. */
  get(campaignId: string): Promise<NotionDto> {
    return this.send(this.http.get<unknown>(notionUrl(campaignId)), zGetNotionResponse.parse);
  }

  /** Saves the root page and queues a sync; `confirm` accepts removing sources outside it. */
  configureRoot(campaignId: string, page: string, confirm: boolean): Promise<NotionDto> {
    return this.send(
      this.http.put<unknown>(`${notionUrl(campaignId)}/root`, { page, confirm }),
      zConfigureNotionRootResponse.parse,
    );
  }

  /** Queues a sync of the configured root. */
  sync(campaignId: string): Promise<NotionSyncRunDto> {
    return this.send(
      this.http.post<unknown>(`${notionUrl(campaignId)}/syncs`, null),
      zQueueNotionSyncResponse.parse,
    );
  }

  /** Includes an excluded page again; the next sync imports it. */
  async include(campaignId: string, notionPageId: string): Promise<void> {
    await this.send(
      this.http.delete(`${notionUrl(campaignId)}/exclusions/${encodeURIComponent(notionPageId)}`),
      () => undefined,
    );
  }

  private async send<T>(request: Observable<unknown>, parse: (body: unknown) => T): Promise<T> {
    try {
      return parse(await firstValueFrom(request));
    } catch (error) {
      throw toNotionApiError(error);
    }
  }
}

function notionUrl(campaignId: string): string {
  return `${environment.apiBaseUrl}/api/campaigns/${encodeURIComponent(campaignId)}/notion`;
}

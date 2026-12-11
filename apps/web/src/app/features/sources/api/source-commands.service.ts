import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../../environments/environment';
import {
  ContentMatchDto,
  EditSourceRequest,
  ImportItemDto,
  KnowledgeStatusDto,
  PasteSourceRequest,
  SourceCategoryDto,
  SourceDto,
  SourceSearchResultDto,
  SourceTextDto,
} from '../../../shared/api/generated/sources';
import {
  zEditSourceResponse,
  zFindContentMatchesResponse,
  zImportSourcesResponse,
  zListSourcesResponse,
  zPasteSourceResponse,
  zGetSourceTextResponse,
  zRetrySourceResponse,
  zSearchSourcesResponse,
  zUpdateSourceContentResponse,
} from '../../../shared/api/generated/sources/zod.gen';
import { toSourceApiError } from './source-api-error';

/** Result of a content update: `unchanged` when the content matches the published version. */
export interface ContentUpdateResult {
  source: SourceDto;
  unchanged: boolean;
}

/** One file to import with the metadata confirmed at review. */
export interface ImportFile {
  file: File;
  title: string;
  category: SourceCategoryDto | null;
  knowledgeStatus: KnowledgeStatusDto;
}

/** Replacement content for a source: pasted text or one file. */
export type ReplacementContent = { text: string } | { file: File };

/** Source reads and writes for one campaign; failures reject with a `SourceApiError`. */
@Injectable({ providedIn: 'root' })
export class SourceCommands {
  private readonly http = inject(HttpClient);

  /** Lists the campaign's non-removed sources. */
  list(campaignId: string): Promise<SourceDto[]> {
    return this.send(this.http.get<unknown>(sourcesUrl(campaignId)), zListSourcesResponse.parse);
  }

  /** Fragments of the campaign's published sources that match the words, most relevant first. */
  async search(campaignId: string, query: string): Promise<SourceSearchResultDto[]> {
    const result = await this.send(
      this.http.get<unknown>(`${sourcesUrl(campaignId)}/search`, { params: { q: query } }),
      zSearchSourcesResponse.parse,
    );
    return result.results;
  }

  /** The published text of one source with its chunk locators. */
  text(campaignId: string, sourceId: string): Promise<SourceTextDto> {
    return this.send(
      this.http.get<unknown>(`${sourceUrl(campaignId, sourceId)}/text`),
      zGetSourceTextResponse.parse,
    );
  }

  /** Adds pasted text as a new source; it is queued for processing. */
  paste(campaignId: string, request: PasteSourceRequest): Promise<SourceDto> {
    return this.send(
      this.http.post<unknown>(`${sourcesUrl(campaignId)}/pastes`, request),
      zPasteSourceResponse.parse,
    );
  }

  /** Lists the non-removed sources of this campaign whose content has one of these hashes. */
  async findContentMatches(campaignId: string, hashes: string[]): Promise<ContentMatchDto[]> {
    const result = await this.send(
      this.http.post<unknown>(`${sourcesUrl(campaignId)}/content-matches`, { hashes }),
      zFindContentMatchesResponse.parse,
    );
    return result.matches;
  }

  /** Imports a batch; each file is accepted or rejected on its own, in the order sent. */
  async importFiles(campaignId: string, files: ImportFile[]): Promise<ImportItemDto[]> {
    const form = new FormData();
    for (const item of files) {
      form.append('files', item.file, item.file.name);
    }
    form.append(
      'metadata',
      JSON.stringify(
        files.map(({ title, category, knowledgeStatus }) => ({ title, category, knowledgeStatus })),
      ),
    );
    const result = await this.send(
      this.http.post<unknown>(`${sourcesUrl(campaignId)}/imports`, form),
      zImportSourcesResponse.parse,
    );
    return result.items;
  }

  /** Edits title, category or knowledge status without reprocessing. */
  edit(campaignId: string, sourceId: string, request: EditSourceRequest): Promise<SourceDto> {
    return this.send(
      this.http.patch<unknown>(sourceUrl(campaignId, sourceId), request),
      zEditSourceResponse.parse,
    );
  }

  /** Replaces a source's content; identical content changes nothing. */
  async updateContent(
    campaignId: string,
    sourceId: string,
    content: ReplacementContent,
  ): Promise<ContentUpdateResult> {
    const form = new FormData();
    if ('file' in content) {
      form.append('file', content.file, content.file.name);
    } else {
      form.append('text', content.text);
    }

    try {
      const response = await firstValueFrom(
        this.http.put<unknown>(`${sourceUrl(campaignId, sourceId)}/content`, form, {
          observe: 'response',
        }),
      );
      return {
        source: zUpdateSourceContentResponse.parse(response.body),
        unchanged: response.status === 200,
      };
    } catch (error) {
      throw toSourceApiError(error);
    }
  }

  /** Queues a failed pending version again. */
  retry(campaignId: string, sourceId: string): Promise<SourceDto> {
    return this.send(
      this.http.post<unknown>(`${sourceUrl(campaignId, sourceId)}/retry`, null),
      zRetrySourceResponse.parse,
    );
  }

  /** Removes a source, including while it is processing. */
  async remove(campaignId: string, sourceId: string): Promise<void> {
    try {
      await firstValueFrom(this.http.delete(sourceUrl(campaignId, sourceId)));
    } catch (error) {
      throw toSourceApiError(error);
    }
  }

  private async send<T>(
    request: ReturnType<HttpClient['get']>,
    parse: (body: unknown) => T,
  ): Promise<T> {
    try {
      return parse(await firstValueFrom(request));
    } catch (error) {
      throw toSourceApiError(error);
    }
  }
}

/** Collection URL of a campaign's sources. */
export function sourcesUrl(campaignId: string): string {
  return `${environment.apiBaseUrl}/api/campaigns/${encodeURIComponent(campaignId)}/sources`;
}

function sourceUrl(campaignId: string, sourceId: string): string {
  return `${sourcesUrl(campaignId)}/${encodeURIComponent(sourceId)}`;
}

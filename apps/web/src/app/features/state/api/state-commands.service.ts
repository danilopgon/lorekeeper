import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { firstValueFrom, Observable } from 'rxjs';
import { environment } from '../../../../environments/environment';
import {
  AcceptStateProposalRequest,
  EditStateEntityRequest,
  EditStateFactRequest,
  RecitedStateFactDto,
  StateEntityDto,
  StateFactDto,
  StateProposalDto,
  StateSourceDto,
} from '../../../shared/api/generated/state';
import {
  zAcceptStateProposalResponse,
  zEditStateEntityResponse,
  zEditStateFactResponse,
  zKeepStateFactResponse,
  zListStateEntitiesResponse,
  zListStateProposalsResponse,
  zListStateSourcesResponse,
  zReciteStateFactResponse,
  zRequestStateProposalRunResponse,
} from '../../../shared/api/generated/state/zod.gen';
import { toStateApiError } from './state-api-error';

/** State reads and writes for one campaign; failures reject with a `StateApiError`. */
@Injectable({ providedIn: 'root' })
export class StateCommands {
  private readonly http = inject(HttpClient);

  /** The campaign's entities with their facts, by kind and name. */
  async entities(campaignId: string): Promise<StateEntityDto[]> {
    const result = await this.send(
      this.http.get<unknown>(`${stateUrl(campaignId)}/entities`),
      zListStateEntitiesResponse.parse,
    );
    return result.entities;
  }

  /** The pending proposals, by session, source and fragment. */
  async proposals(campaignId: string): Promise<StateProposalDto[]> {
    const result = await this.send(
      this.http.get<unknown>(`${stateUrl(campaignId)}/proposals`),
      zListStateProposalsResponse.parse,
    );
    return result.proposals;
  }

  /** Adds the proposed fact, perhaps corrected, to an existing entity or a new one. */
  accept(
    campaignId: string,
    proposalId: string,
    request: AcceptStateProposalRequest,
  ): Promise<StateEntityDto> {
    return this.send(
      this.http.post<unknown>(`${proposalUrl(campaignId, proposalId)}/accept`, request),
      zAcceptStateProposalResponse.parse,
    );
  }

  /** Drops a proposal; the same fact is not proposed again. */
  reject(campaignId: string, proposalId: string): Promise<void> {
    return this.send(
      this.http.post<unknown>(`${proposalUrl(campaignId, proposalId)}/reject`, null),
      () => undefined,
    );
  }

  /** Changes an entity's name, aliases or kind; a field left out stays as it is. */
  editEntity(
    campaignId: string,
    entityId: string,
    request: EditStateEntityRequest,
  ): Promise<StateEntityDto> {
    return this.send(
      this.http.patch<unknown>(entityUrl(campaignId, entityId), request),
      zEditStateEntityResponse.parse,
    );
  }

  /** Deletes an entity with its facts. */
  deleteEntity(campaignId: string, entityId: string): Promise<void> {
    return this.send(this.http.delete<unknown>(entityUrl(campaignId, entityId)), () => undefined);
  }

  /** Changes a fact's key or value and marks it as edited; a field left out stays as it is. */
  editFact(
    campaignId: string,
    factId: string,
    request: EditStateFactRequest,
  ): Promise<StateFactDto> {
    return this.send(
      this.http.patch<unknown>(factUrl(campaignId, factId), request),
      zEditStateFactResponse.parse,
    );
  }

  /** Deletes a fact; its source may propose it again. */
  deleteFact(campaignId: string, factId: string): Promise<void> {
    return this.send(this.http.delete<unknown>(factUrl(campaignId, factId)), () => undefined);
  }

  /** Clears a fact's review flag and keeps its citation. */
  keepFact(campaignId: string, factId: string): Promise<StateFactDto> {
    return this.send(
      this.http.post<unknown>(`${factUrl(campaignId, factId)}/keep`, null),
      zKeepStateFactResponse.parse,
    );
  }

  /** Looks for the fact in its source's current version; when found, its citation moves there. */
  reciteFact(campaignId: string, factId: string): Promise<RecitedStateFactDto> {
    return this.send(
      this.http.post<unknown>(`${factUrl(campaignId, factId)}/recite`, null),
      zReciteStateFactResponse.parse,
    );
  }

  /** What each non-removed source can propose, with its run and pending proposals. */
  async sources(campaignId: string): Promise<StateSourceDto[]> {
    const result = await this.send(
      this.http.get<unknown>(`${stateUrl(campaignId)}/sources`),
      zListStateSourcesResponse.parse,
    );
    return result.sources;
  }

  /** Queues a proposal run of the source's published version. */
  propose(campaignId: string, sourceId: string): Promise<StateSourceDto> {
    return this.send(
      this.http.post<unknown>(
        `${stateUrl(campaignId)}/sources/${encodeURIComponent(sourceId)}/runs`,
        null,
      ),
      zRequestStateProposalRunResponse.parse,
    );
  }

  private async send<T>(request: Observable<unknown>, parse: (body: unknown) => T): Promise<T> {
    try {
      return parse(await firstValueFrom(request));
    } catch (error) {
      throw toStateApiError(error);
    }
  }
}

/** Root URL of a campaign's state. */
export function stateUrl(campaignId: string): string {
  return `${environment.apiBaseUrl}/api/campaigns/${encodeURIComponent(campaignId)}/state`;
}

function entityUrl(campaignId: string, entityId: string): string {
  return `${stateUrl(campaignId)}/entities/${encodeURIComponent(entityId)}`;
}

function factUrl(campaignId: string, factId: string): string {
  return `${stateUrl(campaignId)}/facts/${encodeURIComponent(factId)}`;
}

function proposalUrl(campaignId: string, proposalId: string): string {
  return `${stateUrl(campaignId)}/proposals/${encodeURIComponent(proposalId)}`;
}

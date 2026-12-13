import { httpResource, HttpResourceRef } from '@angular/common/http';
import { Signal } from '@angular/core';
import { SourceDto } from '../../../shared/api/generated/sources';
import { zListSourcesResponse } from '../../../shared/api/generated/sources/zod.gen';
import { sourcesUrl } from './source-commands.service';

/** Reads a campaign's non-removed sources once; no request while the id is undefined. */
export function injectSourceListQuery(
  campaignId: Signal<string | undefined>,
): HttpResourceRef<SourceDto[] | undefined> {
  return httpResource(
    () => {
      const id = campaignId();
      return id === undefined ? undefined : sourcesUrl(id);
    },
    { parse: zListSourcesResponse.parse },
  );
}

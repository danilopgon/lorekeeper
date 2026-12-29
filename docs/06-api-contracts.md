# 06 — API Contracts

## Conventions

- Base path: `/api`.
- Authentication: none for local development in the first slice. A campaign identifier is not an authentication credential. Internet exposure remains blocked until `07-data-security-and-rls.md` selects and verifies an access-control layer.
- Error format: RFC 7807 Problem Details with a stable `code` extension for expected client-handled failures.
- Dates and times: UTC ISO 8601 strings. The API serializes them with a numeric offset (`2026-11-03T12:26:57.321398+00:00`), not `Z`; clients accept both (decided 2026-11-11).
- Pagination/versioning/idempotency: no pagination, public API versioning or idempotency key is required for the first campaign slice. Add those only when a later slice needs them. Source import is not idempotent by key; the review step flags duplicate content instead (`03`).

## Source of truth and client generation

ASP.NET endpoint contracts generate OpenAPI. Block 01 uses a narrow handwritten Angular campaign adapter behind the feature boundary; Block 02 replaces it with generated contract artefacts and a contract-diff gate. Decisions recorded 2026-10-31:

| Concern | Decision |
| --- | --- |
| Document generation | `Microsoft.AspNetCore.OpenApi` (.NET 10 built-in) describes the API. `Microsoft.Extensions.ApiDescription.Server` writes the document at build time, so generation must not need a running database or secrets. |
| Document location | `services/api/openapi/v1.json`, committed. |
| Error schema | Campaign 4xx responses declare `application/problem+json` with `ProblemDetails`, which adds the optional `code` and `errors` extensions. They are optional because framework validation failures, such as malformed JSON, return a 400 without them; the frontend maps those to its recoverable state. |
| Runtime exposure | `/openapi/v1.json` and Swagger UI at `/swagger` (`Swashbuckle.AspNetCore.SwaggerUI`, reading that document) are mapped only when the environment is `Development`. No other environment serves either. |
| TypeScript generator | `@hey-api/openapi-ts` with the `@hey-api/typescript` and `zod` plugins only: types and Zod schemas, no SDK, client or framework plugin. Pinned to an exact version while it is 0.x. Date-time schemas accept numeric offsets because `DateTimeOffset` may serialize as `+00:00`. |
| Generated output | `apps/web/src/app/shared/api/generated/<tag>/`, one folder per OpenAPI tag of the `/api` routes (for example `campaigns/`), committed. `apps/web/openapi-ts.config.ts` derives the folders from the document, so a new module needs no config change. |
| Frontend use | Queries and commands consume the generated types and schemas as defined in [ADR-006](decisions/ADR-006-frontend-cqrs-data-access.md). |
| Contract-diff policy | The `Contract` CI job runs `pnpm run contract:check`, which rebuilds the API, regenerates the document and the TypeScript output, and fails if either differs from the committed files. Contract changes are therefore reviewed as diffs in the PR. |

- Never hand-edit generated files.
- Automated breaking-change detection (for example `oasdiff`) is not required while the API has a single same-origin consumer; add it with a public API version.
- Breaking changes require an explicit migration or versioning decision.

## Campaign DTOs

### `CampaignDto`

```json
{
  "id": "opaque-id",
  "name": "Ash Crown",
  "createdAt": "2026-09-15T12:00:00+00:00",
  "updatedAt": "2026-09-15T12:00:00+00:00"
}
```

### `CreateCampaignRequest`

```json
{
  "name": "Ash Crown"
}
```

Rules:

- `name` is required.
- The server trims `name` before validation and persistence.
- Trimmed `name` length is 1–120 characters.
- Trimmed `name` is unique case-insensitively across campaigns.
- Clients must treat `id`, `createdAt` and `updatedAt` as server-owned. Block 01 IDs are lowercase canonical UUID strings, while consumers must continue to treat them as opaque selectors.

## `GET /api/campaigns`

**Purpose:** List campaigns available in the personal installation for `/campaigns` selection.  
**Authorization:** Local personal installation only; block 08 adds Cloudflare Access token validation on every request (ADR-014). No account/tenant rule exists.

### Request

No body.

### Success response

```json
[
  {
    "id": "opaque-id",
    "name": "Ash Crown",
    "createdAt": "2026-09-15T12:00:00+00:00",
    "updatedAt": "2026-09-15T12:00:00+00:00"
  }
]
```

### Expected errors

| Status | Condition | Public code |
| ---: | --- | --- |
| 500 | Unexpected server failure | `unexpected_error` |

## `POST /api/campaigns`

**Purpose:** Create a campaign for the first workspace slice.  
**Authorization:** Local personal installation only; block 08 adds Cloudflare Access token validation on every request (ADR-014). No account/tenant rule exists.

### Request

```json
{
  "name": "Ash Crown"
}
```

### Success response

Status: `201 Created`

```json
{
  "id": "opaque-id",
  "name": "Ash Crown",
  "createdAt": "2026-09-15T12:00:00+00:00",
  "updatedAt": "2026-09-15T12:00:00+00:00"
}
```

### Expected errors

| Status | Condition | Public code |
| ---: | --- | --- |
| 400 | `name` is missing, empty after trimming or longer than 120 characters | `campaign_name_invalid` |
| 409 | Trimmed `name` duplicates an existing campaign name case-insensitively | `campaign_name_conflict` |
| 500 | Unexpected server failure | `unexpected_error` |

## `GET /api/campaigns/{campaignId}`

**Purpose:** Resolve the campaign named in `/campaigns/{campaignId}/chat` or `/campaigns/{campaignId}/sources`.  
**Authorization:** Local personal installation only; block 08 adds Cloudflare Access token validation on every request (ADR-014). No account/tenant rule exists.

### Request

No body.

### Success response

```json
{
  "id": "opaque-id",
  "name": "Ash Crown",
  "createdAt": "2026-09-15T12:00:00+00:00",
  "updatedAt": "2026-09-15T12:00:00+00:00"
}
```

### Expected errors

| Status | Condition | Public code |
| ---: | --- | --- |
| 400 | `campaignId` is malformed for the chosen identifier format | `campaign_id_invalid` |
| 404 | No campaign exists for `campaignId` | `campaign_not_found` |
| 500 | Unexpected server failure | `unexpected_error` |

## Explicitly absent

- No `DELETE /api/campaigns/{campaignId}` endpoint.
- No endpoints for a block before it specifies them.
- No implicit active-campaign endpoint; the active campaign is represented by the URL.

## Sources (block 04A)

Ingestion is job-based (ADR-009) and progress streams over SSE (ADR-010). Rules and invariants live in `03`. Every route below is under `/api/campaigns/{campaignId}/sources` and returns `campaign_id_invalid` (400) or `campaign_not_found` (404) like `GET /api/campaigns/{campaignId}`. A `sourceId` from another campaign is reported as `source_not_found`. If a removal commits between an update, edit or retry and the reading of its response, that request also answers `404 source_not_found`, although its change was saved before the removal.

### Limits

| Limit | Value |
| --- | --- |
| Accepted files | `.md`, `.markdown`, `.txt` (extension matched case-insensitively), UTF-8 with optional BOM |
| Text per file or paste | 1 MiB (1,048,576 bytes) once encoded as UTF-8 |
| Files per import request | 1–50 |
| Import request body | 52 MiB, set explicitly on that endpoint (above Kestrel's 30 MB default) |
| Content update request body | 2 MiB: one file or text of 1 MiB plus multipart overhead |
| Title | 1–120 characters after trimming |
| Hashes per content-match request | 1–50 |

### `SourceDto`

```json
{
  "id": "opaque-id",
  "campaignId": "opaque-id",
  "title": "Sesión 3",
  "origin": "file",
  "category": "session_notes",
  "knowledgeStatus": "occurred",
  "sessionNumber": 3,
  "availability": "available",
  "lastPublishedAt": "2026-11-11T10:00:00+00:00",
  "processing": {
    "state": "failed",
    "errorCode": "source_processing_failed",
    "attempts": 3
  },
  "semanticIndex": {
    "state": "ready",
    "errorCode": null,
    "attempts": 1
  },
  "createdAt": "2026-11-10T09:00:00+00:00",
  "updatedAt": "2026-11-11T10:05:00+00:00"
}
```

- `origin`: `file`, `paste` or `notion` (04B).
- `category`: `session_notes`, `preparation`, `characters_places`, `general_reference` or `null`.
- `knowledgeStatus`: `unknown`, `preparation`, `occurred` or `canon` (06).
- `sessionNumber` (06): 0–9999, or `null` when the source has no place in the play order (`03`). In requests, a JSON number or a numeric string such as `"3"` is accepted, as for every integer the API reads; any other value is a framework `400` without `code` on paste and edit and `source_metadata_invalid` on import.
- `availability`: `available` when a version is published, otherwise `unavailable`.
- `lastPublishedAt`: when the published version became available, or `null`.
- `processing`: the pending version's job (`queued`, `processing` or `failed`), or `null` when nothing is pending. `errorCode` is set only when `failed`: `source_processing_unavailable` (transient failures persisted after the automatic retries) or `source_processing_failed` (unexpected failure that is not retried). Content errors are rejected before a job exists, so they never appear here. A source can be `available` and have a failed `processing` at once: the old version stays usable after a failed update.
- `semanticIndex` (05B): the embedding job of the published version (`queued`, `processing`, `ready` or `failed`), or `null` when nothing is published. It never affects `availability` or lexical search. `errorCode` is set only when `failed`: `source_embedding_unavailable` (the AI provider stayed unavailable after the automatic retries) or `source_embedding_failed` (the provider rejected the request or returned an invalid response, or an unexpected failure; not retried automatically).

### `GET /sources`

Lists non-removed sources, newest first. `200` with `SourceDto[]`.

### `POST /sources/content-matches`

Answers which content hashes already exist in this campaign, for the import review. The browser computes each hash exactly as `03` defines `contentHash`. A hash matches any stored version (published or pending) of a non-removed source in this campaign; every matching source is listed, and hashes from other campaigns never match.

```json
{ "hashes": ["9f86d0…"] }
```

`200`:

```json
{ "matches": [{ "hash": "9f86d0…", "sourceId": "opaque-id", "title": "Sesión 3" }] }
```

Errors: `400 source_hashes_invalid` when the list is empty, longer than 50 or contains a value that is not 64 lowercase hex characters.

### `POST /sources/imports`

Imports a batch of files. `multipart/form-data` with:

- `files`: 1–50 file parts.
- `metadata`: one JSON part, an array with one entry per file in the same order: `{ "title": "…", "category": null, "knowledgeStatus": "unknown", "sessionNumber": null }`.

The server validates request shape first (ADR-011); a failure rejects the whole request with `400`. Each file is then validated independently, and a failing file becomes a `rejected` item instead of failing the request. Duplicate content is not rejected; the review warns about it.

`202 Accepted`:

```json
{
  "items": [
    { "index": 0, "fileName": "sesion-3.md", "outcome": "accepted", "source": { "…": "SourceDto" }, "errorCode": null },
    { "index": 1, "fileName": "mapa.pdf", "outcome": "rejected", "source": null, "errorCode": "source_file_type_unsupported" }
  ]
}
```

Request errors (`400`, nothing imported), checked in this order: `source_batch_empty`, `source_batch_too_large`, `source_metadata_invalid` (missing, not a JSON array of objects, a value of the wrong JSON type, or a count mismatch). A wrong string value such as an unknown category is a per-item error, not a request error. Body above 52 MiB: `413` with Problem Details and no `code`. Campaign errors come first, as on every Sources route.

Per-item `errorCode`, the first failing check in this order: `source_file_name_invalid` (a file name containing U+0000, which PostgreSQL cannot store), `source_file_type_unsupported`, `source_too_large` (more than 1 MiB of text plus an optional BOM; such a file is not read), `source_encoding_invalid`, `source_empty` (also a Markdown file with only frontmatter), `source_title_invalid`, `source_category_invalid`, `source_knowledge_status_invalid`, `source_session_number_invalid` (outside 0–9999). In a metadata entry, `category`, `knowledgeStatus` and `sessionNumber` may be omitted (`null`, `unknown` and proposed, `03`). All accepted items are saved in one transaction. An accepted item has `source: null` when that source was removed before the response was read.

### `POST /sources/pastes`

```json
{ "title": "Ideas para la sesión 4", "text": "…", "category": "preparation", "knowledgeStatus": "preparation", "sessionNumber": 4 }
```

`title` and `text` are required; `category`, `knowledgeStatus` and `sessionNumber` may be omitted (`null`, `unknown` and proposed from the title, `03`). `202` with `SourceDto`. Errors (`400`): `source_title_invalid`, `source_empty`, `source_too_large`, `source_encoding_invalid` (text containing U+0000, which PostgreSQL cannot store; a JSON lone-surrogate escape never reaches this check, because reading the body rejects it with a framework `400` without `code`), `source_category_invalid`, `source_knowledge_status_invalid`, `source_session_number_invalid`. Fields are checked in the order `title`, `category`, `knowledgeStatus`, `sessionNumber`, `text`; the response `code` is the first failing field's and `errors` lists every failing field.

### `PUT /sources/{sourceId}/content`

Explicit update. `multipart/form-data` with exactly one of a `file` part or a `text` field. The title is not changed. Either kind updates a source of either origin: `origin` never changes, and the version keeps a file name only when a file arrives (a Markdown file name enables heading-aware chunking, `03`).

- `202` with `SourceDto` when a new version is queued. A previously failed pending version is discarded.
- `200` with `SourceDto` when the content hash equals the published version's; nothing changes, and a failed pending version stays with its Reintentar action. A source with no published version always queues the new content, even when it equals the failed pending version.

Checks, in this order: campaign; `400 source_id_invalid`; `400 source_content_part_invalid` (not exactly one part: both `file` and `text`, neither, or a repeated `file` or `text`); `404 source_not_found` (also a removed source); content, with `source_file_name_invalid`, `source_file_type_unsupported`, `source_too_large`, `source_encoding_invalid` and `source_empty` as in `POST /sources/imports` for a file and as in `POST /sources/pastes` for text; `409 source_processing` (a version is `queued` or `processing`); then the identical-content `200`. Body above 2 MiB: `413` with Problem Details and no `code`.

### `PATCH /sources/{sourceId}`

Edits metadata without creating a version. Any subset of `title`, `category` (`null` clears it), `knowledgeStatus` and `sessionNumber` (`null` clears it); an absent field is left unchanged. `title` and `knowledgeStatus` cannot be `null`: an explicit `null` fails with that field's code.

`200` with `SourceDto`. An empty object, or values equal to the current ones, change nothing and leave `updatedAt` as it was. Errors: `400 source_id_invalid`; `400 source_title_invalid`, `source_category_invalid`, `source_knowledge_status_invalid`, `source_session_number_invalid`, checked in that order, with the first failing field's `code` and every failing field in `errors`; `404 source_not_found` (also a removed source).

### `POST /sources/{sourceId}/retry`

Manually retries what failed: the failed pending version if there is one, otherwise the failed embedding job of the published version (05B). The job is queued again and its attempt count restarts at 0, so it gets the automatic retries again (ADR-009). `202` with `SourceDto`. Errors: `400 source_id_invalid`, `404 source_not_found`, `409 source_retry_unavailable` (nothing has failed).

### `DELETE /sources/{sourceId}`

Removes the source (`03`: removal wins over processing). `204`. Errors: `400 source_id_invalid`, `404 source_not_found` (including already removed).

### `GET /sources/events`

`text/event-stream` for one campaign. The client loads `GET /sources` first and again after every reconnection; events are not replayed.

| Event | Data |
| --- | --- |
| `source-changed` | `SourceDto` |
| `source-removed` | `{ "id": "opaque-id", "campaignId": "opaque-id" }` |

A comment line (`: ping`) is sent every 15 seconds to keep idle connections open. The server closes the stream of a client that falls more than 256 events behind; the client reconnects and loads `GET /sources` again, as after any reconnection. Each `source-changed` carries the source's state when the event is written, so a burst of changes may arrive as fewer events; a source removed in the meantime arrives as `source-removed`.

### `GET /sources/search?q=…&limit=…` (05A)

Lexical search over the published versions of the campaign's non-removed sources (`05`, Lexical search). `q` is trimmed and must be 1–200 characters; `limit` is optional, 1–50, default 20.

`200`:

```json
{
  "results": [
    {
      "sourceId": "opaque-id",
      "sourceTitle": "Sesión 2",
      "chunkId": "opaque-id",
      "headingPath": ["Sesión 2", "El río"],
      "startLine": 3,
      "endLine": 9,
      "text": "Cruzan el río con Tomás el barquero…"
    }
  ]
}
```

Results are ordered by relevance. A link to a fragment carries `chunkId`; chunk ids change on every published version, so a client can tell that a source changed since the search. `startLine` and `endLine` are 1-based, inclusive and refer to the source's text as `GET /sources/{sourceId}/text` returns it. Errors, after the campaign checks and in this order: `400 source_search_query_invalid` (missing, blank or longer than 200 characters), `400 source_search_limit_invalid`.

### `GET /sources/{sourceId}/text` (05A)

The published text of one source, for inspecting a fragment in place.

`200`:

```json
{ "source": { "…": "SourceDto" }, "text": "# Sesión 2\n…", "chunks": [{ "id": "opaque-id", "headingPath": ["Sesión 2"], "startLine": 1, "endLine": 9 }] }
```

`text` is the published version's original text (frontmatter included, BOM removed); line numbers count `\n`-separated lines from 1. Errors: `400 source_id_invalid`, `404 source_not_found` (also a removed source), `409 source_unpublished` (no version has been published yet).

## Notion (block 04B)

Rules and invariants live in `03` (Notion). Every route below is under `/api/campaigns/{campaignId}/notion` and returns `campaign_id_invalid` (400) or `campaign_not_found` (404) like `GET /api/campaigns/{campaignId}`. Notion sources are listed, edited and removed through the Sources routes above; their progress streams on `GET /sources/events`.

### `NotionDto`

```json
{
  "tokenConfigured": true,
  "root": { "pageId": "uuid", "title": "Campaña", "url": "https://www.notion.so/…" },
  "sourceCount": 42,
  "lastRun": NotionSyncRunDto,
  "excluded": [{ "notionPageId": "uuid", "title": "Notas del faro" }]
}
```

- `tokenConfigured`: whether the installation has a Notion token (`09`). Its value is never returned.
- `root`: `null` until a root is configured. `title` is the title read at the last sync or configuration; `url` opens the page in Notion.
- `sourceCount`: the campaign's non-removed `notion` sources, for the root-change confirmation.
- `lastRun`: the latest run, or `null` before the first.
- `excluded`: the pages the operator removed while they stay under the root (US-06), with the title of their tombstone, ordered by title.

### `NotionSyncRunDto`

```json
{
  "id": "opaque-id",
  "state": "succeeded",
  "incomplete": false,
  "pagesFound": 120,
  "pagesRead": 120,
  "created": 3, "updated": 5, "unchanged": 109, "removed": 1, "excluded": 1, "empty": 2,
  "warnings": [{ "notionPageId": "uuid", "title": "Ciudad de Varn", "kind": "unsupported_blocks", "detail": { "image": 1, "equation": 1 } }],
  "errorCode": null,
  "attempts": 1,
  "startedAt": "2026-12-23T18:00:00+00:00",
  "finishedAt": "2026-12-23T18:01:10+00:00"
}
```

- `state`: `queued`, `reading`, `applying`, `succeeded` or `failed`. While `reading`, `pagesFound` grows as pages are found and `pagesRead` counts those read («Leyendo páginas: N de M», `12`); while `applying`, the counts grow as pages are written.
- `incomplete`: `true` when some page could not be read, so nothing was removed (`03`).
- `warnings[].kind`: `unsupported_blocks` (`detail` counts each block type), `too_large`, `became_empty` (the previous version stays), `source_processing` (a version was in progress; the next sync updates it), `unreadable` (a page under a container that could not be listed; its source is kept), `database_unreadable` (Notion does not return the database or its rows, as for a linked view; its rows are skipped and their sources kept), `synced_block_unreadable` (the original is not shared). `title` is the page's Notion title. `detail` is `null` except for `unsupported_blocks`.
- `errorCode`, set only when `failed`: `notion_unavailable` (Notion stayed unavailable after the retries), `notion_unauthorized` (Notion refused the token), `notion_root_not_accessible` (the root does not exist, is in the trash or is not shared with the integration), `notion_root_too_large` (more than 500 pages; nothing was applied) or `notion_sync_failed` (unexpected failure, not retried).

### `GET /notion`

`200` with `NotionDto`.

### `PUT /notion/root`

`{ "page": "https://www.notion.so/…", "confirm": false }`. `page` is a Notion link or page id: the id is the `p` query parameter of a peek link when there is one, otherwise the dashed UUID or 32 hexadecimal characters that end the link's last path segment (before `?` or `#`), compared case-insensitively. The server reads the root from Notion, saves it and queues a sync: `202` with `NotionDto`. Saving the same root again only queues a sync.

Checks, in this order: `503 notion_not_configured` (no token); `400 notion_root_invalid` (no page id in `page`); `409 notion_sync_in_progress`; `409 notion_root_change_unconfirmed` when another root is configured, the campaign has Notion sources and `confirm` is not `true` (the UI shows `sourceCount` and asks); then Notion: `409 notion_root_not_accessible` (also a page in the trash), `409 notion_root_not_page` (the id is a database), `503 notion_unauthorized`, `503 notion_unavailable`, or `503 notion_sync_failed` when Notion answers unexpectedly, as a run's `errorCode` says. `page` longer than 2000 characters is `400 notion_root_invalid` too. Nothing is saved until Notion has answered; the root and the queued run are then saved together, so a run queued in between, or a root saved by another request in between, makes it `409 notion_sync_in_progress` with nothing changed. `POST /notion/syncs` checks the same, so it never syncs a root that was just replaced.

### `POST /notion/syncs`

Queues a sync of the configured root. `202` with `NotionSyncRunDto`. Queuing a run, here or through `PUT /notion/root`, deletes the campaign's finished run, since only the latest is kept. Errors: `503 notion_not_configured`; `409 notion_root_not_configured`; `409 notion_sync_in_progress` (a run is `queued`, `reading` or `applying`).

### `DELETE /notion/exclusions/{notionPageId}`

Includes an excluded page again: its `NotionPage` keeps its place in the tree but no longer names a source (`03`), so the next sync imports the page as a new source, while the removed source's tombstone stays. `notionPageId` is dashed or not. `204`. Errors: `400 notion_page_id_invalid`; `404 notion_exclusion_not_found` (the campaign has no excluded `NotionPage` for it, including a page that is linked but not excluded).

### Changes to the Sources contract

- `SourceDto.origin` also takes `notion`.
- `PUT /sources/{sourceId}/content` answers `409 source_content_from_notion` for a `notion` source, checked after `404 source_not_found` and before the content checks.
- `PATCH /sources/{sourceId}` on a `notion` source sets the `…Edited` flag of each of `title`, `knowledgeStatus` and `sessionNumber` whose value it changes (`03`).
- `DELETE /sources/{sourceId}` on a `notion` source excludes its page (`03`).
- `GET /sources/events` adds `notion-sync-changed` with `NotionSyncRunDto` whenever a run changes state or its counts move, and when a run is queued. The payload is the campaign's latest run when the event is written, so a burst of changes is sent as fewer events, never as stale ones. A client ignores event names it does not know, and loads `GET /notion` on reconnection, as it loads `GET /sources`. Sources created, updated and removed by a run arrive as the usual `source-changed` and `source-removed`.

## Chat (block 06)

Decided on 2026-12-12 (#69, slice 2). Routes live under `/api/campaigns/{campaignId}/chat`. Every route checks the campaign first (`400 campaign_id_invalid`, `404 campaign_not_found`). After that, `400 chat_thread_id_invalid` and `404 chat_thread_not_found` cover a malformed id and a thread of another campaign.

### DTOs

`ChatThreadSummaryDto`:

```json
{ "id": "opaque-id", "campaignId": "opaque-id", "title": "¿Quién es Mirela?", "createdAt": "…", "lastActivityAt": "…" }
```

`title` is `null` for a thread with no question yet.

`ChatThreadDto` is the summary plus `"turns": [ChatTurnDto]`, ordered by `ordinal`.

`ChatTurnDto`:

```json
{
  "id": "opaque-id",
  "ordinal": 1,
  "question": "¿Está vivo Tomás?",
  "state": "completed",
  "answer": "Tomás murió en el cruce del río [1]. La preparación planeaba que sobreviviera, pero no se ha jugado [2].",
  "grounding": "cited",
  "contradiction": [],
  "citations": [{ "…": "ChatCitationDto" }],
  "errorCode": null,
  "createdAt": "…",
  "completedAt": "…"
}
```

- `answer` is `null` while nothing has streamed and when the turn failed. A failed turn's partial text is never returned.
- `grounding` is `null` until the turn completes.
- `contradiction` lists the distinct citation numbers that count in the sentences that mark a contradiction (`03`, `05`). It is `[]` while streaming (so in `turn-started`), for a failed turn, for a limitation and when the answer marks none; `turn-completed` carries the final list. Turns stored before slice 6a read as `[]`.

`ChatCitationDto`:

```json
{
  "id": "opaque-id",
  "number": 1,
  "role": "cited",
  "sourceId": "opaque-id",
  "sourceTitle": "Sesión 2",
  "knowledgeStatus": "occurred",
  "sessionNumber": 2,
  "headingPath": ["Sesión 2: el río"],
  "startLine": 3,
  "endLine": 7,
  "text": "Cruzan el río con Tomás el barquero…",
  "fact": null
}
```

- `number` is `null` for a `closest` fragment.
- `fact` is `null` for a fragment of the notes. When the answer cites an accepted fact (US-08.6, from slice 5 of 06B) it is `{ "factId", "entity", "key", "value", "edited" }` as it was then, and the rest is the fact's own citation (`03`). `factId` may no longer exist.
- `knowledgeStatus` and `sessionNumber` are the source's values when the answer was given (`03`).

### Threads

- `GET /chat/threads`: `200` with `{ "threads": [ChatThreadSummaryDto] }`, newest activity first.
- `POST /chat/threads`: no body. `201` with `ChatThreadDto` and an empty `turns` list. The UI creates the thread when the operator sends the first question. If that question is then rejected before a turn starts, the thread stays empty; the list shows it as «Nueva conversación» and for the next new conversation the UI reuses an empty thread that holds no unsent draft in this browser tab (US-04.10), and creates one only when there is none.
- `GET /chat/threads/{threadId}`: `200` with `ChatThreadDto`.
- `PATCH /chat/threads/{threadId}` with `{ "title": "…" }`: `200` with `ChatThreadSummaryDto`. Error: `400 chat_thread_title_invalid` (blank, longer than 120 characters or containing U+0000).
- `DELETE /chat/threads/{threadId}`: `204`. The thread, its turns and its citations are deleted.

### `POST /chat/threads/{threadId}/turns`

Request: `{ "question": "…" }`. It responds with `200` and `text/event-stream`, which Angular reads with `fetch` (ADR-010).

Errors before the stream starts, after the thread checks:

- `400 chat_question_invalid`: blank, longer than 1,000 characters or containing U+0000.
- `409 chat_turn_in_progress`: the thread already has a `streaming` turn.

Events:

| Event | Data |
| --- | --- |
| `turn-started` | `{ "campaignId", "threadId", "turn": ChatTurnDto }`, with state `streaming` and no answer |
| `answer-delta` | `{ "campaignId", "threadId", "turnId", "text": "…" }`: the next part of the answer, markers already renumbered |
| `citation` | `{ "campaignId", "threadId", "turnId", "citation": ChatCitationDto }`: sent before the first `answer-delta` that contains its number, and for closest fragments before `turn-completed` |
| `turn-completed` | `{ "campaignId", "threadId", "turn": ChatTurnDto }` in its final state |
| `turn-failed` | `{ "campaignId", "threadId", "turnId", "errorCode": "…" }` |

- **Stream contents:**
  - Exactly one of `turn-completed` or `turn-failed` ends the stream.
  - The server streams whole sentences: it holds back each sentence until it ends (`05`), together with any markers written after its full stop, so it can drop an uncited sentence and renumber markers before sending. An `answer-delta` therefore never ends inside a sentence or a marker.
  - A comment line (`: ping`) is sent every 15 seconds.
- **Client rules:**
  - The client discards events whose `campaignId` or `threadId` differ from what it shows.
  - It closes the request when the operator switches thread or campaign. The turn keeps running on the server.
  - After any interruption, or when it shows a thread again, it loads `GET /chat/threads/{threadId}`. A turn still `streaming` there is shown as in progress, and the client loads the thread again every 2 seconds until the turn completes or fails.
- **Failure codes:**
  - `ai_provider_unavailable`, `ai_provider_rejected`, `ai_provider_invalid_response`, `ai_response_truncated` (`05`). A turn that runs past `Chat:TurnTimeout` fails as `ai_provider_unavailable` (`05`).
  - `chat_turn_interrupted`: the turn stopped before it finished. The API stopped or restarted while it was streaming (the stored turn fails at the next start), the thread was deleted while it streamed, or the server failed unexpectedly.
- **Deleting a thread while it streams:** the delete succeeds. The open stream ends with `turn-failed` and `chat_turn_interrupted`, and nothing more of the turn is stored.
- **Server:** the request only starts the turn; a background runner finishes it whether or not the client still reads. The turn's events are buffered for its own request; a second request never receives them.
- **Retrieval failure:** if the question cannot be embedded, the turn fails with the provider's `ai_*` code (`05`, Fusion).

### `POST /chat/threads/{threadId}/turns/{turnId}/retry`

Retries the last turn when it failed. Same response and events as asking. Errors:

- `400 chat_turn_id_invalid`.
- `404 chat_turn_not_found`.
- `409 chat_retry_unavailable`: the turn is not the last one, or it has not failed.
- `409 chat_turn_in_progress`.

### `GET /chat/citations/{citationId}`

`200`:

```json
{
  "citation": { "…": "ChatCitationDto" },
  "sourceState": "updated",
  "current": { "sourceId": "opaque-id", "chunkId": "opaque-id", "startLine": 4, "endLine": 9 }
}
```

- `sourceState` is `available`, `updated` or `removed` (`03`).
- `current` is the chunk of the published version to link to:
  - for `available`, the cited chunk;
  - for `updated`, the first chunk with the same heading path, or the first chunk of the text when none has it (`03`);
  - for `removed`, always `null`.
- `citation` is the kept snapshot, unchanged whatever happened to the source.
- Errors: `400 chat_citation_id_invalid`; `404 chat_citation_not_found`, also for a citation of another campaign or of a failed turn, which shows no citations.

## State (block 06B)

Decided on 2026-12-14 (#90). Routes live under `/api/campaigns/{campaignId}/state` and check the campaign first (`400 campaign_id_invalid`, `404 campaign_not_found`); then a malformed id is `400 state_entity_id_invalid`, `state_fact_id_invalid` or `state_proposal_id_invalid`, and one of another campaign is `404 state_entity_not_found`, `state_fact_not_found` or `state_proposal_not_found`. Rules live in `03`.

### DTOs

`StateCitationDto`: `sourceId`, `sourceTitle`, `headingPath`, `startLine`, `endLine`, `text`, and `sourceState`: `available`, `updated` or `removed`, resolved like a Chat citation (`03`).

`StateFactDto`:

```json
{
  "id": "opaque-id",
  "key": "ubicación",
  "value": "Puerto Gris",
  "sessionNumber": 5,
  "knowledgeStatus": "occurred",
  "current": true,
  "edited": false,
  "review": null,
  "citation": { "…": "StateCitationDto" },
  "acceptedAt": "…"
}
```

`current` is `false` for a fact superseded by a later one with the same key. `review` is `null`, `source_updated` or `source_removed`, derived when read (`03`).

`StateEntityDto`: `id`, `kind`, `name`, `aliases`, `facts` (`StateFactDto[]`, current facts first by key, then superseded ones by session descending), `createdAt`, `updatedAt`.

`StateProposalDto`:

```json
{
  "id": "opaque-id",
  "entityName": "La posadera",
  "kind": "npc",
  "key": "ubicación",
  "value": "Puerto Gris",
  "matchedEntity": { "id": "opaque-id", "name": "Mirela Vos" },
  "previousValue": "Posada del Cuervo",
  "sessionNumber": 5,
  "knowledgeStatus": "occurred",
  "citation": { "…": "StateCitationDto" },
  "createdAt": "…"
}
```

`matchedEntity` is resolved when read (`03`) and is `null` when no entity matches; `previousValue` is the matched entity's current value for that key, or `null`.

### Entities and facts

In a `PATCH` an absent or `null` field stays as it is, and values equal to the current ones change nothing; `aliases` replaces the whole list, so an empty array clears it. Several invalid fields are reported together, as in Sources: the first one's `code`, and every one in `errors`.

- `GET /state/entities`: `200` with `{ "entities": [StateEntityDto] }`, ordered by kind, then name.
- `GET /state/entities/{entityId}`: `200` with `StateEntityDto`.
- `PATCH /state/entities/{entityId}` with any of `name`, `aliases`, `kind`: `200` with `StateEntityDto`. Errors (`400`): `state_entity_name_invalid`, `state_entity_alias_invalid`, `state_entity_kind_invalid`; `409 state_entity_name_conflict` when a name or alias would equal another entity's in match form.
- `DELETE /state/entities/{entityId}`: `204`, with its facts.
- `PATCH /state/facts/{factId}` with any of `key`, `value`: `200` with `StateFactDto`, now `edited`. Errors (`400`): `state_fact_key_invalid`, `state_fact_value_invalid`.
- `DELETE /state/facts/{factId}`: `204`.
- `POST /state/facts/{factId}/keep`: stores the published version as kept, or for a removed source marks the removal as kept, which clears `review` (`03`); `200` with `StateFactDto` and `review: null`. Error: `409 state_fact_not_flagged`.
- `POST /state/facts/{factId}/recite`: `200` with `{ "fact": StateFactDto, "found": true }`; `found` is `false` when no fragment of the current version states it, and the fact stays flagged; it is also `false` when the fact or its source changed while the model was reading. Errors: `409 state_fact_not_updated` (its `review` is not `source_updated`); `409 state_source_too_large` (the current version is over 200 KB); `503` with `ai_provider_unavailable`, `ai_provider_rejected`, `ai_provider_invalid_response` or `ai_response_truncated` (`05`), the status ADR-012 gives every unavailable error.

### Proposals

- `GET /state/proposals`: `200` with `{ "proposals": [StateProposalDto] }`, the pending ones, ordered by session, then source, then fragment.
- `POST /state/proposals/{proposalId}/accept` with `{ "entity": { "id": "…" } | { "name": "…", "kind": "npc" }, "key": "…", "value": "…" }`: `200` with `StateEntityDto`. `key` and `value` may be omitted to take the proposal's; a fact whose key or value differs from it is `edited`. Errors: `409 state_proposal_decided` (not pending), `409 state_proposal_stale` (`03`), `400` field codes as above (`errors` names `entity.id`, `entity.name`, `entity.kind`, `key` and `value`), `400 state_entity_id_invalid`, `404 state_entity_not_found`, `409 state_entity_name_conflict`.
- `POST /state/proposals/{proposalId}/reject`: `204`. Errors: `409 state_proposal_decided`, `409 state_proposal_stale`.

### Proposal runs by source

- `GET /state/sources`: `200` with `{ "sources": [StateSourceDto] }`, one per non-removed source of the campaign. The Sources page joins it to its list by `sourceId`.
- `POST /state/sources/{sourceId}/runs`: the on-demand action (US-08); creates the run of the published version, or requeues it once finished. `202` with `StateSourceDto`. Errors: `400 source_id_invalid`; `404 source_not_found` (also a removed source); `409 state_source_not_proposable` when the source is not occurred or canon, has no session number or has no published version; `409 state_source_too_large` when its published text is over 200 KB (`03`); `409 state_run_in_progress` while its run is queued or processing.

`StateSourceDto`:

```json
{ "sourceId": "opaque-id", "proposable": "yes", "publishedBytes": 80412, "estimatedNeurons": 1950, "run": { "state": "failed", "errorCode": "state_proposals_unavailable", "attempts": 3 }, "pending": 3 }
```

- `proposable`: `yes`, `no_session` (occurred or canon without a session number, which Sources explains, US-08), `too_large` (over 200 KB, which Sources explains), `not_published` or `no` (another status).
- `publishedBytes` is the published text's UTF-8 size and `estimatedNeurons` the approximate cost of a run (`05`, Cost), both `null` without a published version; Sources shows the cost beside the action for a source over 50 KB.
- `run`: the published version's run, or `null` when none exists. `errorCode` is set only when `failed`: `state_proposals_unavailable` (the provider stayed unavailable after the retries, including an exhausted allowance) or `state_proposals_failed` (rejected request, invalid reply or unexpected failure; not retried automatically).
- `pending`: the source's pending, non-stale proposals.

### `GET /state/events`

A server-sent event stream like `GET /sources/events` (ADR-010): `state-changed` with `{ "campaignId": "…", "sourceId": "…" | null }` whenever a run changes state or proposals, entities or facts change. Clients reload what they show; a subscriber that falls behind is disconnected so it reloads, as in Sources. Review flags and stale proposals are derived from sources (`03`), so the Estado page also subscribes to `GET /sources/events` and reloads on `source-changed` and `source-removed`. An edit that changes nothing may also send the event.

## External integrations

Document provider contract, timeout, retry, mapping and fallback. Provider responses are not domain models. Block 04A calls no external provider. The AI provider policy for block 03 is in `05`.

### Notion (04B)

The Notion adapter lives in Infrastructure behind a Sources-owned port; Notion responses are parsed into the adapter's own types and never reach the domain.

- **Version:** every request sends `Notion-Version: 2026-12-01`, pinned in code; a newer version is adopted by changing the code and re-running the spike's checks below.
- **Auth:** `Authorization: Bearer` with the installation token (`09`, `07`). The integration is internal and has only «Read content»: no insert, update, comments or user information.
- **Endpoints:** `GET /v1/pages/{id}` (title, properties, `in_trash`), and `GET /v1/pages/{id}/properties/{propertyId}`, paginated, for a property returned with `has_more` (a relation past 25 references, a text or the title past 25 mentions), with the property id as Notion returns it, already percent-encoded; `GET /v1/blocks/{id}/children?page_size=100`, paginated, recursively for blocks with `has_children` except `child_page` and `child_database`; `GET /v1/databases/{id}` for a `child_database` block, whose id is the database id, and, for each of its data sources, `GET /v1/data_sources/{id}` for its schema and `POST /v1/data_sources/{id}/query` with `{ "page_size": 100, "result_type": "page" }`, paginated. On `2026-12-01` a query returns only the title unless `filter_properties` names each property, so the query names the title and every property type Lorekeeper writes (`03`), by name. A query whose `request_status` is `incomplete` (Notion's result limit) counts as Notion unavailable, so the run removes nothing.
- **Rate and retries:** at most 3 requests per second for the installation. A `429` waits for its `Retry-After`; a `429`, a `5xx`, a timeout or a network failure, including a body cut short, is retried up to `Notion__MaxRetries` times with growing delay, and then counts as `notion_unavailable`. Each request has `Notion__Timeout`.
- **Mapping:** `401` → `notion_unauthorized`; `400`, `403` or `404` on the root → `notion_root_not_accessible`. On `GET /databases/{id}` for a `child_database`, or on its data sources' schema or query, `400`, `403` or `404` → `database_unreadable`, as is a database returned without data sources (a linked view); a synced copy listed without children, or whose children answer `403` or `404`, → `synced_block_unreadable`: warnings that skip that part without making the run incomplete. `400`, `403` or `404` listing any other page or database → its pages are `unreadable` and kept (`03`), since keeping them is the safe side. Other `4xx` → `notion_sync_failed`. A response that does not parse is `notion_sync_failed`.
- **Cost:** the spike's pages took 1 request for a page without nested blocks, 2 with one level of children and 8 for a page using every block type, plus 1 for its properties. A 500-page root at about 4 requests a page reads in roughly 11 minutes, so the run renews its lease between pages (`09`).

#### Spike (2026-12-23)

On a synthetic workspace seeded through a separate write integration that is never connected to real pages (`09`):

| Question | Block API | `GET /pages/{id}/markdown` |
| --- | --- | --- |
| Same text on two reads | Yes, once each file's `url` and `expiry_time` are left out; they change on every read | Yes, once signed file URLs are left out |
| Faithful text | Mentions keep their text; tables, columns and toggles are typed blocks | A person mention is dropped; `link_to_page` becomes `<unknown>`; it adds HTML (`<b>`, `<p>`) and tags (`<callout>`, `<toggle>`, `<columns>`, `<synced-block>`, `<page>`) that would reach chunks and citations |
| Properties | `GET /pages/{id}`; database queries return only the title unless asked for each property (found in slice 2) | Not included; needs `GET /pages/{id}` too |
| Requests per page | 1 per block level, plus properties | 1, plus properties |
| Large page | 400 blocks (about 720 KiB) in 5 requests | Returned whole, not truncated |
| Trash | A trashed page is absent from its parent's listing and from database queries; `GET /pages/{id}` still answers `200` with `in_trash: true` | Same pages |
| Databases | `child_database` → `GET /databases/{id}` → `data_sources[]` → query | Shown as a tag |
| Synced block | The copy's children return the original's current text; editing the original does not change the copy's page `last_edited_time` | Same text |
| People | Only with the user-information capability, which the integration does not have (maintainer, 2026-12-23) | Dropped |

Decision: Lorekeeper renders the block API itself (`03`, Rendering). The Markdown endpoint is not used.

Checked by hand on 2026-12-29 (slice 2), because the API cannot create them: a page under the test root with a linked view of a database outside it and a synced copy of a paragraph outside it, neither shared with the integration. The linked view is a `child_database` block, and `GET /databases/{id}` with its id answers `200` with an empty `data_sources`, not an error. The copy is a `synced_block` with `synced_from` set and `has_children: false`; listing its children answers `200` with no results, and `GET /blocks/{id}` of the original answers `404`. So the adapter reads both from the shape, not from an error code: a database with no data sources gives `database_unreadable` and, since a database that stops being shared may answer the same way, is an unreadable container whose rows' sources are kept; a copy without children gives `synced_block_unreadable`, which a copy whose shared original was emptied also gets. Both are warnings that never block removal elsewhere (`03`).

## Campaign contract requirements

Campaign-dependent requests carry an explicit `campaignId` in the agreed route or request contract. No implicit campaign fallback. Validate that nested source/document IDs belong to that campaign for reads and writes. A campaign identifier is not an authentication credential.

Block 02 automates contract generation; it does not postpone contract design. Ingestion is job-based (ADR-009). Chat streams over SSE (ADR-010); its event schema is specified before block 06.

## Initial workspace/ingestion approach

The Sources contract above covers import review, validation, per-document progress, errors, retry, update and removal. Before 06, specify conversation scope and source-fragment/version resolution. The [UX approach](12-workspace-and-ingestion-ux.md) defines behaviour.

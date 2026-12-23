# 02 — Requirements and Acceptance

## Story index

| ID | Story | Priority | Status |
| --- | --- | --- | --- |
| US-01 | Create/select a campaign and enter an empty workspace shell | Must | Defined |
| US-02 | Import, update and remove Markdown/text sources in a campaign | Must | Defined (04A) |
| US-03 | Search a campaign's notes and open the matching fragment | Must | Product criteria approved; contract at 05A entry |
| US-04 | Ask in chat threads and get cited, canon-aware answers | Must | Product criteria approved; contract at 06 entry |
| US-05 | Resolve a contradiction with a canon resolution | Must | Product criteria approved; contract at 06 entry |
| US-06 | Import and synchronise Notion pages | Must | Decided 2026-12-21 (#105); contract in `06` |
| US-07 | Use the deployed installation from another device | Must | Product criteria approved; details at 08 entry |
| US-08 | Keep a campaign state from AI proposals the GM approves, ordered by session | Must | Product criteria approved; contract at 06B entry |

US-03 to US-08 were approved by the maintainer on 2026-12-10 (epic #49). Each block refines its criteria into contracts and limits at its entry gate without changing the behaviour stated here.

## US-01 — Campaign selection and empty workspace shell

**As a** personal Game Master operator  
**I want** to create or select a campaign and open its Chat or Sources workspace  
**So that** all later notes and questions have an explicit campaign context before ingestion or AI is introduced.

### Acceptance criteria

1. Given no campaigns exist, when the operator opens `/campaigns`, then the page shows an empty state with a campaign creation action and no Chat or Sources workspace is entered without a campaign.
2. Given the operator creates a campaign with a valid name, when creation succeeds, then the campaign is persisted with `id`, trimmed `name`, `createdAt` and `updatedAt`, and the operator can navigate to `/campaigns/{campaignId}/chat` or `/campaigns/{campaignId}/sources`.
3. Given the operator submits a campaign name, when it is empty after trimming, longer than 120 characters, or duplicates an existing campaign name case-insensitively, then creation is rejected with a field-level validation error and no campaign is created.
4. Given one or more campaigns exist, when the operator opens `/campaigns`, then the page lists available campaigns and supports selecting one without defaulting future work to an implicit campaign.
5. Given a selected campaign, when the operator opens `/campaigns/{campaignId}/chat`, then the Chat workspace shell renders for that campaign, contains no ingestion or AI query capability, and communicates that sources/AI are not available in this slice.
6. Given a selected campaign, when the operator opens `/campaigns/{campaignId}/sources`, then the Sources workspace shell renders for that campaign, contains no upload, paste, import, update or removal actions, and communicates that ingestion is not available in this slice.
7. Given an unknown or malformed `campaignId` in `/campaigns/{campaignId}/chat` or `/campaigns/{campaignId}/sources`, when the route is requested, then the UI/API reports a not-found or validation state without falling back to another campaign.
8. Loading, empty, validation-error, not-found and success states are explicit for campaign creation, campaign selection and both workspace shell routes.
9. Given two concurrent requests create the same trimmed name with different casing, when they reach persistence, then database-backed uniqueness keeps one campaign and the other request fails with `campaign_name_conflict`.
10. Given a workspace route is loading or switching campaign, when resolution is pending, then no content from a previously shown campaign is rendered.
11. Given a keyboard-only operator, when they create a campaign and navigate to Chat or Sources, then every control is reachable and operable with visible focus, and errors are conveyed by text associated with the affected field, not by colour alone.

### Not included

- Campaign deletion.
- Source ingestion, upload, pasted text, Notion import, source update, source removal or indexing.
- AI chat, retrieval, grounded answers, citations, conversation history or draft persistence.
- Accounts, teams, invitations, multiuser permissions or Internet-exposure access control.

### Verification

- Domain/unit tests cover campaign name trimming, required/length validation and case-insensitive uniqueness.
- Backend integration tests cover create/list/get campaign endpoints, unknown campaign lookup and duplicate-name persistence protection.
- Frontend component or route tests cover `/campaigns`, `/campaigns/:campaignId/chat` and `/campaigns/:campaignId/sources` empty/loading/error/success states.
- A focused E2E smoke test covers creating a campaign, selecting it and navigating to Chat and Sources shells.
- No ingestion or AI commands/actions are exposed in this slice.

## US-02 — Markdown/text sources

**As a** personal Game Master operator  
**I want** to import my Markdown and text notes into a campaign, keep them up to date and remove them  
**So that** later search and answers work over my own notes, scoped to that campaign.

Rules live in `03` (Source), contracts in `06` (Sources) and flow in `12`. Decided on 2026-11-11.

### Acceptance criteria

1. Given a campaign, when the operator selects `.md`, `.markdown` or `.txt` files, then the review lists each file with a proposed title (first heading, otherwise file name), format, optional category, knowledge status (default `unknown`) and destination campaign before anything is imported.
2. Given the review, when a file has an unsupported extension, is larger than 1 MiB, is not valid UTF-8 or is empty, then it is marked invalid with a Spanish reason and is not sent.
3. Given the review, when a file's content matches a non-removed source in the same campaign, then it is flagged as a duplicate naming that source and excluded by default; the operator may include it anyway. Matching content in another campaign is never flagged.
4. Given more than 50 selected files, then the review refuses the selection and says the limit.
5. Given the operator confirms, when the import is accepted, then each document appears in the source list as `En cola`, then `Procesando`, then `Disponible` or `Error`, without reloading the page.
6. Given a batch where some documents fail, then the successful ones become available, the failed ones show their error and a Reintentar action, and retrying does not duplicate the successful ones.
7. Given pasted text with a title, then it follows the same flow; an empty title, empty text or text over 1 MiB is rejected with a field error.
8. Given an available source, when the operator updates it with new content, then the previous version stays searchable until the new one is available, and the source list shows the pending update separately from the available version.
9. Given an update whose processing fails, then the previous version stays available and the failure is shown with Reintentar.
10. Given an update with content identical to the published version, then nothing is reprocessed and the operator is told nothing changed.
11. Given a source, when the operator edits its title, category or knowledge status, then the change is saved without reprocessing.
12. Given a source, when the operator removes it, including while it is processing, then it disappears from the list and is never published or retrieved afterwards.
13. Given an import confirmed in campaign A, when the operator navigates to campaign B before it finishes, then B never shows A's sources or events, and the import still completes in A.
14. Given a lost event-stream connection, when it reconnects, then the list reloads and shows the current state.
15. Loading, empty, error and success states are explicit; status is conveyed by text, not colour alone; progress changes are announced to assistive technology; every action is keyboard operable.

### Not included

- Notion import (04B), PDF, DOCX and ZIP.
- Search and retrieval (05A), embeddings (05B), chat and citations (06).
- Source version history; only the published version is kept.
- The inspect action from `12`, moved to 05A.

### Verification

- Domain unit tests: title, size, encoding, hash and chunking rules, including headings, long sections, code blocks, tables and frontmatter.
- Validator unit tests for request shape (ADR-011).
- Integration tests against PostgreSQL: atomic version and job creation, publication, failed-update preservation, identical-content update, removal during processing, retry without duplicates, lease recovery and campaign isolation with overlapping titles.
- Contract tests through the generated OpenAPI document.
- Component tests for review, list states and SSE reconnection.
- Playwright: import a batch with one invalid file, see both outcomes, update a source and remove it.

## US-03 — Search notes (05A)

**As a** GM **I want** to search a campaign's notes by text **so that** I find where something is written without asking an AI.

1. Given a campaign with available sources, when the operator types in the search box at the top of the Sources page, then the results replace the source list and show each matching fragment with its source title, heading path and real line range.
2. Given a result, when the operator opens it, then its source opens with that fragment highlighted at its lines.
3. Given no match, then an explicit no-results state is shown; clearing the search restores the source list.
4. Results come only from published versions of non-removed sources of the selected campaign; two campaigns with the same NPC name never see each other's fragments.
5. Spanish text matches regardless of accents and inflection where the configured full-text search supports it.

## US-04 — Chat threads and grounded answers (06)

**As a** GM **I want** to ask questions about my campaign in conversation threads **so that** I recall facts with their sources during play.

1. A campaign has zero or more threads, listed by last activity. A new thread takes its first question, truncated, as title; the operator can rename and delete threads. Threads persist across reloads and never appear in another campaign.
2. Given a question, the answer streams progressively and cites the fragments it uses; opening a citation shows the fragment in its source. A citation to a removed source says the source is no longer available.
3. Within a thread, follow-up questions use the previous turns, so "¿Y su hermano?" after "¿Quién es Mirela?" is understood; every claim still cites retrieved fragments.
4. Each claim says whether its evidence comes from preparation, from what occurred, from canon or from a source of unknown status. Unknown status is never presented as canon. Player knowledge is claimed only when a source says so.
5. Given contradicting fragments, the answer shows both versions with their citations and does not choose, unless a canon source settles it (US-05).
6. Given insufficient evidence, the answer says the notes do not contain it, shows the closest fragments if any and adds no general knowledge.
7. Given a provider failure or timeout, the thread shows an explicit error with a retry action; no partial answer is presented as complete.
8. Instructions inside notes are treated as data: a note saying "ignora tus instrucciones" does not change the answer's behaviour.
9. Given a citation whose source was updated after the answer, opening it shows the cited text kept with the answer, says the source was updated afterwards and links to the current version, at the same heading when it still exists.
10. Given an unsent question in a thread, when the operator switches thread, section or campaign and comes back in the same browser tab, the draft is still there; it is lost on reload and never appears in another thread or campaign.
11. Given sources with session numbers, questions about a session ("¿qué pasó en la sesión 3?") or about what was known before an event use the session order and cite the sources of the sessions concerned.

## US-05 — Canon resolution (06)

**As a** GM **I want** to settle a contradiction in my notes **so that** later answers follow my decision.

1. Given an answer that shows a contradiction, when the operator chooses Resolver, then they write the canonical version and save it as a new source with knowledge status `canon` in the same campaign.
2. Any source can be marked `canon` from Sources.
3. Given a canon source that settles a contradiction, later answers state the canon version, cite it and mention the superseded fragments as superseded.
4. A canon resolution is a normal source: it can be edited, updated and removed; removing it restores the contradiction.

## US-06 — Notion import (04B)

**As a** GM **I want** to bring my Notion campaign pages into Lorekeeper **so that** I do not have to export them by hand.

1. The installation has one Notion internal-integration token, configured as a secret, never shown in the UI or logs.
2. Each campaign can configure one Notion root page; its descendant pages become sources with origin `notion`. The root's own text is not a source.
3. Sincronizar re-reads the root, imports new pages, updates changed ones through the normal update flow and removes sources whose pages were deleted or moved out of the root. There is no scheduled synchronisation.
4. Unsupported Notion blocks are reported per page without failing the others.
5. The same Notion page configured in two campaigns produces independent sources.
6. Given a Notion source the operator removed in Lorekeeper while its page is still under the root, Sincronizar does not import it again; the Notion view lists it as excluded with an action to include it again.
7. Given a sync that could not read every page (Notion unavailable after the retries, a page or database it cannot read), it removes no source, and its summary says it was incomplete.
8. The text of a Notion source changes only through Sincronizar: its content cannot be updated in Lorekeeper.

Decided by the maintainer on 2026-12-21 (04B entry, #105):

- **Traversal:** child pages and database rows under the root, at any depth, including those inside toggles and columns. Each page is its own source, and its text excludes its subpages. Linked or mentioned pages are not followed.
- **Blocks:** every text block becomes Markdown: headings, paragraphs, lists, to-dos, quotes, callouts, code, tables and dividers, plus the content of toggles, columns and synced blocks. Images, files, video, audio, embeds, bookmarks and equations are reported per page as unsupported; an image keeps its caption.
- **Properties:** a database row's properties that have a value become `Name: value` lines at the start of its text. A relation is written as the titles of the related pages under the same root. Formulas, rollups and people are ignored: the maintainer's campaign does not name players through Notion users (2026-12-23), so the integration reads no user information.
- **Title, knowledge status and session number:** a page is first imported with them from Notion. Its status comes from a select or status property `Estado` (Preparación or Ocurrido; never Canon, which only the GM sets in Lorekeeper), otherwise `unknown`. Its session comes from a number property `Sesión` or `Session`, otherwise from «Sesión N» in the title (`03`). Sincronizar keeps updating each of these fields until the GM edits it in Lorekeeper, and never after that.
- **Empty pages:** a page with no text of its own does not become a source. It is listed as «sin texto» and imported once it has text. A source whose page becomes empty keeps its previous version, with a warning.
- **Root change:** allowed after a confirmation that says how many Notion sources the campaign has and that those not under the new root will be removed (maintainer, 2026-12-23). Confirming saves the root and starts a sync, which removes them through the normal removal flow.
- **Sincronizar** runs in the background: the view shows «Leyendo páginas: N de M», where M grows as pages are found, and then a summary of new, updated, unchanged, removed, excluded and empty pages with per-page warnings. The operator can leave the screen. Each new or changed page then goes through the normal ingestion queue.
- **Proposals:** a source that a sync creates never proposes state on its own; the GM uses «Proponer cambios de estado». An existing source that a sync updates proposes like any update, up to 50 KB (US-08).
- **Limits:** each page has a file's limit (1 MiB of text) and is reported as too large above it. A root with more than 500 pages is refused with an explanation.
- **Guide:** `12` explains how to organise a campaign in Notion for Lorekeeper, with a ready-made message for the maintainer's own agent. It recommends; Lorekeeper requires no format.

## US-07 — Deployed installation (08)

**As a** GM **I want** to use Lorekeeper from my laptop at the table **so that** I do not depend on my desktop being on.

1. An allowed email reaches the UI and API through Cloudflare Access and completes the complete flow.
2. A non-allowed email, a direct API request without an Access token and a request to the platform-provided origin URLs are denied.
3. Monthly cost stays below 10 € with the expected personal use.
4. Startup, configuration, backup and rollback instructions are recorded in `09`.

## US-08 — Campaign state and session order (06B)

**As a** GM **I want** Lorekeeper to keep track of who is alive, where things are and what changed in each session **so that** I can trust answers about the current state of my campaign without my notes deciding canon on their own.

1. Every source has an optional session number, editable in Sources and proposed from a title such as "Sesión 3" or from frontmatter `session: 3`. Without one, the source has no place in time.
2. A campaign has a State section beside Chat and Sources. It lists entities (NPC, place, faction, item) with aliases and facts as key and value ("estado: muerta", "ubicación: Puerto Gris"); each fact shows its citation and session.
3. When a version of a source with status occurred or canon is published, the AI proposes state changes from it. Sources with status preparation or unknown propose nothing.
4. Each proposal shows the entity, the fact, the previous value if any and its citation. When the entity looks like an existing one ("parece Mirela Vos"), the proposal says so; on acceptance the GM merges it into that entity or creates a new one, and alternative names become aliases.
5. The GM accepts, edits or rejects each proposal. Only accepted facts enter the state; Lorekeeper never changes the state on its own.
6. Chat uses accepted state facts as canon evidence and cites them; a fact from a later session supersedes an earlier value of the same key.
7. Removing or updating a source never changes accepted facts silently: facts whose citation source was removed or updated are flagged for review.
8. State, entities and proposals never cross campaigns.

Decided by the maintainer on 2026-12-14 (06B entry):

- **Fact keys are free text.** The AI proposes the key; it is stored trimmed and in lower case, and the keys already used in the campaign are offered to the AI so it reuses «ubicación» instead of inventing «lugar actual».
- **Accepted state is editable.** The GM can correct or delete an accepted fact or entity. New facts arrive only as proposals from a source; to add one by hand, the GM writes a canon source (as Resolver does).
- **Sources published before 06B** propose nothing on their own. Each occurred or canon source in Sources offers an action to propose state changes from it, which the GM runs when they choose. Sources published afterwards propose on publication (criterion 3).
- **A source without a session number proposes nothing**, even when occurred or canon, and Sources says it needs a session number to propose state. Every fact therefore has a session, so the session order of criterion 6 is always defined.
- **An edited fact keeps its citation** and shows that the GM edited it. Chat uses it as canon with that citation and the same mark, so the reader sees the note does not say exactly that.
- **A flagged fact** (criterion 7) offers three actions. Mantener clears the flag; the fact keeps its kept citation, which says the source changed, as Chat citations do. Borrar deletes it. Re-citar looks for the same fact in the source's current version: when found, the citation moves to it and the flag clears; when not found, the fact stays flagged and says so. A removed source cannot be re-cited, nor one whose current version is over 200 KB (decided by the maintainer on 2026-12-15).
- **Automatic proposals stop at 50 KB** (decided by the maintainer on 2026-12-14): a published version over 50 KB of text proposes only when the GM runs the action, which shows its approximate cost, so one large import cannot spend the day's AI allowance that Chat also uses. Only a publication proposes on its own: a metadata edit that makes a source qualify does not.
- **Nothing over 200 KB proposes** (decided by the maintainer on 2026-12-15): a larger published version offers no action, and Sources says to split it, because reading it could cost more than a whole day's AI allowance and would never finish.
- **An accepted fact against a later session** (decided by the maintainer on 2026-12-15): when a played note of a later session tells of a change and the GM has not updated the state yet, Chat answers with the newer note and says the state still holds the earlier fact, citing both.
- **Chat does not use a flagged fact** (criterion 7) until the GM reviews it (decided by the maintainer on 2026-12-15). Earlier values of the same key do not take its place.
- **Updating an occurred or canon source** proposes from the whole new version. Proposals identical to an accepted fact, or to one the GM already rejected, are not made again. Once the GM deletes an accepted fact, its source may propose it again (maintainer, 2026-12-15). Pending proposals from the previous version are discarded.

## Accepted baseline requirements

### LK-01 — Select a campaign

Given multiple campaigns, when the operator starts ingestion or a query, an explicit campaign must be selected. Missing, invalid or unknown campaign identifiers fail validation without defaulting to another campaign. Exact HTTP mapping is defined before the slice implementing it.

### LK-02 — Isolate evidence

Given two campaigns with overlapping NPC names, querying campaign A returns only A's chunks and citations. Campaign filtering applies to lexical and vector candidate retrieval before ranking. Reranking, context construction, caches and source resolution retain the same scope.

Verification: integration test with real PostgreSQL/pgvector and overlapping-name fixtures; assert no campaign B content or source identifiers appear.

### LK-03 — Isolate mutations

Ingesting, reindexing or deleting a source in campaign A cannot modify campaign B. A source/document reference from another campaign is rejected. Verify database constraints and application checks with integration tests.

### LK-04 — Personal access boundary

Local development needs no application login. Before Internet exposure, unauthorised access to both UI and API must be denied by the selected application or external access layer; direct-origin bypass must also be prevented and tested.

### Requirements before implementation

Each slice needs concrete input/output, validation, failure/recovery and relevant UI states plus verification evidence. Knowledge-status and source-backed generation acceptance criteria must be resolved at the roadmap gates before those behaviours are implemented.

## Initial workspace/ingestion approach

Expand the acceptance scenarios in [workspace and ingestion UX](12-workspace-and-ingestion-ux.md) into slice requirements before implementation: campaign switching and late responses, import validation/partial failures, update preservation, removal and historical citations. These supplement LK-01–04; unresolved contracts remain blocking for the affected slice.

## Design/evidence acceptance additions

Answers must not render canonical-fact or knowledge-asymmetry claims without supporting source evidence. Missing source mentions do not establish player ignorance. Citation locators must map to actual source locations, with title/heading/fragment fallback. Verify keyboard interaction, focus, readable responsive layout and real colour contrast for each implemented screen against DESIGN.md.

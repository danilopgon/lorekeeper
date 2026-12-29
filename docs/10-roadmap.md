# 10 — Implementation Roadmap

## Status and execution rule

`Not started` · `In progress` · `Blocked` · `Done`.

Apply the blocking Definition of Ready in `08-quality-strategy.md` before every block. Dependencies are necessary but not sufficient: resolve the entry decisions below in their owning documents. Record status and readiness evidence here; the work plan lives in the block's GitHub issue and verification evidence in each PR (see `conventions/documentation.md`). Unknowns on another block's path do not block independent ready work.

## Current focus

- **Done:** Definition, 00, 01, DS, 02, #18, 04A, 05A, 03, 05B, 06, 06B.
- **04A Sources (#41), done 2026-12-11.** Backend: pasted text through ingestion jobs (#43), file import (#46), source lifecycle (#47), the Sources lookup architecture test (#48), the `GET /sources/events` stream (#56; subscribers that fall behind are disconnected so the client reloads) and OpenTelemetry through Aspire `ServiceDefaults` (#58, job spans and metrics verified in the Aspire dashboard). Frontend: the Sources page with a live list over SSE, pasted text, metadata edit, content update, retry and removal (#61), and browser file review and batch import with duplicate flags (part 6). Exit evidence: component tests for review, list states and SSE reconnection; Playwright import, paste, update and removal flows with axe checks; initial synthetic eval fixtures in `tests/evals/`. It reuses the persistence pattern #18 set for Campaign (ADR-008) and the result and layout patterns of #44 (ADR-012).
- **05A Lexical search, done 2026-12-11.** Spanish full-text search with `unaccent` over chunk text as a stored generated column (no separate indexing stage), OR-combined words ranked by cover density, `GET /sources/search` and `GET /sources/{id}/text` (`06`); a search box on the Sources page whose results replace the page below it, kept in the URL, and a fragment view that marks the cited lines and says when a source changed since the search. Exit evidence: integration tests for accents and inflection, ranking, campaign isolation, removed sources and validation; the lexical eval runner over `tests/evals/` with its baseline in `tests/evals/baselines/lexical.json` (Recall@10 1.0, MRR 1.0 over 8 cases, no cross-campaign result), blocking in the Backend job; Playwright search → fragment → back flow with axe checks.
- **03 AI ports, done 2026-12-11.** Desktop preflight recorded on #49. `IEmbeddingGenerator` and `IChatModel` in `Common/Ai/` with one OpenAI-compatible adapter over `Microsoft.Extensions.AI`, `Ai__*` settings (`09`), the OpenAI client's retry policy as the only retry layer, boundary validation of vectors and replies, `Lorekeeper.Ai` telemetry without content, and an architecture test that keeps provider SDKs in Infrastructure. Exit evidence: adapter tests against a stub HTTP handler (retries, rejections, timeouts, invalid responses, cancellation, telemetry); one contract suite passed by the deterministic fakes and, locally, by Ollama with `bge-m3` and `qwen3:8b`; the development chat model chosen by `tests/evals/runs/03-chat-model-selection.json` and recorded in `05`; with Ollama 0.40 `qwen3:8b` and `bge-m3` share the GPU (about 7 s per warm embed-then-answer round).
- **05B vector retrieval, done 2026-12-11.** Decisions in `05` (Vector retrieval), `03`, `06` and `12`; the maintainer chose to keep sources available before their embeddings. Publishing queues an `embed` job on the ADR-009 queue; vectors live in `source_chunk_embeddings` (`vector(1024)`, HNSW cosine) tagged with their model; semantic search has the same campaign and published-version scope as lexical search and no endpoint yet; a failed embedding shows its own error and Reintentar while the source stays available. Exit evidence: vector baseline beside the lexical one on the same corpus (`tests/evals/baselines/vector.json`, Recall@10 1.0, MRR 0.875) on frozen `bge-m3` vectors so CI runs it; campaign isolation, model filtering, removal, update, outage and retry tested against PostgreSQL with pgvector; Ollama and Workers AI agree to a minimum cosine of 0.999969 (`tests/evals/runs/05b-embedding-agreement.json`).
- **06 Fusion and grounded answer (Chat), done 2026-12-14.** Work plan in #69. Slice 1 (#70): `canon` knowledge status and the optional session number on sources. Slice 2 (#71): answer format, context budget, thread and citation schema and the Chat contract, from the answer-format eval (`tests/evals/runs/06-answer-format.json`). Slice 3: fused retrieval (RRF over lexical, vector and named-session lists), the context builder and the fused and context-recall baselines; no reranker (`05`, Fusion), merged in #72. Slice 4, the Chat backend, ships in four parts (#69): 4a, the Chat module's threads, turns and citations tables and the thread endpoints, merged in #73; 4b, the streaming chat port and the answer-stream processor, merged in #74; 4c, asking and retrying turns over SSE through a background runner, with recovery at start and a turn timeout, merged in #75; 4d, the citation view with the source's current state, merged in #76. Slice 5, the Chat UI, ships in three parts (#69): 5a, the conversation list and reading a conversation, with rename and delete; 5b, asking with the streaming answer, drafts, retry and switching away mid-answer; 5c, opening a citation with its source's current state. 5a merged in #77 and 5b in #78; 5b reads the answer stream with `fetch`, keeps drafts in memory per campaign and thread, and reloads a thread every 2 seconds while one of its turns streams for another request. 5c checks a citation's source only when the operator opens it and links to its fragment in Sources, which then leads back to the conversation; merged in #79. Slice 6, canon and evaluation, ships in three parts (#69): 6a, contradiction marking with prompt `answer-v2` and Resolver (`05`, `12`); 6b, adversarial fixtures (prompt injection checked in every answer, cross-campaign leakage, contradictions) and the on-demand live-model eval; 6c, the production Workers AI chat model, chosen over repeated runs of that eval with the final prompt and recorded in `05`. 6a ships as the marking (#81: `answer-v2`, the status rule and the turn's `contradiction`) and the Resolver form in Chat (#82). 6b adds injection cases 014 and 015, supported-fact checks and repeated runs against Ollama or Workers AI; cross-campaign leakage stays in the deterministic layer (`05`, Grounded answers); merged in #83. While choosing the model, #85 fixed streamed replies cut at the output limit on Workers AI. 6c chooses `@cf/meta/llama-3.3-70b-instruct-fp8-fast` (36 / 45 over three runs; `05`, Production chat model). #87 records that a published version always has a chunk, which the citation view relies on (`03`). Exit evidence: fused and context-recall baselines beside the lexical and vector ones on the same corpus (`tests/evals/baselines/`, Recall@10 1.0 and MRR 1.0 for both, against vector MRR 0.8846), blocking in the Backend job; answer handling tested deterministically in CI (the answer-stream unit tests and the Chat endpoint tests with a scripted model) and the answer-format eval run live on demand, with no answer carrying an injected claim in any run (`tests/evals/runs/06-answer-format*.json`); campaign isolation of retrieval, threads and citations tested against PostgreSQL; Playwright flows for asking, opening a citation and Resolver with axe checks. Remaining risks, accepted for block 07: the production model's misses in cases 002, 011 and 014 and superseded fragments left out on canon questions (`05`, Production chat model); and no eval case yet checks an answer about what was known before an event (US-04.11), whose evidence order is covered by the session list and each fragment's `sesion` attribute (`05`, Fusion).
- **06B Campaign state (US-08), done 2026-12-21.** Work plan in #90. The maintainer's decisions are in `02` (US-08, #89 and #91). Slice 1: the proposal spike and the specification (`03` Campaign state, `05` State proposals, `06` State, `12`). Slice 1 merged in #92. Slice 2: the State module tables and its proposal runs (ADR-009 mechanism, own table), without endpoints or UI, so proposals are stored but not shown until slices 3 and 4; merged in #93. Slice 3, the State API, ships in three parts: 3a, proposing from Sources (`GET /state/sources`, on-demand runs up to 200 KB, `GET /state/events`), merged in #94; 3b, reviewing proposals and editing entities and facts, merged in #95, with deleted facts proposed again in #96; 3c, Re-citar, merged in #97. Slice 4, the UI, ships in three parts: 4a, the Estado section with its proposals, merged in #98; 4b, the Sources action, merged in #99; 4c, correcting entities and facts, merged in #100. Slice 5, Chat uses accepted facts (US-08.6), ships in three parts: 5a, the specification, the `answer-v3` prompt and its eval, merged in #101; 5b, the State query, fact citations and the contract, merged in #102; 5c, fact citations in Chat and Resolver, merged in #103. Exit evidence: the proposal eval (24 / 24 on the production model, `tests/evals/runs/06b-proposal-format-workers-ai.json`) and the Re-citar run (`06b-recite-workers-ai.json`); proposals only from occurred or canon sources, nothing in the state without acceptance, Re-citar and campaign isolation tested against PostgreSQL in the State integration tests; the fact eval at 29 / 30 over three runs, with no injected claim and no contradiction marked, against criteria fixed in #90 before the final runs (`06b-answer-facts-workers-ai.json`); fact citations, flagged facts left out, the current value only and campaign isolation tested against PostgreSQL (`ChatFactsTests`); an architecture test that keeps Sources and State from referencing Chat; Playwright flows for reviewing and correcting in Estado, proposing from Sources and opening a cited fact, with axe checks. Remaining risks, accepted for block 07: the fact prompt was developed over nine runs of the same ten synthetic cases, so its figures are optimistic, and the accepted run has known misses (004, 003; `05`, Accepted facts in Chat); the 15 cases of `answer-cases.yaml` with facts beside them and the Ollama development models are not measured; and proposal runs spend the free Workers AI allowance Chat shares, so automatic runs stop at 50 KB and none reads over 200 KB (`05`, State proposals).
- **04B Notion ingestion (US-06), in progress.** Work plan in #105. The maintainer's decisions are in `02` (US-06, 2026-12-21 and 2026-12-23). Slice 1: the spike on a synthetic workspace and the specification (`03` Notion, `06` Notion and External integrations, `12` Notion view and guide, `04`, `07`, `09`, ADR-009 amended for sync runs), merged in #107. Slice 2: the Notion adapter (port, client, traversal and rendering), tested against recorded synthetic responses and, on demand, against the synthetic workspace; merged in #108. Slice 3 ships in three parts (#105): 3a, the Notion tables and sync runs on the ADR-009 mechanism, whose reading stages each page and applies nothing; 3a merged in #109; 3b, applying staged pages to Sources, with State's first-version rule, merged in #110; 3c ships in two parts: 3c-1, the Sources contract changes for `notion` sources (origin, content refusal, edit flags, exclusion on removal), merged in #111; 3c-2, which makes syncs reachable, ships as 3c-2a, the four Notion endpoints, merged in #112, and 3c-2b, the `notion-sync-changed` event on the source stream, merged in #113. Slice 4 ships in two parts: 4a, Notion sources in the source list, merged in #114; 4b, the Notion view, which loads when first opened and follows runs on the source stream. Exit: a sync of the maintainer's real campaign on the maintainer's machine, recorded as counts only.
- **Execution order after that:** 05A → 03 → 05B → 06 → 06B → 04B → 07 → 08. 03 runs after 05A because the first useful version needs no AI.
- **First useful version target:** 05A — the operator can import Markdown/text notes into a campaign and search them with source-backed fragments, without an LLM.
- **MVP target:** every block through 08, approved on 2026-12-10 in epic #49; see [MVP exit criteria](#mvp-exit-criteria). Delivery follows [autonomous delivery](conventions/autonomous-delivery.md).

## Sequence

Block IDs are kept for traceability with issues and history; the order column is the execution order. Revised 2026-10-29 (see [revision notes](#revision-2026-10-29)).

| Order | Block | Outcome | Depends on | Required decisions before implementation | Exit evidence | Status |
| ---: | --- | --- | --- | --- | --- | --- |
| — | Definition | Product and scope | none | Personal multicampaign boundaries, first slice, non-goals and observable acceptance in PRODUCT, 00–03 | First slice passes Definition of Ready | Done |
| — | 00 | Skeleton and CI | Definition | Runtime/package versions, layout, E2E location, commands and CI tools in 04/08/09 | Scaffold builds; checks run; AGENTS commands updated | Done |
| — | 01 | Angular → .NET → PostgreSQL slice | 00 | Campaign schema/invariants, URL campaign selection, DTOs/errors, minimal UI states in 02/03/06/DESIGN | First flow and database isolation tests pass | Done |
| 1 | DS | Frontend design-system foundation (#8) | 01 | Approved in #8: self-hosted fonts and delivery (2026-10-01); Hallmark audit outcomes (2026-10-30); Spanish UI copy (ADR-005) | Fonts load locally; tokens generate Tailwind v4 utilities; current screens use shared primitives and states; Spanish UI with `lang="es"`; accessibility review recorded | Done |
| 1 | 02 | Generated OpenAPI contract | 01 | Recorded in 06 and ADR-006 (2026-10-31): build-time OpenAPI document, Development-only Swagger UI, hey-api types and Zod schemas, committed output and contract-diff policy; frontend query/command split | OpenAPI document and TypeScript output generated and committed; CI contract-diff gate fails on stale output; Swagger UI and `/openapi` absent outside Development; campaign feature uses `httpResource` queries and `CampaignCommands` with generated schemas | Done |
| 2 | #18 | Campaign persistence boundary | 01 | Recorded in ADR-008 (2026-11-11) | Campaign commands use `ICampaignRepository` and queries a read interface; Application references neither EF Core nor Npgsql; Campaign routes, payloads and error codes unchanged | Done |
| 3 | 04A | Sources: Markdown/text and pasted text | 01, 02, DS, #18 | Recorded on 2026-11-11 in 02 (US-02), 03, 06, 07, 12 and ADR-008 to ADR-011 | Supported inputs imported per campaign; partial failure, update, removal and campaign isolation verified against PostgreSQL; job queue and SSE verified; OpenTelemetry traces visible in the Aspire dashboard; initial eval fixtures committed | Done |
| 4 | 05A | Lexical source search (FTS) | 04A | FTS language/configuration, ranking and snippet/locator contract, whether indexing is a separate stage, removal versus in-flight query, the inspect action moved from 04A, initial eval corpus with expected sources. Placement decided: search box on the Sources page (US-03) | Campaign-scoped search returns fragments with real locators; lexical baseline (Recall@K/MRR) recorded; no cross-campaign leakage | Done |
| 5 | 03 | AI ports and deterministic fake | 01 | Recorded in 05 (2026-11-11) and ADR-013 (2026-12-10): `bge-m3` embeddings; development chat model chosen during compatibility verification | Fakes verify orchestration; Ollama adapter compatibility checked; models recorded in 05 | Done |
| 6 | 05B | Vector retrieval | 03, 05A | `vector(1024)` HNSW for `bge-m3` (ADR-013), candidate limits, Ollama/Workers AI embedding agreement; whether offline Python comparisons add value; pgvector in test and CI images | Vector baseline recorded beside the lexical one on the same corpus; no campaign leakage | Done |
| 7 | 06 | Fusion and grounded answer (Chat) | 05B | Product behaviour decided 2026-12-10 (US-04, US-05, `05`, `07`, ADR-013). Decided 2026-12-12 (#69): answer format, budgets, citation schema and resolution, SSE chat events, thread schema and drafts (`03`, `05`, `06`, `12`). Decided 2026-12-12: RRF settings and no reranker (`05`, Fusion). Decided 2026-12-14: production chat model by evaluation (`05`, Production chat model) | Answers trace to campaign evidence; comparison against baselines recorded | Done |
| 7b | 06B | Campaign state (US-08) | 06 | Decided 2026-12-14 (#90): entity, fact and proposal schema and the proposal runs (`03`, ADR-009 amended by the maintainer), prompt, output format, matching and batching (`05`), contract (`06`), Estado section (`12`), proposal eval cases (`tests/evals/`), how Chat uses accepted facts (`05`) | Proposals from occurred/canon sources only; nothing enters the state without acceptance; Chat cites accepted facts; isolation verified | Done (#90) |
| 8 | 04B | Notion ingestion | 04A | Token, root and manual sync decided 2026-12-10 (US-06, `07`). Decided 2026-12-21 and 2026-12-23 (#105): traversal, rendering, metadata, limits, sync runs and contract (`03`, `06`, `12`, ADR-009 amended), from the spike recorded in `06` | Notion uses the same canonical pipeline and source lifecycle; campaign isolation verified; a sync of the real campaign recorded as counts | In progress (#105) |
| 9 | 07 | Regression gates | 06 | Measured thresholds/tolerances, frozen versus live eval execution in 08; whether Langfuse or equivalent adds value beyond OpenTelemetry | Repeatable gates with documented baseline and cost/variance policy | Not started |
| 10 | 08 | Complete flow and deployment | 07 | Hosting decided in ADR-014 and budget in `09` (2026-12-10). Pending: hostnames, backups, limits, rollback, worker idle behaviour on Neon, cross-origin Access cookies and CORS for API calls and SSE between the two hostnames (spike first; a same-origin proxy would change ADR-014), Access JWT rule replacing the local-only authorization notes in `06`, and whether the staging environment for the first OWASP pass is a separate deployment (with resources added to `09`) or the protected production deployment holding synthetic data only | Critical flow passes; any remote exposure passes Access/origin-bypass smoke verification and the pre-exposure OWASP review (`08`) | Not started |

Rows sharing an order number may run in parallel. 04B may be scheduled any time after 04A; it is placed after 06 because Markdown exports already cover Notion content for the first useful version, and it should reuse a pipeline proven by 05A.

ADR-003 records MediatR as the narrow Campaign Application dispatch boundary. ADR-004 refines its HTTP adapter choice. ADR-008 adds module-specific repositories and read interfaces. None of them marks a future block ready or introduces pipeline behaviors, generic repositories or generic controller abstractions.

## MVP exit criteria

Approved by the maintainer on 2026-12-10 (epic #49). The MVP is done when all of these have evidence and a fresh-context final review confirms them:

1. Through the deployed installation behind Access: import Markdown/text, pasted text and Notion; search fragments; ask in a thread; receive an answer whose citations open their fragment; resolve a contradiction with a canon resolution; accept state proposals and see Chat use the accepted state (US-02 to US-08).
2. Campaign isolation verified across ingestion, search, chat and citations with two campaigns sharing NPC names.
3. Lexical, vector and fused retrieval baselines recorded; deterministic retrieval gates run in CI.
4. Live-model generation evaluation against the production model covers citation correctness, insufficient evidence, contradictions and prompt injection through notes.
5. Provider failures are explicit in the UI.
6. Access and origin-bypass smoke evidence, startup and operation instructions recorded in `09`.
7. No open critical defect; all gates pass.
8. The final [OWASP security review](08-quality-strategy.md#owasp-security-review) has no open critical or high finding (added by the maintainer on 2026-12-11).

## Guardrail milestones

Found in the readiness audit of 2026-12-10 (epic #49). Each is delivered no later than the block named.

| Guardrail | By |
| --- | --- |
| `Contract` job made a required status check (maintainer change to repository rules) | Done 2026-12-10 |
| Playwright screenshots attached to UI PRs and automated accessibility checks on critical flows | Done 2026-12-10 |
| Eval harness: `tests/evals/` fixtures with expected sources, a repository runner and a CI job | 04A part 6 (fixtures), 05A (runner and lexical gate) |
| pgvector-enabled PostgreSQL image in Testcontainers and CI | Done 2026-12-10 |
| Adversarial fixtures: prompt injection through notes, cross-campaign leakage, contradictions | 06 |
| Live-model evaluation runnable on demand, separate from deterministic gates | 06 |
| OWASP security review before Internet exposure (`08`), repeated as the final pass | 08 |

## Revision 2026-12-10

Decided in the maintainer interview of epic #49.

| Change | Reason |
| --- | --- |
| MVP covers every block through 08, including 04B and deployment | The operator plays away from the desktop and keeps campaign notes in Notion. |
| ADR-013 and ADR-014 settle provider and hosting | Cloud deployment within 10 €/month with one AI provider and the same embedding model in every environment. |
| US-03 to US-07 added with product criteria | Blocks 05A, 06, 04B and 08 start from approved behaviour; their entry gates refine contracts only. |
| #17 outside the MVP | Maintainer-led art direction; new screens follow `DESIGN.md`. |
| Readiness review conditions closed (same day) | Citation-after-update, drafts and removed Notion sources decided (US-04, US-06); campaign state and session order added to the MVP as block 06B (US-08); provisioning schedule in `09`; laptop allowed for 04A and 05A. |

## Revision 2026-11-11

Decided in a maintainer interview on 2026-11-11.

| Change | Reason |
| --- | --- |
| #18 becomes a step before 04A | The maintainer chose one persistence pattern for Campaign and Sources (ADR-008). Applying it first to the small Campaign module sets the pattern before Sources needs its transaction. |
| 03 moves after 05A | The first useful version (05A) needs no AI. 03 is first required by 05B and develops against a local Ollama. |
| 06 no longer waits on #21 | ADR-010 adopts SSE for every server-to-browser stream; the chat event schema remains a 06 entry decision. |
| 04A runs background jobs, SSE and OpenTelemetry from the start | The maintainer chose jobs over synchronous processing so 05B reuses them (ADR-009); this fires ADR-007's review trigger. |

## Revision 2026-10-29

Changes are justified by dependencies, product value, effort and risk; architecture decisions ADR-001–004 are unchanged.

| Change | Reason |
| --- | --- |
| DS (#8) recorded as a block, kept as the gate for new UI | Typography is not loaded, tokens generate no utilities and screens mix two styling approaches. Building Sources on that baseline means rework, and the Spanish copy migration is cheapest before more screens exist. Delivery reduced from five chained PRs to three slices with unchanged acceptance: fonts and tokens; shared primitives and route states; Spanish UI and closure. |
| 02 runs in parallel with DS | It is backend/contract work with no UI dependency. The API has no OpenAPI generation yet, so the block starts by adding it. |
| 04A depends on 01, 02 and DS instead of 03 | Reading, chunking and storing Markdown needs no AI port; embeddings belong to 05B. The previous dependency delayed the first useful capability behind unrelated work. |
| 05 split into 05A (FTS) and 05B (vector) | Lexical search over imported notes is useful without an LLM and produces the lexical baseline 05 already required. Accepted by the maintainer on 2026-10-29; its UI placement is a 05A entry decision. |
| 03 can run in parallel with 04A/05A | It depends only on 01 and is required first by 05B. |
| 04B no longer blocks retrieval | Notion is an additional adapter over the same pipeline; retrieval quality does not depend on it. |

## Non-blocking evaluations

These spikes are optional engineering experiments. None blocks a block unless the block's own entry decisions say so.

| Issue | Position | Trigger / constraint |
| --- | --- | --- |
| #18 Campaign repository boundary | Adopted 2026-11-11 (ADR-008) | Now a sequenced step before 04A, not a spike. |
| #22 FluentValidation | Adopted for request shape only, 2026-11-11 (ADR-011) | Domain invariants stay in value objects; no pipeline behavior. |
| #21 Chat streaming transport | SSE adopted 2026-11-11 (ADR-010) | gRPC not evaluated; reopen only if a non-browser client needs typed streams. |
| Eval inspection tooling | Decided in 07 | Candidates: Genkit Developer UI and Langfuse (`05`). OpenTelemetry in the Aspire dashboard covers runtime traces from 04A. |
| #19 Vite+ / Oxlint / Oxfmt | Rejected 2026-11-03 (spike evidence in #19) | Keep Angular CLI, ESLint and Prettier. Reopen if Vite+ documents Angular support or Oxlint lints Angular templates. |
| #20 Aspire AppHost | Adopted for local development 2026-11-03 (ADR-007) | Spike evidence in #20. Not a deployment architecture. YARP and the architecture review were not evaluated; open them only on a concrete need. |
| #17 Codex Lithographica craft pass | After DS slices; maintainer-led; outside the MVP (2026-12-10) | Does not block any block. |

## Open questions

- None on the current critical path. The timestamp question raised in #34 was resolved on 2026-11-11: the examples in `06` now match the `+00:00` offset the API emits.
- Entry decisions listed in the sequence table remain unresolved until recorded in their owning documents.

## AI engineering extension rule

Lorekeeper may use a small Python workbench (`uv`, Pydantic, pytest) and model-ecosystem libraries such as Hugging Face, SentenceTransformers and PyTorch for offline evaluation, reranking or inference experiments. These are not baseline product dependencies.

Adopt them incrementally:

1. start from the committed retrieval/eval corpus;
2. use Python only where the ecosystem materially improves experimentation or analysis;
3. compare candidate model behaviour against the simpler .NET/provider baseline;
4. promote a local model/runtime dependency only when measured quality gains justify latency, resource and delivery costs;
5. require an ADR before introducing a separately deployed Python/model service.

OpenTelemetry remains the default system-wide observability stack. Langfuse, Genkit Developer UI or another AI-specific platform may be added when prompt/model/retrieval inspection and eval workflows justify a second telemetry system, with explicit privacy and retention rules.

## Readiness records

- **Definition — Done.** First slice is campaign creation/selection plus empty Chat and Sources shells (`PRODUCT`, `00`, `02`); Campaign fields and invariants in `03`; endpoints, DTOs and errors in `06`. No blocker remains.
- **00 — Done.** pnpm, Node 24.15+, .NET 10, Angular 22, Tailwind, GitHub Actions, Docker Compose PostgreSQL 17, Playwright in `apps/web/e2e` and Conventional Commits are recorded in `04`, `08` and `09`. Evidence: frontend format/lint/test/build/E2E, backend restore/format/build/test and commitlint passed locally.
- **01 — Done.** US-01 in `02`, Campaign invariants in `03` and contracts in `06` define the slice. Evidence: UUID/name/timestamp invariants, PostgreSQL persistence with case-insensitive uniqueness, three campaign endpoints with RFC 7807 codes, Angular campaign selection plus URL-scoped Chat/Sources shells and Playwright creation/navigation flows; full frontend and backend gates passed. The original Block 01 design recorded English UI copy; ADR-005 supersedes it. The retired OpenSpec change for this block remains in git history up to commit `97099b6`.
- **DS — Done.** Decisions approved in #8 (fonts, language and delivery on 2026-10-01; Hallmark audit outcomes on 2026-10-30) and recorded in `DESIGN.md` and ADR-005. Slices 1–3 merged together in #29 on 2026-10-30. Evidence: five self-hosted font faces load from local `/media/*.woff2`; Tailwind v4 `@theme` tokens generate utilities; register and workspace use shared primitives and route states; Spanish copy with `lang="es"`, per-route titles and API error codes mapped to Spanish; accessibility review in #29 (verified contrast pairs, visible keyboard focus, field-associated errors, enlarged tap areas, reduced motion, no overflow at 390 px); format, lint, 27 unit tests, build and 2 E2E flows against PostgreSQL passed.
- **02 — Done (#31, closed 2026-11-04).** Entry decisions recorded on 2026-10-31: document generation, runtime exposure, generator, output locations and contract-diff policy in `06`; frontend query/command data access in ADR-006 and `docs/conventions/frontend.md`. Delivered in #34. Evidence: build-time OpenAPI document with generated hey-api types and Zod schemas committed; `contract:check` exits 1 after a `CampaignDto` change and the `Contract` CI job passed on #34; `/openapi/v1.json` and Swagger UI return 200 in Development and 404 in Production and Staging (integration tests); campaign feature uses `httpResource` queries and `CampaignCommands`; 48 frontend tests, 66 backend tests, format, lint, Release build, 2 Playwright flows against PostgreSQL and `pnpm audit --prod --audit-level=high` passed. Not verified in #34: `pnpm run dev` with these changes and the Swagger UI in a browser beyond its 200 response. The initial bundle grew from 316 to 418 kB raw (84 to 110 kB transfer), probably from Zod; no breakdown was recorded.
- **#18 — Done (closed 2026-11-13).** ADR-008 defines the pattern; delivered in #38. Evidence: Campaign commands use `ICampaignRepository` (which owns the commit and maps only unique violations to `NameConflict`) and queries use `ICampaignQueries`, both implemented in Infrastructure on `CampaignsDbContext`; `CampaignApplicationBoundaryTests` fails if a Campaign Application type references EF Core, Npgsql or Campaign Infrastructure (verified red with a temporary `CampaignsDbContext` field); 31 unit tests, including new handler tests with NSubstitute, and 44 unchanged integration tests against PostgreSQL 17 passed; Release build and `dotnet format` passed; the regenerated OpenAPI and TypeScript/Zod output showed no diff and the `Contract` CI job passed. `pnpm run contract:check` does not run on Windows because of a Unix-only step.
- **04A — In progress (#41), started 2026-11-18.** Recorded on 2026-11-11: acceptance criteria (US-02 in `02`), Source invariants and chunking (`03`), Sources contract, limits and SSE events (`06`), private-data policy (`07`), stages and review flow (`12`), persistence (ADR-008), job queue (ADR-009), SSE (ADR-010), validation (ADR-011) and OpenTelemetry (`04`). Definition of Ready check:
  - Outcome, scope and dependencies: explicit; its #18 dependency is Done. The inspect action moved to 05A.
  - Product and domain decisions: resolved, including update refused while a version is processing and purge in the removal transaction.
  - Acceptance criteria: US-02 covers success, limits, partial failure, update, removal and isolation.
  - Contracts and invariants: specified; DTO names, error codes and event names approved by the maintainer.
  - Verification and fixtures: listed in US-02; synthetic fixtures only.
  - Unresolved items on the critical path: none.
- **03 — Done (2026-12-11).** Entry decisions recorded in `05` on 2026-11-11; models chosen during the block's compatibility check and recorded in `05` (Block 03 implementation and model choice).

## Cross-cutting gates

- Any Internet exposure, including an early preview, uses the Cloudflare Access boundary selected by ADR-002 and requires verified control of both UI and API plus prevention of direct-origin bypass, and the pre-exposure [OWASP security review](08-quality-strategy.md#owasp-security-review). Selection alone does not unblock exposure.
- Campaign boundaries are enforced from the first persistence slice onward.
- Preparation, actual events and player knowledge must be modelled before ingestion; a DM note is not proof of player discovery.
- Evaluation starts before retrieval implementation: the corpus and expected sources are committed in 04A/05A; block 07 formalises gates.
- AI/model tooling does not enter the production runtime solely for portfolio value; the committed evaluation corpus must justify the added dependency.
- Each PR identifies its block, specification and acceptance evidence. No feature may rely on a placeholder as an approved decision.

## Workspace sequencing

[Workspace and ingestion UX](12-workspace-and-ingestion-ux.md) assigns campaign navigation to 01, Sources with file/text import to 04A, source search to 05A, Notion to 04B and Chat/citations to 06. 04A shows only En cola, Procesando and Disponible; 05A adds an indexing stage only if its lexical index is built separately, and 05B adds embedding as a stage after Disponible that only shows when it fails. 04A alone must not claim retrieval readiness.

Codex Lithographica is adopted in [DESIGN.md](../DESIGN.md). Detailed component specifications and verified accessible token combinations are delivered by DS for current screens and by each UI block for its own screens.

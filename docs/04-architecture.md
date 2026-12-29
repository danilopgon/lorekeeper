# 04 — Architecture

## Architectural style

The baseline is an **Angular 22 frontend** backed by an **ASP.NET Core modular monolith**. The block 00 scaffold targets pnpm, Node 24.15+, .NET 10, GitHub Actions and Docker Compose for local PostgreSQL 17. The backend is organised by functional modules and vertical slices, with Clean/Hexagonal boundaries inside each module where they protect real dependencies.

CQRS means commands and queries have distinct use cases and models. Use cases in every module dispatch through MediatR (ADR-003); this does not require a class per line of code.

## System overview

```text
Angular 22
    ↓ generated OpenAPI types and Zod schemas
ASP.NET Core API
    ↓
Functional modules / vertical slices
    ├── Domain
    ├── Application
    └── Infrastructure
          ├── PostgreSQL / pgvector
          └── external and AI providers
```

## Repository layout

```text
apps/web/
├── src/app/
│   ├── core/                 # app-wide infrastructure
│   ├── shared/               # proven reusable UI primitives
│   └── features/             # product capabilities
└── e2e/                      # initial Playwright E2E location

services/api/
├── src/
│   ├── Api/                  # composition root, middleware, endpoints
│   ├── Common/               # proven cross-module application concerns
│   │   ├── Ai/               # AI ports (IEmbeddingGenerator, IChatModel) and errors; adapters in Ai/Infrastructure/
│   │   ├── Persistence/      # module database registry, the `migrate` command and the snake-case enum converter
│   │   └── Presentation/     # shared HTTP infrastructure, including Error → Problem Details
│   ├── Modules/
│   │   └── [Module]/
│   │       ├── Presentation/        # HTTP-operation-oriented MVC controllers and transport mapping
│   │       ├── Domain/
│   │       ├── Application/
│   │       │   └── Features/
│   │       │       └── [UseCase]/
│   │       └── Infrastructure/
│   │           ├── Persistence/     # DbContext, repository, read queries, Configurations/, Migrations/
│   │           └── [Adapter]/       # other adapters, such as ingestion workers
│   └── SharedKernel/         # genuinely transversal primitives only, such as Result<T> and Error
│
│   An architecture test fails if a DbContext, EF configuration or migration lives outside a
│   module's Infrastructure/Persistence/, or if a handler does not return Result<T>.
└── tests/
    ├── Unit/
    └── Integration/

ai/                           # deferred optional offline AI engineering workbench; not active in block 00
├── experiments/              # retrieval/model comparisons and benchmarks when introduced
├── tools/                    # dataset and analysis utilities when introduced
└── tests/                    # Python-only tooling tests when needed

tests/
├── contracts/
├── e2e/
└── evals/
```

The `ai/` workbench is not an application runtime boundary by default and is not an active block 00 scaffold dependency or check. Add it later only when a corpus/evaluation need exists. Product orchestration, retrieval policy and production contracts remain owned by the ASP.NET Core application. Introduce a separately deployed Python/model service only after a measured need and an ADR justify the operational boundary.

## Block 00 scaffold decisions

- Frontend package manager: pnpm, with committed lockfile once scaffolded.
- Node runtime: Node 24.15+.
- Backend runtime: .NET 10 / ASP.NET Core 10.
- Styling: Tailwind is part of the block 00 frontend scaffold and must map to the durable tokens in `DESIGN.md`.
- CI: GitHub Actions.
- Local orchestration: an Aspire AppHost for development only (ADR-007); Compose and the pnpm scripts remain the fallback.
- Local database: PostgreSQL 17 with pgvector (`pgvector/pgvector:pg17`) in Docker Compose, the Aspire AppHost, Testcontainers and CI.
- Initial E2E location: `apps/web/e2e` for Playwright.
- Commit policy: Conventional Commits enforced by CI plus local hooks using commitlint and Husky/lint-staged or equivalent JavaScript tooling once scaffolded.
- Python/AI evaluation workbench: planned for a later roadmap block when corpus/eval needs exist; not an active block 00 runtime, dependency or CI check.

## Backend module rules

- A module owns its domain rules, use cases, persistence mapping and adapters.
- Modules communicate through explicit contracts, not another module's EF entities.
- Domain and Application do not depend on EF Core, ASP.NET or provider SDKs.
- Infrastructure implements ports defined by the owning module.
- HTTP adapters live in a module `Presentation/` layer when a module has multiple HTTP operations. Controllers stay cohesive around an HTTP resource, translate HTTP transport DTOs into commands/queries, dispatch through `ISender` where the module adopts MediatR, and map results into public contracts. Expected failures map to Problem Details through the shared `Api.Common.Presentation.ErrorProblemDetails` (ADR-012). Proven cross-module HTTP infrastructure, such as that mapping and unexpected-exception handling, belongs under `Api/Common/Presentation`; register controller and Problem Details infrastructure centrally in the API composition root. Avoid generic controller frameworks.
- Use project-owned ports for time, IDs, storage and providers when the boundary matters; do not wrap every framework API by reflex.

## Pragmatic CQRS

```text
Command → Handler → Domain change → Module repository (owns SaveChanges)
Query   → Handler → Module read interface → DTO projection
```

- Commands express intent and enforce invariants. They load and save aggregates through a module-specific repository owned by Application and implemented with EF Core in Infrastructure, which also translates expected PostgreSQL errors into application results; unexpected ones propagate to the shared `unexpected_error` handler (ADR-008).
- Queries use a module-specific read interface that returns purpose-built projections and never hydrates aggregates (ADR-008).
- Validation has three homes (ADR-011): domain invariants in value objects, request shape in explicit FluentValidation validators, and state or existence rules in handlers.
- A feature folder owns request, result, validation, handler and tests.
- Use-case messages implement `IRequest<TResponse>` and handlers implement `IRequestHandler<TRequest, TResponse>`; handlers return `Result<T>` (ADR-012) and controllers inject `ISender`, retain HTTP-to-message mapping and turn results into responses with `Match`. ASP.NET Core's centrally registered `Api.Common.Presentation.ExceptionHandling.UnexpectedExceptionHandler` owns unexpected `unexpected_error` responses.
- MediatR is the baseline dispatch for every module (ADR-003): MediatR is registered once in the composition root and controllers inject `ISender`. Do not introduce pipeline behaviors, generic repositories, generic base handlers or wrapper interfaces without a demonstrated need.

## Background work and streaming

- Source ingestion runs as jobs in a PostgreSQL table owned by the Sources module, claimed by a hosted `BackgroundService` with `FOR UPDATE SKIP LOCKED` and a lease (ADR-009). A job is created in the same unit of work as the source version it processes.
- State proposal runs (06B) use the same mechanism in a table owned by the State module. State learns about published versions from the in-process source-changed notification and a reconciliation each time it subscribes, at startup and after its subscription ends, and reads Sources only through Sources queries; Sources never references State (`03`, Campaign state). The lease is renewed before each request to the model, so reading a long source does not outlive it.
- Notion syncs (04B) use the same mechanism in a Sources-owned table, one run per campaign at a time. The run reads Notion through a Sources port implemented in Infrastructure (`06`, External integrations) and writes sources through the same commands as imports, updates and removals; the lease is renewed between pages.
- Server-to-browser streams use Server-Sent Events (ADR-010). The client loads state with a GET, then subscribes; it refetches state on every reconnection. Workers publish through an in-process channel, which assumes a single API instance. A subscriber that falls more than 256 signals behind has its stream closed, so it reconnects and reloads. Signals that only say «read the current state again», such as a Notion sync run's, coalesce instead: each subscriber keeps one pending, which is never stale because the event reads the state when it is written.

## Observability

Block 04A adds the Aspire `ServiceDefaults` project (`services/api/src/ServiceDefaults`) to the API and enables OpenTelemetry traces for ASP.NET Core, HttpClient, Npgsql and the ingestion jobs, metrics for ASP.NET Core, HttpClient, the .NET runtime and the ingestion jobs, and logs. Locally they appear in the Aspire dashboard (ADR-007, whose review trigger is background work); the OTLP exporter is enabled only when the orchestrator sets `OTEL_EXPORTER_OTLP_ENDPOINT`. Application spans and meters use the `Lorekeeper.*` names: each ingestion attempt is an `ingestion.job` span tagged with job, campaign and source ids, attempt, outcome and, on failure, the exception type and error code, plus the `lorekeeper.ingestion.jobs` counter (also counting jobs failed when a crashed attempt's lease expires, as `exhausted`) and `lorekeeper.ingestion.job.duration` histogram. Each proposal run attempt (06B) is likewise a `state.proposal_run` span, with the `lorekeeper.state.proposal_runs` and `lorekeeper.state.proposed_changes` counters, tagged with ids, counts and codes only. Database commands are traced only inside a request or a job, so idle polling adds no traces, and pooled physical opens are not traced. The template's `/health` and `/alive` endpoints are not added; the API keeps its own `/health`. A job's trace is not yet linked to the request that queued it. Telemetry never records note content, source titles or prompts; see `07`. From block 03, AI calls emit `Microsoft.Extensions.AI` OpenTelemetry spans and `gen_ai.client.*` metrics under the `Lorekeeper.Ai` source (provider, model, duration, token counts) with sensitive data explicitly off, so prompts and completions are not recorded; retried attempts appear as HttpClient spans beneath them.

## Angular rules

- Standalone components and lazy feature routes.
- Keep Angular artifact suffixes (`*.component.*`, `*.service.ts`, etc.) as configured in `apps/web/angular.json`; see `docs/conventions/angular.md`.
- Signals for local synchronous state; `computed` for derived state.
- Remote data follows ADR-006: `httpResource` queries and `HttpClient` commands in each feature's `api/` folder.
- Zoneless change detection and `OnPush`-compatible patterns.
- Domain components before generic abstractions.
- Generated OpenAPI types and Zod schemas at the transport boundary; map DTOs when the UI needs its own model.
- Semantic HTML, Angular ARIA or CDK for behaviour that native HTML cannot provide cleanly.

## Contract flow

```text
ASP.NET endpoint contracts
        ↓ OpenAPI
generated TypeScript types + Zod schemas
        ↓ feature queries / commands (ADR-006)
Angular feature model
```

Generated files are never edited manually. CI fails when a contract change leaves the committed OpenAPI document or generated code stale (see `06`).

## AI and retrieval boundary

```text
Application use case
    ↓ project-owned ports
IChatModel / IEmbeddingGenerator / IReranker
    ↓ Infrastructure adapters
Microsoft.Extensions.AI / provider HTTP API / measured local inference adapter
```

The ports live in `Common/Ai/` because embeddings serve Sources (05B) and chat serves Chat (06); neither module owns the provider. The OpenAI-compatible adapter over `Microsoft.Extensions.AI` lives in `Common/Ai/Infrastructure/`, and an architecture test fails if a type outside an `Infrastructure` namespace exposes an `OpenAI` or `Microsoft.Extensions.AI` type. Ports return `Result<T>`; provider failures are `ErrorKind.Unavailable` errors (`ai_provider_unavailable`, `ai_provider_rejected`, `ai_provider_invalid_response`), mapped to `503`. Deterministic fakes live in the integration test project, which runs the same contract tests against them and, when `LOREKEEPER_OLLAMA_ENDPOINT` is set, against Ollama.

Angular never receives provider credentials and never calls providers directly. Retrieval, context construction, validation, cost controls and audit metadata belong in the backend.

A local model implementation may use Hugging Face / SentenceTransformers and PyTorch behind an existing port, especially for reranking experiments. Those libraries are implementation details, not architectural requirements. A local reranker is promoted from experiment to product only when evaluation shows a useful quality gain relative to latency, resource use and operational complexity.

## AI experimentation workbench

Python may be used for offline AI engineering tasks where the ecosystem is materially better suited than .NET, such as:

- embedding and reranker comparisons;
- dataset inspection and generation utilities;
- latency/throughput benchmarks;
- model loading, batching and inference experiments;
- analysis of retrieval/evaluation results.

If introduced, prefer a small modern toolchain such as `uv`, Pydantic and pytest. The workbench must consume the same committed fixtures and contracts as the product where practical; it must not become a parallel source of product truth or duplicate production orchestration.

## Data

- PostgreSQL is the system of record.
- EF Core owns transactional persistence and migrations.
- Full-text search and pgvector may use SQL/Npgsql projections where EF adds friction.
- Migrations are forward-compatible during rollout and reviewed as production code.
- Integration tests run against real PostgreSQL with Testcontainers, not an in-memory substitute.

## Cross-cutting concerns

ASP.NET Problem Details, structured logging, request correlation, OpenTelemetry, health checks, timeouts, resilience, caching and rate limits are configured centrally but applied according to each capability.

## Explicit non-goals

- No microservices without an independently deployable need.
- No Python runtime service solely to adopt AI ecosystem tooling.
- No generic repository over EF Core; module-specific repositories follow ADR-008.
- No service locator or framework types inside Domain.
- No speculative shared library.
- No direct SDK calls from handlers or Angular.
- No training/fine-tuning pipeline without an evaluated product problem that requires it.

## Personal multicampaign deployment

The initial system is single-operator, not multiuser. Campaign boundaries are enforced in application use cases and database relationships; no account or tenant subsystem is required. Scope lexical/vector candidates by campaign before fusion. Include campaign scope in cache keys, jobs, citations and mutations. Any future multiuser design requires a new ownership/authentication decision; `campaignId` alone is not authorization.

Application login is not a scaffold prerequisite. Remote exposure is subject to the access gate in `07-data-security-and-rls.md`.

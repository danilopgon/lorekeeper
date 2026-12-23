# 09 — Delivery and Operations

## Environments

| Environment | Purpose | Data policy |
| --- | --- | --- |
| Local | Development and automated integration tests with Docker Compose PostgreSQL 17 | Seeded/non-sensitive |
| Staging | Contract, migration and smoke validation | Synthetic or protected |
| Production | The operator, through Cloudflare Access | Allowed emails only; secrets in platform configuration |

## Configuration

Block 00 local development choices are pnpm, Node 24.15+, .NET 10 and Docker Compose PostgreSQL 17. The local application remains local-only with no application login. [ADR-002](decisions/ADR-002-cloudflare-access-personal-deployment.md) selects Cloudflare Access for remote access, but Internet exposure stays blocked until that boundary is configured and verified. Python is not part of the block 00 runtime or delivery baseline.

`pnpm run dev` starts the local stack through the Aspire AppHost ([ADR-007](decisions/ADR-007-aspire-local-orchestration.md)); it needs the Aspire CLI and Docker. Without Aspire, run `db:start`, `api:migrate`, `api:start` and `web:start`. Both flows share the Compose volume, so never run them at once. The development database credentials are known values committed to a public repository: PostgreSQL stays bound to loopback and no deployed environment may use them.

Document variable names and purpose in `.env.example` or platform configuration. Never commit real values.

| Variable | Used by | Purpose |
| --- | --- | --- |
| `ConnectionStrings__Campaigns` | API, migrations | PostgreSQL connection string |
| `Ai__Endpoint` | API | OpenAI-compatible base URL ending in `/v1`; default `http://localhost:11434/v1` (Ollama) |
| `Ai__ApiKey` | API | Provider API key; unset locally, never committed |
| `Ai__EmbeddingModel` / `Ai__EmbeddingDimensions` | API | Default `bge-m3` / `1024` (ADR-013) |
| `Ai__ChatModel` | API | Default: the development model recorded in `05` |
| `Ai__EmbeddingTimeout` / `Ai__ChatTimeout` | API | Per-attempt timeouts; defaults `00:00:30` / `00:02:00` |
| `Ai__MaxRetries` | API | Retries after the first attempt for transient failures; default `2` |
| `Ai__ChatContextTokens` | API | The chat model's context window that answer prompts are packed into (`05`, Grounded answers); default `4096` |
| `Chat__TurnTimeout` | API | Longest a Chat turn may run, retrieval and generation together (`05`); default `00:05:00` |
| `Chat__PingInterval` | API | How often a turn's event stream sends `: ping` (`06`); default `00:00:15` |
| `State__Events__PingInterval` | API | How often the state event stream sends `: ping` (`06`); default `00:00:15` |
| `State__Proposals__*` | API | How State runs its proposals (`03`, StateProposalRun): `PollInterval` `00:00:01`, `Lease` `00:15:00` (renewed before each request, so it must outlast one request with its retries), `MaxAttempts` `3`, `RetryBaseDelay` `00:00:02`, `ResubscribeDelay` `00:00:05`, `ReciteTimeout` `00:05:00` (a whole Re-citar request) |
| `Notion__Token` | API | The Notion internal-integration token (`07`); a secret, unset by default, never committed. Without it the Notion view says Notion is not configured |
| `Notion__*` | API | How Sources reads Notion (`06`, External integrations): `Timeout` `00:00:30` per request, `MaxRetries` `3`, `RetryBaseDelay` `00:00:01` (doubling; a `Retry-After` wins), `RequestsPerSecond` `3`, `MaxPages` `500`; and runs its syncs (`03`, NotionSyncRun): `Sync__PollInterval` `00:00:01`, `Sync__Lease` `00:05:00` (renewed between pages), `Sync__MaxAttempts` `3`, `Sync__RetryBaseDelay` `00:00:05` |

Each block that adds a variable records it here.

Block 03 added the `Ai__*` settings (`05`). Defaults for local development live in `services/api/src/Api/appsettings.json`; the API validates their shape at startup and never contacts the provider until a call needs it, so it starts without Ollama. The API key is never committed.

Workers AI uses the same settings, so production needs no other code path: `Ai__Endpoint=https://api.cloudflare.com/client/v4/accounts/<account-id>/ai/v1`, `Ai__ApiKey=<token>`, `Ai__EmbeddingModel=@cf/baai/bge-m3` and `Ai__ChatModel=@cf/meta/llama-3.3-70b-instruct-fp8-fast` (`05`, Production chat model). Vectors carry the model name they were made with (`05`, Vector retrieval), so a database embedded with Ollama's `bge-m3` is not read by an API configured with `@cf/baai/bge-m3`.

On the development desktop the Workers AI token is a user secret with id `lorekeeper` (keys `WorkersAi:ApiToken` and `WorkersAi:AccountId`), declared by the API and the integration tests, so Visual Studio's *Manage User Secrets* opens the same file. Only the provider-agreement eval and the answer-format eval with `LOREKEEPER_EVAL_PROVIDER=workers-ai` (`tests/evals/README.md`) read it; it is for synthetic fixtures only (`07`) and never printed. Set it with `dotnet user-secrets set "WorkersAi:ApiToken" <token> --id lorekeeper` or by editing `%APPDATA%\Microsoft\UserSecrets\lorekeeper\secrets.json`.

Local AI development needs a native Ollama installation, started outside Aspire. Block 04A adds no new variable; its limits are code-level settings documented in `06`.

## Deployment shape

Baseline application shape:

```text
Angular static/SSR host
        ↓ HTTPS
ASP.NET Core container
        ↓
PostgreSQL + pgvector
        ↓ outbound only
AI and external providers
```

Initial remote-access boundary when deployment is enabled:

```text
Internet
   ↓
Cloudflare Access
(explicit email allowlist + OTP)
   ↓
Protected origins (ADR-014)
   ├─ Angular web
   └─ ASP.NET Core API
```

The origins (Railway, Vercel) are publicly reachable through their platform URLs, so the API validates the Access token and rejects bypass traffic, and Vercel Deployment Protection closes its platform URLs. See ADR-002 and ADR-014.

A separate Python/model service is not part of the baseline. Add one only when a measured local inference requirement cannot be served cleanly inside the existing deployment and the extra operational boundary is justified by an ADR.

## Pipeline

CI runs on GitHub Actions. The block 00 scaffold establishes pnpm frontend installation, .NET 10 backend restore/build/test, Playwright smoke coverage and local database expectations around Docker Compose PostgreSQL 17.

## Branch and pull request policy

`main` is protected by a ruleset: changes arrive through pull requests, and the required checks are Conventional Commits, Frontend, Backend and Contract, with branches up to date. Merge authority is in `conventions/autonomous-delivery.md`.

1. Restore/install from lockfiles.
2. Run format, lint, typecheck, build and unit tests.
3. Regenerate the OpenAPI document and TypeScript output and fail on uncommitted differences.
4. Run integration tests against Testcontainers.
5. Run deterministic AI evals when introduced and critical Playwright flows from `apps/web/e2e`.
6. Run applicable reproducible AI-workbench checks only after that tooling exists and owns a changed capability.
7. Build immutable frontend/backend artifacts.
8. Apply forward-compatible migrations.
9. Deploy, verify health/readiness and execute smoke tests.

## Database changes

- Expand before contract: add compatible schema first, migrate consumers, remove old shape later.
- Do not couple an irreversible migration to an unverified application rollout.
- pgvector extension and index strategy are provisioned explicitly.
- Test migrations from the last production schema, not only against an empty database.

## Observability

OpenTelemetry is the system-wide baseline:

- traces across API, database and provider calls;
- structured logs with request/correlation ID;
- health checks that distinguish liveness from readiness;
- domain metrics, retrieval latency, provider usage, validation failures and fallback rate;
- actionable alerts that point to a runbook.

An AI-focused observability platform such as Langfuse may complement this baseline for model/prompt traces, retrieval context, token/cost analysis and evaluation views. Do not duplicate sensitive content into a second telemetry store by default. Define redaction, retention and environment policy before enabling raw prompt/context capture.

If local inference is promoted to production, additionally observe at least:

- model/version and hardware/device;
- batch size and queue time when applicable;
- inference latency and error rate;
- memory/resource pressure;
- fallback behaviour to another implementation/provider.

## AI experiment and model artefacts

Offline Python tooling, Hugging Face models and benchmark outputs are development/evaluation concerns unless explicitly promoted to the runtime. Pin model identity/revision for reproducible experiments. Do not let a floating model download silently change a blocking baseline.

Any promoted local model must define:

- model source, revision and licence review;
- immutable or reproducibly fetched artefact strategy;
- expected storage/memory footprint;
- startup/readiness behaviour;
- rollback/fallback path;
- benchmark evidence supporting the added operational cost.

## Rollback

Define the last known-good artifact, database compatibility window, feature-flag behaviour and how provider/config changes are reversed.

For AI changes, rollback must include model/provider configuration and any reranker/embedding implementation whose output can affect retrieval behaviour. Preserve compatibility with stored embedding dimensions when changing embedding models; reindexing must be explicit, observable and reversible at the application level where practical.

## Initial personal deployment and readiness

The initial installation serves one operator and several campaigns. Local-only development is permitted without application login. Block 00 does not scaffold accounts, teams, invitations or a Python runtime.

The access mechanism is **decided but not yet deployed**: ADR-002 selects Cloudflare Access with explicit allowed emails and One-Time PIN authentication. Hosting is decided in ADR-014: API on Railway, web app on Vercel, PostgreSQL on Neon, with the API validating the Access JWT and Vercel Deployment Protection closing platform URLs. AI runs on Cloudflare Workers AI (ADR-013). Concrete hostnames, backups, operational limits and rollback are block 08 decisions.

**Budget:** below 10 € a month in total for hosting and AI, as free as possible. Exceeding it is a stop condition (`conventions/autonomous-delivery.md`).

**Provisioning:** the maintainer creates accounts, resources, tokens and secrets in an assisted flow, with the agent driving the Railway and Vercel plugins under supervision. Internet exposure needs the maintainer's explicit approval.

Provisioning schedule. Each item is a planned maintainer touchpoint, requested before the block that needs it:

| Resource | Needed before |
| --- | --- |
| Development desktop verified: Docker, .NET 10, Node 24, pnpm, Aspire, Ollama 0.40 or newer with `bge-m3` and `qwen3:8b`, GPU, Playwright, `gh` with merge rights | 03 |
| Cloudflare Workers AI API token (development use with synthetic fixtures only) | 05B, provided 2026-12-11 |
| Notion internal-integration token and a synthetic test workspace | 04B, provided 2026-12-23 with `tests/notion/setup-wizard.sh`: a read-only integration «Lorekeeper» (`Notion:Token` in user-secrets) and a write integration «Lorekeeper fixtures» connected only to the synthetic root (`Notion:TestRootPageId`). Its token (`Notion:FixtureToken`) is under the user-secrets id `lorekeeper-notion-fixtures`, read only by the test seeder, never by the API. The fixture integration seeds test pages and is never connected to real campaign pages |
| Railway, Vercel and Neon resources; a domain managed in Cloudflare; Access application and allowed email | 08 |

Before any Internet exposure:

- configure Access for both frontend and API;
- validate the Access token in the API and close platform URLs to prevent direct-origin bypass;
- verify an allowed email can use the complete flow;
- verify a non-allowed email, direct API call and direct-origin request are denied;
- record host, network/origin restrictions, secrets handling, storage/backups and smoke evidence here;
- pass the pre-exposure [OWASP security review](08-quality-strategy.md#owasp-security-review) with no open critical or high finding.

Until that evidence exists, keep the deployment local-only. This deployment gate does not block local product development.

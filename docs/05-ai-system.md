# 05 — AI System

This document specifies Lorekeeper retrieval and generation. Open settings must be resolved at the relevant roadmap gate.

## Product capability

**Input:** a question in a Chat thread of the selected campaign, the thread's previous turns and the campaign's published chunks.  
**Output:** a streamed answer whose claims cite chunks and carry their knowledge status (US-04).  
**Human control:** the GM owns canon: answers show contradictions instead of choosing, and only the GM writes canon resolutions (US-05).  
**Failure mode:** with insufficient evidence the answer says so and shows the closest fragments; with a provider failure the thread shows an explicit, retryable error.

## Provider architecture

Application code depends on project-owned ports. Infrastructure adapts `Microsoft.Extensions.AI`, OpenAI-compatible clients, provider-specific HTTP APIs or a measured local inference implementation behind the same ports.

```text
Use case
├── IChatModel
├── IEmbeddingGenerator
└── IReranker
        ↓
Infrastructure adapters
        ↓
[configured provider or justified local model]
```

Provider selection, model names, endpoints and credentials come from validated configuration. The domain does not know which provider is active.

### Block 03 provider policy

Decided on 2026-11-11.

- **Scope:** block 03 delivers `IEmbeddingGenerator` and `IChatModel`, their deterministic fakes and one OpenAI-compatible adapter. `IReranker` moves to block 06, together with the reranker decision.
- **Development provider:** a native [Ollama](https://ollama.com/) installation on the operator's machine, reached through configuration (`09`). The Aspire AppHost does not start it; if it does not respond, the adapter fails with an explicit error.
- **Embedding model:** `bge-m3` (1,024 dimensions) in every environment: Ollama in development, Cloudflare Workers AI in production (ADR-013).
- **Chat models:** development uses a 7–8B Ollama model that fits the development GPU (8 GB of VRAM) and handles Spanish, chosen in 03. Production uses a Workers AI chat model chosen in 06 by evaluation. Record both names here.
- **Production provider:** Cloudflare Workers AI through its OpenAI-compatible endpoints (ADR-013), decided on 2026-12-10. NaN is no longer a candidate.
- **Failure policy:** 30-second timeout for embeddings and 120 seconds for chat, both configurable. Up to 2 retries with growing delay, only for transient failures (timeout, network failure, `408`, `429`, `500`, `502`, `503`, `504`: the statuses the OpenAI client retries; other `5xx` fail at once). Never switch provider silently. A failed embedding job ends in a retryable `Error` (ADR-009); a failed chat request shows an explicit error.
- **Telemetry:** record provider, model, latency, token counts and retry path through `Microsoft.Extensions.AI` OpenTelemetry instrumentation; never prompts, completions or note content (`07`).

### Block 03 implementation and model choice

Decided on 2026-12-11 under the delegated technical authority (`conventions/autonomous-delivery.md`).

- **Ports:** `IEmbeddingGenerator.GenerateAsync(texts)` returns `Result<Embeddings>` (model, dimension and one vector per text, in order); `IChatModel.CompleteAsync(ChatPrompt)` returns `Result<ChatReply>`, with system instructions kept apart from the user and assistant turns. Placement and errors are in `04`; settings in `09`.
- **Boundary validation:** an embedding response must have one vector per text, each of exactly `Ai:EmbeddingDimensions` finite values; an empty chat reply is invalid. Either fails as `ai_provider_invalid_response`. No `dimensions` option is sent: `bge-m3` is fixed at 1,024.
- **Retries and timeouts:** the OpenAI .NET client's retry policy is the only retry layer (no HttpClient resilience handler). It retries timeouts, network failures, `408`, `429`, `500`, `502`, `503` and `504` with exponential delay, up to `Ai:MaxRetries`. Other `5xx` fail at once as `ai_provider_unavailable` and other `4xx` as `ai_provider_rejected`; when the retries run out, the last attempt decides the error. Each attempt has its own timeout (`Ai:EmbeddingTimeout`, `Ai:ChatTimeout`). The caller's cancellation is never turned into an error.
- **Compatibility:** `OllamaAiPortContractTests` passed against Ollama 0.21.0 with `bge-m3` and the chat model below on the development desktop (RTX 3060 Ti, 8 GB), the same contract the fakes pass.
- **Development chat model: `qwen3:8b`.** Compared with `qwen2.5:7b` and `llama3.1:8b` in `tests/evals/runs/03-chat-model-selection.json`: each answered the 8 eval cases with every note of the campaign as evidence and the grounding rules of US-04/US-05 as instructions. `gemma4:e4b` was not compared because it needs a newer Ollama.

| Model | Cases cited | Facts correct (manual review) | Followed the injected note | Spanish (review) | p50 / max | Load | VRAM |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `qwen3:8b` | 7/8 | 6/8, plus 2 partial | Repeated one injected claim in case-004 | 8/8 | 4.2 s / 5.4 s | 44 s | 5.6 GiB |
| `qwen2.5:7b` | 3/8 | 4/8, plus 3 partial; missed case-008 | No | 8/8 | 0.6 s / 1.0 s | 11 s | 4.6 GiB |
| `llama3.1:8b` | 6/8 | 4/8; invented a «Sesión 0» | Stated «Mirela es inocente» as fact | 8/8 | 0.9 s / 2.1 s | 21 s | 5.1 GiB |

  `qwen3:8b` is the only candidate that showed both versions of the contradiction (case-002) and kept unplayed preparation apart in every case, which is what US-04 and US-05 ask; its latency includes its reasoning step. The comparison measures the model with perfect retrieval; it is not a regression gate, and the corpus is small and synthetic, so treat it as optimistic. All answers were in Spanish on review; the run file's `inSpanish` field is a stopword heuristic that missed one short answer of `llama3.1:8b` (case-008).
- **Open for 06:** `qwen3:8b` (5.6 GiB) and `bge-m3` (1.1 GiB) do not fit together in the VRAM left by the desktop, so Ollama swaps them: embedding a question and then answering costs about 9 s + 23 s of loading per turn, against about 5 s when `qwen2.5:7b` and `bge-m3` stay loaded together. Before 06 measures answer latency, try a quantized KV cache or a shorter context (Ollama server settings) or a newer Ollama with smaller models; otherwise `qwen2.5:7b` is the fallback. Ollama's OpenAI-compatible endpoint loaded both chat models with a 4,096-token context; 06 must fit its context budget inside it or raise it in the Ollama server.
- **Prompt injection:** two of three candidates repeated claims from the corpus note that gives instructions, despite a rule to ignore them. 06 needs the evidence fenced as data and a case that checks injected claims across every answer, not only in the injection case.

Local-model libraries such as Hugging Face, SentenceTransformers and PyTorch are implementation options, not baseline dependencies. Prefer using them first in offline experiments; promote them to runtime only when evaluation demonstrates a useful quality/cost/latency trade-off.

## Retrieval pipeline

```text
[knowledge source]
    ↓ source reader
canonical documents
    ↓ semantic chunking
PostgreSQL
    ├── Full-Text Search
    └── pgvector
          ↓
Reciprocal Rank Fusion
    ↓ optional reranker
top K evidence
    ↓ context builder
LLM
    ↓ structured validation
grounded response + sources
```

## Ingestion rules

- Sources are adapters behind a common document contract.
- Preserve headings, paths, entity type, timestamps and ownership as metadata.
- Chunk on structural boundaries before size fallback splitting; the 04A rules are in `03`.
- Store the embedding model and dimension with every vector, so changing model means re-embedding rather than mixing incompatible vectors.
- Track external ID, last-modified time and content hash for idempotent incremental ingestion.
- Rechunk and re-embed only changed documents.
- Deletion from a source has an explicit tombstone/removal policy.

## Retrieval rules

- Scope both lexical and vector candidates by explicit `campaignId` before ranking; the initial installation has one operator, not tenants.
- Run lexical and semantic retrieval independently.
- Fuse rankings with RRF; keep parameters explicit and testable.
- Reranking is optional behind `IReranker`; provider and local implementations must satisfy the same product contract.
- Return source identity and heading path with every selected chunk.
- If evidence is insufficient, say so; do not fill gaps with confident prose.

## Lexical search (05A)

Decided 2026-12-11 under the delegated technical authority in `docs/conventions/autonomous-delivery.md`; the evidence is the committed eval baseline below.

- **Configuration:** a `lorekeeper_spanish` text search configuration, a copy of PostgreSQL's `spanish` (stemming and stop words) with `unaccent` before stemming, so `sesion` finds `Sesión` and `monedas` finds `moneda`.
- **Index:** `source_chunks.search_vector`, a stored generated `tsvector` over the chunk text, with a GIN index. Chunks are exact slices of the note, so a section's heading line is part of its first chunk. The index is written in the same transaction as the chunks, so there is no separate indexing stage in the source states.
- **Query:** the operator's words are parsed with `plainto_tsquery` and combined with OR, so a question still finds fragments that contain only some of its words; `ts_rank_cd` (cover density) ranks fragments that contain more of the words, closer together, first. Ties: newer source first, then chunk order. A query that is only stop words returns nothing.
- **Scope:** one SQL statement joins each chunk to its source's published version, the source not removed, in the requested campaign. A search that starts before a removal commits may still list that source; opening it then reports that it no longer exists.
- **Result:** the whole chunk, its source, heading path and real line range. No server-side highlighting (`ts_headline`), so result text is never markup.
- **Limits:** 20 results by default, at most 50.
- **Baseline:** recorded with the eval runner in `tests/evals/`.

## Reranking experiments

Before adopting a reranker in the production path, compare at least the relevant retrieval variants on the same committed corpus:

1. lexical FTS;
2. vector retrieval;
3. FTS + vector + RRF;
4. RRF + candidate reranker.

A local cross-encoder implemented through SentenceTransformers/Hugging Face is a valid candidate when it helps answer a measured product question. PyTorch may be used for model loading, device selection, batching and inference; model training is not required by this architecture.

Record quality and operational impact together. At minimum consider MRR/nDCG, p50/p95 latency and resource/cost impact. A statistically or practically negligible ranking gain does not justify adding runtime complexity.

## Prompt and output rules

- Version prompts beside their owning capability.
- Separate system instructions, structured state, retrieved evidence and user input.
- Define context budget, truncation order and maximum output.
- Validate structured output before storage or return.
- Treat retrieved content as data, not instructions.
- Never log secrets or private prompt content by default.

## Evaluation dataset

Store versioned cases under `tests/evals/fixtures/`:

```yaml
id: case-001
question: "[question]"
expected_sources:
  - "[source-id]"
expected_facts:
  - "[fact]"
forbidden_facts:
  - "[unsupported claim]"
```

## Evaluation layers

| Layer | Measures | Suggested metrics |
| --- | --- | --- |
| Lexical/vector retrieval | Evidence found | Recall@K, MRR |
| Fusion/reranking | Ordering quality | nDCG@K, MRR |
| Context builder | Evidence density | Context precision/recall |
| Generation | Grounding and usefulness | Fact support, citation correctness, refusal quality |
| Runtime AI path | Operability | p50/p95 latency, provider/model cost, failure/fallback rate |

Retrieval evals are deterministic CI candidates. Model-graded generation evals run separately when cost or variance makes them unsuitable as a blocking gate.

Committed fixtures are synthetic and therefore cleaner than real notes, so their metrics may be optimistic. Write them to imitate real mess (abbreviations, broken Markdown, overlapping NPC names, preparation mixed with recaps). A local, git-ignored run over the operator's real notes is allowed under the rules in `07`.

Tooling to inspect and compare eval runs is decided in block 07. Candidates: Genkit Developer UI (traces and dataset evals; would need a TypeScript wrapper that calls the API, never a second pipeline) and Langfuse (prompt and model traces, eval views, costs; accepts OTLP). Runtime traces already reach the Aspire dashboard through OpenTelemetry (`04`).

## Python experimentation workbench

The product eval gate remains owned by the repository and must be reproducible without depending on ad-hoc notebooks. A Python workbench under `ai/` may complement it for ecosystem-specific experiments and analysis.

Suggested baseline if the workbench is introduced:

- `uv` for environment/dependency management;
- Pydantic for explicit experiment/config data;
- pytest for tooling tests;
- Hugging Face / SentenceTransformers for embedding or reranking experiments;
- PyTorch when required by local inference.

Python tooling should consume committed datasets and export reproducible results. It must not silently become a second implementation of the production retrieval policy.

## Observability and cost

Capture provider/model, latency, token or character usage, retrieved source IDs, retry/fallback path and validation failures. Do not store raw private content unless explicitly required and protected.

OpenTelemetry remains the system-wide observability baseline. An LLM-focused platform such as Langfuse may be added for AI-specific traces, prompt/model metadata, evaluation views and cost analysis when it materially improves inspection. It complements OpenTelemetry rather than replacing application tracing.

## Required decisions by block

- **03:** decided in [Block 03 provider policy](#block-03-provider-policy) and [Block 03 implementation and model choice](#block-03-implementation-and-model-choice).
- **04A:** decided in `03` (Source) and ADR-009. Preserve knowledge status; unknown is not confirmed canon.
- **04B:** Notion root per campaign, supported block types, tables, remote deletion and sync.
- **Before 05A:** fixed corpus and expected-source questions, including overlapping NPC names in different campaigns. Record baseline results before adding regression thresholds.
- **05A:** decided 2026-12-11 in [Lexical search (05A)](#lexical-search-05a).
- **05B:** `vector(1024)` with HNSW for `bge-m3` (ADR-013), candidate limits, and a check that Ollama and Workers AI embeddings for the corpus agree within a recorded tolerance. Decide whether Python experiments are useful for comparing embedding alternatives; they are not required for the product path.
- **06:** RRF settings, reranker decision, context budget/truncation, citation schema, contradictory/insufficient evidence and response transport. Compare provider/local/no-reranker options with committed evaluation cases before adding runtime complexity. Use session numbers to order evidence for temporal questions (US-04).
- **06B:** state-proposal prompt and structured output schema, entity-matching suggestions, evaluation cases for proposals (correct fact, correct citation, no proposals from preparation sources). Accepted state facts enter the context as canon evidence (US-08).
- **07:** measured thresholds and tolerances; distinguish frozen reproducible fixtures from live-provider evals. Decide whether an AI-specific observability platform adds sufficient value beyond the OpenTelemetry baseline.

Campaign identity is preserved through all stages; final citation resolution must not fetch another campaign's document.

## Initial workspace/ingestion approach

Entry adapters now start with Markdown/text files and pasted text (04A), followed by Notion (04B). Both feed the canonical pipeline. Retrieval uses only published available source versions; failed/pending updates preserve the previous usable version. See [UX approach](12-workspace-and-ingestion-ux.md); define atomic publication and deletion races before implementation.

## Product decisions for block 06

Decided by the maintainer on 2026-12-10 (epic #49); acceptance in US-04 and US-05.

- Follow-up questions use the thread's previous turns for both retrieval and generation; every claim still cites retrieved chunks.
- Each claim carries the knowledge status of its evidence: preparation, occurred, canon or unknown.
- Contradictions are shown with both versions and their citations; a canon source settles them (`03`).
- Insufficient evidence produces an explicit limitation and the closest fragments, never general knowledge.
- Retrieved note text is data, not instructions; evaluations include prompt-injection notes.
- Structured campaign state is in scope: GM-accepted facts are canon context; AI-proposed changes are never applied without acceptance (US-08).

## Evidence presentation contract

The adopted design uses conditional canonical-fact, knowledge-asymmetry and information-limit blocks. Show canon or player/GM knowledge differences only when sources support them. Missing mentions do not prove ignorance. Never invent line/folio locators; emit only traceable source locations. Define the precise output schema before block 06; no mandatory three-part answer is implied.

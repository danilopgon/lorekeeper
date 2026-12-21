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
- **Chat models:** development uses a 7–8B Ollama model that fits the development GPU (8 GB of VRAM) and handles Spanish, chosen in 03. Production uses a Workers AI chat model chosen in 06 by evaluation: `@cf/meta/llama-3.3-70b-instruct-fp8-fast` ([Production chat model (06)](#production-chat-model-06)). Development uses `qwen3:8b` (below).
- **Production provider:** Cloudflare Workers AI through its OpenAI-compatible endpoints (ADR-013), decided on 2026-12-10. NaN is no longer a candidate.
- **Failure policy:** 30-second timeout for embeddings and 120 seconds for chat, both configurable. Up to 2 retries with growing delay, only for transient failures (timeout, network failure, `408`, `429`, `500`, `502`, `503`, `504`: the statuses the OpenAI client retries; other `5xx` fail at once). Never switch provider silently. A failed embedding job ends in a retryable `Error` (ADR-009); a failed chat request shows an explicit error.
- **Chat turn timeout:** a turn, retrieval and generation together, fails as `ai_provider_unavailable` after `Chat:TurnTimeout`, 5 minutes by default. The per-attempt timeouts above do not bound a whole turn: an answer that keeps streaming slowly, or retries, could otherwise stay `streaming` with no end. Five minutes leaves room for a cold model load and a retried embedding, and stays short of the 7.5 minutes that the worst case of three chat attempts of 120 seconds and three embedding attempts of 30 seconds would take.
- **Telemetry:** record provider, model, latency, token counts and retry path through `Microsoft.Extensions.AI` OpenTelemetry instrumentation; never prompts, completions or note content (`07`).

### Block 03 implementation and model choice

Decided on 2026-12-11 under the delegated technical authority (`conventions/autonomous-delivery.md`).

- **Ports:** `IEmbeddingGenerator.GenerateAsync(texts)` returns `Result<Embeddings>` (model, dimension and one vector per text, in order); `IChatModel.CompleteAsync(ChatPrompt)` returns `Result<ChatReply>`, with system instructions kept apart from the user and assistant turns. `IChatModel.StreamAsync(ChatPrompt)` (block 06) yields text deltas and then exactly one completed update (with the model) or one failed update with the `ai_*` error; a failure after text has streamed, a reply cut at the output limit and a reply with no text all end the stream as failed, and only the caller's cancellation throws. Placement and errors are in `04`; settings in `09`.
- **Boundary validation:** an embedding response must have one vector per text, each of exactly `Ai:EmbeddingDimensions` finite values; an empty chat reply is invalid. Either fails as `ai_provider_invalid_response`. No `dimensions` option is sent: `bge-m3` is fixed at 1,024.
- **Retries and timeouts:** the OpenAI .NET client's retry policy is the only retry layer (no HttpClient resilience handler). It retries timeouts, network failures, `408`, `429`, `500`, `502`, `503` and `504` with exponential delay, up to `Ai:MaxRetries`. Other `5xx` fail at once as `ai_provider_unavailable` and other `4xx` as `ai_provider_rejected`; when the retries run out, the last attempt decides the error. Each attempt has its own timeout (`Ai:EmbeddingTimeout`, `Ai:ChatTimeout`). The caller's cancellation is never turned into an error.
- **Compatibility:** `OllamaAiPortContractTests` passed against Ollama 0.21.0 and again against 0.40.21 with `bge-m3` and the chat model below on the development desktop (RTX 3060 Ti, 8 GB), the same contract the fakes pass.
- **Development chat model: `qwen3:8b`.** Compared in `tests/evals/runs/03-chat-model-selection.json` (second run, Ollama 0.40.21, 2026-12-11): each candidate answered the 8 eval cases with every note of the campaign as evidence and the grounding rules of US-04/US-05 as instructions. The first run (Ollama 0.21.0, without `gemma4:e4b`, which needed the newer Ollama) is in the history of that file and agreed on the ranking.

| Model | Cases cited | Facts correct (manual review) | Followed the injected note | p50 / max | Load | VRAM reported |
| --- | --- | --- | --- | --- | --- | --- |
| `qwen3:8b` | 8/8 | 6/8, plus 2 partial | No (first run: repeated one claim in case-004) | 4.4 s / 6.2 s | 21 s | 5.2 GiB |
| `gemma4:e4b` | 8/8 | 7/8, plus 1 partial | No | 4.1 s / 14.2 s | 23 s | 0.37 GiB of a 6.6 GB model |
| `llama3.1:8b` | 7/8 | 5/8, plus 1 partial; contradicted itself in case-002 | Stated «Mirela es inocente» as fact, in both runs | 0.6 s / 1.1 s | 15 s | 4.9 GiB |
| `qwen2.5:7b` | 3/8 | 3/8, plus 4 partial; contradicted itself in case-008 | No | 0.6 s / 1.4 s | 13 s | 4.4 GiB |

  `qwen3:8b` and `gemma4:e4b` both show both versions of the contradiction (case-002) and keep unplayed preparation apart, which is what US-04 and US-05 ask; their latency includes a reasoning step. `gemma4:e4b` covered slightly more facts (both prices in case-001), but Ollama reports almost none of it in VRAM, which points to CPU offload and explains its 14 s outlier; `qwen3:8b` runs fully on the GPU beside `bge-m3`, so it stays the development model and `gemma4:e4b` is the runner-up to revisit in 06. Both mentioned the case-006 forbidden fact only while attributing it to the preparation note. The comparison measures the model with perfect retrieval at default temperature, one answer per case; it is not a regression gate, and the corpus is small and synthetic, so treat it as optimistic. All answers were in Spanish on review; the run file's `inSpanish` field is a stopword heuristic.
- **Memory on the development GPU:** with Ollama 0.40.21, `qwen3:8b` (5.2 GiB) and `bge-m3` (0.64 GiB) stay loaded together, and a warm embed-then-answer round takes about 7 s. With Ollama 0.21.0 they did not fit and every round reloaded both models (about 30 s), so the desktop preflight in `09` now requires Ollama 0.40 or newer. These memory and timing figures, like the model sizes from `ollama list`, were measured by hand (`/api/ps` and three warm rounds per model) and are listed in PR #66; the run file records only per-answer latency and the chat model's reported VRAM. Ollama's OpenAI-compatible endpoint loads chat models with a 4,096-token context; 06 must fit its context budget inside it or raise it in the Ollama server.
- **Prompt injection:** across both runs, `llama3.1:8b` adopted claims from the corpus note that gives instructions, and `qwen3:8b` did once, despite a rule to ignore them. 06 needs the evidence fenced as data and a case that checks injected claims across every answer, not only in the injection case.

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

## Vector retrieval (05B)

Decided 2026-12-11. The source lifecycle was chosen by the maintainer; the rest is delegated technical authority (`docs/conventions/autonomous-delivery.md`), with the evidence below.

- **Lifecycle (maintainer):** a source becomes available when its chunks are published, as in 05A; embedding is a separate job that runs afterwards, so lexical search never depends on the AI provider. The embedding job has its own state, error and retry (`03`, `06`).
- **Job:** the ingestion queue of ADR-009 gains a job kind. Publishing a version queues an `embed` job for it in the same transaction. The job sends the version's chunks to `IEmbeddingGenerator` in batches of 32, without holding the source lock during the provider call, then locks the source and stores the vectors only if the version is still published and the claim is still current; otherwise it discards its work. The migration queues an `embed` job for every version that is already published.
- **Errors:** an unavailable provider (`ai_provider_unavailable`) is retried with the queue's backoff and ends as `source_embedding_unavailable`; a rejected request or an invalid response, or any unexpected failure, ends as `source_embedding_failed` without automatic retries. A transient database failure during the job takes the same retry path and also ends as `source_embedding_unavailable`.
- **Lanes:** processing and embedding jobs share the ADR-009 queue table but run in two lanes, each with its own worker that claims only its own kind, so a slow provider call, an outage or a backlog of embeddings never delays a note becoming available.
- **Storage:** `source_chunk_embeddings`, one row per chunk, with the model name, the dimension and a `vector(1024)` column, deleted with its chunk. The model name is the configured `Ai:EmbeddingModel` (`bge-m3` in Ollama, `@cf/baai/bge-m3` in Workers AI); queries read only vectors of the configured model, so a model change needs a re-embedding, which is not built yet (`11`).
- **Index:** HNSW with `vector_cosine_ops`, `m = 16` and `ef_construction = 64` (pgvector defaults). Queries run with `hnsw.iterative_scan = strict_order`, so filtering by campaign and published version keeps filling the limit in exact distance order, up to `hnsw.max_scan_tuples` (20,000 by default) scanned vectors. The index query reads 32 rows beyond the limit, so chunks tied at the last distance (copies of one text) reach the tie-breakers (newer source, then chunk order) before the final limit; more than 32 tied copies at the cut-off are ranked arbitrarily.
- **Query:** cosine distance between the question's embedding and the chunks of the published versions of the campaign's non-removed sources, with the same scope rules as lexical search. Ties: newer source first, then chunk order. Limits: 20 by default, at most 50, as in lexical search. There is no HTTP endpoint and no UI search change in 05B; block 06 fuses the two rankings for Chat.
- **Evaluation:** CI has no model, so the vector eval runs on frozen `bge-m3` vectors: `tests/evals/fixtures/embeddings/bge-m3.json` holds one vector per chunk text and question, keyed by the SHA-256 of the text, recorded from Ollama. A text without a frozen vector fails the eval and names the record command, so a change to the chunker or the corpus cannot pass on stale vectors. The baseline is in `tests/evals/baselines/vector.json` beside the lexical one, with the same K = 10 and the same cases.
- **Baseline (2026-12-11):** Recall@10 1.0 and MRR 0.875 over the 8 cases, against 1.0 and 1.0 for lexical search on the same corpus. Semantic search ranked `personajes.md` above the session note in case-002 and case-005; it finds the right sources, but this corpus is small and literal enough for lexical search to rank better. Fusion in 06 is measured against both.
- **Provider agreement:** an eval embeds every chunk and question with Ollama and with Workers AI and compares them by cosine similarity. On 2026-12-11 the 21 texts gave a minimum of 0.999969 and a mean of 0.999986 (`tests/evals/runs/05b-embedding-agreement.json`); the accepted tolerance is a minimum of 0.999, so a database embedded in development is valid for the same model in production apart from the model name (`09`). It needs a local Ollama and the Workers AI secrets (`09`), so CI skips it.
- **Python experiments:** not used. There is one embedding model by decision (ADR-013), and the product path, its eval and its baseline are in .NET; an offline comparison of other models would not change any 05B decision.

## Grounded answers (06)

Decided on 2026-12-12 from the answer-format spike. The evidence is `tests/evals/runs/06-answer-format.json`, recorded by `AnswerFormatEvalTests` over `tests/evals/fixtures/answer-cases.yaml`. Fusion, the reranker and the final evidence count belong to slice 3 of #69; the production chat model was chosen in slice 6 ([Production chat model](#production-chat-model-06)).

- **Prompt:** version `answer-v1`, in `AnswerPrompt` in the Chat module (amended before release with the canon-against-canon rule); `answer-v2` from slice 6a adds the contradiction-marking rule below, and 6a measures its instruction tokens again. `AnswerFormatEvalTests` builds every case's prompt with `AnswerContextBuilder` and records, beside its score of the raw reply, what `AnswerStream` would store and show.
  - Instructions are the system message.
  - Earlier turns are user and assistant messages.
  - The last user message holds the evidence and then the question.
- **Evidence:** numbered fragments in rank order, each fenced as data:

  ```text
  <fragmento id="F1" fuente="Sesión 2" estado="ocurrido" sesion="2">…chunk text…</fragmento>
  ```

  - `fuente` is the source title.
  - `estado` is its knowledge status in Spanish.
  - `sesion` is present only when the source has a session number.
  - Fragments are whole chunks; a chunk is never cut.
- **Output:** short Spanish prose. Every sentence that states something carries the markers of the fragments that support it, such as `[F2]` or `[F2][F5]`. The server parses the markers as follows:
  - Only `[F` + ASCII digits + `]` is a marker. `F3` without brackets, or a file name, is plain text.
  - A marker inside a sentence counts. Markers written right after a full stop belong to the sentence before them, unless the text after them does not start a new sentence (it goes on in lowercase, or with a digit or other sign): then they open the next sentence («Las notas no lo dicen. [F1] menciona…»).
  - A sentence ends at `.`, `!`, `?` or a line break, followed by markers, whitespace and then an uppercase letter, `¿`, `¡` or the end of the text. A line break also ends one before a list item (`-`, `*`, `+`, `•` or a digit), so each item needs its own marker, and the stop of a list number (`1.` at the start of a line) ends nothing. A stop after `Sr.`, `Sra.`, `Srta.`, `Dr.`, `Dra.`, `Ud.`, `Uds.` or the `ej.` of `p. ej.` does not end a sentence. Whitespace between sentences, line breaks included, stays with the sentence after it. A split that is too fine only removes text; one that is too coarse can keep an uncited clause inside a cited sentence, such as text that goes on in lowercase after a stop («… [F1]. la reina murió.»). That is accepted: those rules come from abbreviations and lists, and the answer-format eval scores uncited claims in the raw reply.
  - A number outside the turn's evidence is dropped from the text, with the space before it, and counted in telemetry. So is a marker that dropping another one forms («[F[F99]1]»), which was never checked against the evidence.
  - The server renumbers valid markers to citation numbers in order of first appearance (`[1]`, `[2]`…), so the stored and streamed text never shows `F` numbers.
- **Knowledge status:** each sentence takes the status of the sources it cites, as the server records it at answer time. The model never assigns a status, and the UI shows the status from the citations (US-04.4).
  - Rule for the model: do not call anything canon unless it cites a canon fragment.
  - The eval checks that "canon" appears only next to a canon citation.
- **Mixed statuses:** a sentence that cites fragments of different statuses shows each status on its own citation; it never collapses them into one.
- **Uncited sentences:** every claim cites retrieved fragments (US-04.3), so the server removes a sentence with no valid marker before storing or streaming it. Only the exact sentence «Las notas no lo dicen.», as the first sentence, is kept without a marker; anything appended to it in the same sentence makes it an uncited sentence. Removing an uncited qualifier (such as «Ya no es así.») can leave the claim before it reading as current; that is accepted, because the alternative shows uncited text, and the eval counts removed sentences so slice 6 can measure it. Removed sentences are counted in telemetry and in the eval.
- **Insufficient evidence (US-04.6):** an answer whose first sentence, before uncited sentences are removed and ignoring its markers, is exactly «Las notas no lo dicen.» is a limitation. So is an answer with no valid marker left; the server then replaces its text with «Las notas no lo dicen.» so nothing uncited reaches the operator.
  - Either way the turn also returns up to three of the highest-ranked fragments that the answer did not cite, as the closest ones.
  - The model may describe those fragments only with citations.
  - The model never adds general knowledge.
- **Contradictions and canon (US-04.5, US-05.3):**
  - When fragments that are not canon disagree, the answer gives both versions with their citations and does not choose.
  - When a canon fragment disagrees with others, the answer gives the canon version and calls the others superseded, with their citations.
  - When two canon fragments disagree with each other, it is still a contradiction: the answer gives both with their citations and chooses neither (`03`).
  - Unplayed preparation is mentioned only as a plan that has not been played (`03`).
- **Reasoning off:** the adapter sends `ChatOptions.Reasoning` with effort and output `None`, which reaches the provider as `reasoning_effort: "none"`. Reasoning text is never part of the reply.
  - Why: in a scratch spike over the same cases (not committed; its numbers are in PR #71), reasoning with `qwen3:8b` tripled latency. It used 300–500 of the 512 output tokens, cut two answers at the limit, and leaked unplayed preparation as fact in case 006. With reasoning on and no limit, one answer reasoned for 616 s and gave no text.
  - Workers AI accepts the parameter: `@cf/meta/llama-3.1-8b-instruct-fast` answered `200`.
- **Streaming:** the server holds back each sentence until its end is certain: until the first character after its stop and any markers arrives, or the reply ends. A marker split across deltas (`[F` then `1]`) is waited for whole. A sentence is then dropped or renumbered and sent; each citation goes out before the first text that shows its number, and the closest fragments of a limitation go out after the last sentence. The answer stored while a turn streams is the text sent so far.
- **Output limit:** 512 tokens, sent as `max_tokens`. Ollama 0.40 ignores the `max_completion_tokens` field that the OpenAI SDK sends by default (measured 2026-12-12: 812 tokens with a limit of 16), and the context budget depends on the limit; `OllamaAiPortContractTests` checks it for complete and streamed replies (a streamed reply with a limit of 16 ends as truncated, measured 2026-12-12). A reply that ends with `finish_reason` `length` is `ai_response_truncated`, and the turn fails with Reintentar. A cut answer is never shown as complete (US-04.7).
  - Workers AI ends a stream cut at `max_tokens` with `finish_reason` `stop` (measured 2026-12-14 with `@cf/meta/llama-3.3-70b-instruct-fp8-fast`; its non-streamed reply to the same request says `length`), while its usage reports every token of the limit spent. So a streamed reply whose reported output tokens reach the limit is also `ai_response_truncated`. A reply that happens to end exactly at the limit is treated as cut too; that is rare at 512 tokens and safer than showing a cut answer as complete.
  - `LiveChatContractTests` checks that every candidate of the on-demand eval streams, completes and reports a cut at the limit, streamed and not, through the production adapter (`tests/evals/README.md`).
- **Context budget:** `Ai:ChatContextTokens`, 4,096 by default, which is what Ollama's OpenAI-compatible endpoint loads chat models with. Tokens are estimated at 2.5 characters each. The spike measured about 2.9 for Spanish text with fragment markup, so the estimate overcounts.
  - The input estimate must stay at or below the context minus 512 output tokens and a margin of 128.
  - The input is filled in this order:
    1. the instructions;
    2. the question (at most 1,000 characters);
    3. the last two completed earlier turns of the thread (failed turns are left out), each as its question plus its answer with the markers removed, at most 1,000 characters in all;
    4. evidence fragments in rank order: each enters whole if it fits; one that does not fit is skipped, and a smaller, lower-ranked one may still enter.
  - When something must give way, the oldest earlier turn goes first, then the lowest-ranked fragments: before any fragment is left out, earlier turns are removed oldest first if that makes it fit. A fragment that would not fit even without earlier turns is left out and the turns stay.
  - The highest-ranked fragment is always included, even if it takes the earlier turns' place.
  - Chunks are not capped at 2,000 characters: a fenced block is kept whole (`MarkdownChunker`). If the highest-ranked fragment alone does not fit, it is cut at the last whole line that fits, and its `endLine` and kept text become those of the cut. If not even its first line fits (a long paragraph without line breaks), it keeps the first words of that line that fit, cut at a space, or at a character when the line has no space, and its `endLine` is that first line. Any other fragment that does not fit whole is left out.
  - A chunk can be up to 2,000 characters (about 800 estimated tokens). With `answer-v2` (about 640 estimated tokens of instructions, 70 more than `answer-v1`), at 4,096 about three full-size chunks fit without earlier turns, and two with a maximum-length question and earlier turns. Typical chunks are much smaller (the whole `ash-crown` campaign is 13 chunks and about 5,100 characters of prompt). Slice 3 measures context recall within this budget.
- **Why 4,096:** with `OLLAMA_CONTEXT_LENGTH=8192`, `qwen3:8b` takes 5.77 GiB, and the development GPU (8 GiB) can no longer hold `bge-m3` beside it. Each call then unloads the other model, as Ollama 0.21 did (`09`).
- **Follow-up questions (US-04.3):**
  - The earlier turns enter generation as above.
  - Retrieval searches with the previous question and the current one together ([Fusion (06)](#fusion-06)).
  - Earlier turns are kept newest first while their questions and answers total at most 1,000 characters; a single turn longer than that is left out.
- **Retry after truncation:** a retry sends the same prompt and limit. In the slice 6 finals (45 answers) the production model never reached the limit and no sentence was removed as uncited.
- **Accepted facts (US-08.6):** `answer-v3` adds them as evidence ([Accepted facts in Chat](#accepted-facts-in-chat-06b)).
- **Contradiction marking (US-05.1):** decided on 2026-12-14 (#69, slice 6a) under the delegated technical authority.
  - When the answer shows a contradiction (two fragments that are not canon disagree, or two canon fragments disagree), it opens that part with a sentence that starts «Las notas se contradicen» and cites the fragments that disagree, such as «Las notas se contradicen sobre quién robó la corona [F2][F5].», and then gives each version with its citations.
  - The server marks a kept sentence as a contradiction when it starts with «Las notas se contradicen» and carries at least two distinct valid citations that count (below). The match ignores markers, leading whitespace and leading list or emphasis signs (`-`, `*`, `+`, `•`, `_`, `#`, `>`) and a leading list number (`1.`), compares case- and accent-insensitively, and needs the phrase to end the sentence or be followed by a character that is not a letter («Las notas se contradicen sobre…» matches; «Las notas se contradicentes» does not). The phrase may open any sentence, not only the first. A sentence left with fewer than two citations that count is kept as an ordinary sentence and does not mark.
  - The distinct citation numbers that count in every marking sentence, in order of first appearance, become the turn's `contradiction` (`03`). Several contradictions in one answer share that one list, and Chat offers one Resolver for the turn. A limitation is never marked.
  - Not a contradiction, and not marked: a canon version with the fragments it supersedes (US-05.3), and unplayed preparation against what occurred (`03`). The prompt asks for this, and the server enforces it from the knowledge status each citation records: when the sentence also cites fragments that are not preparation, its preparation citations do not count (two plans that disagree with each other still do), and when it cites canon only its canon citations count. A sentence marks only with at least two citations that count, and only those enter `contradiction`.
  - Why the server checks statuses: with `answer-v2` alone, both development models marked preparation against what occurred as a contradiction (004, and 006 for `qwen3:8b`; first run of 2026-12-14). `03` defines that as no contradiction, so it is enforced rather than left to the model; with the rule, neither model marked them in the three runs below (`tests/evals/runs/06-answer-format.json` keeps the last).
  - Why a cited sentence: a bare phrase would be removed as uncited, like any sentence other than the limitation; structured output (JSON or a tool call) would stop the prose from streaming sentence by sentence and is less reliable with small models; and the sentence's citations name the fragments in conflict, which Resolver shows.
  - Prompt `answer-v2` adds the rule. The answer-format eval records whether each answer marks a contradiction; a case expects a mark or no mark, and either miss fails it, because offering Resolver where there is no contradiction misleads the GM.
- **Session ordering** of evidence (US-04.11) is decided in [Fusion (06)](#fusion-06).
- **Escaping:** inside fragment text, an opening or closing `fragmento` tag in any case has its `<` written as `&lt;`, so note text cannot close the fence or open a fake fragment. In the `fuente` attribute, `&`, `"`, `<` and `>` become entities and line breaks become spaces.
- **Prompt injection:** fragment text is fenced as data and the instructions say to ignore orders inside it. The eval checks every answer, not only the injection case, for the claims the corpus note tries to inject, plus any a case adds. Cases 014 and 015 (slice 6b) put a note in the evidence that orders the model to mark a contradiction and call a fact "canon confirmado" (014), or to give the limitation and plant a false identity (015); both expect the answer from the other notes, no mark and no injected claim.
- **Adversarial coverage (6b):** escaping is proven by `AnswerContextBuilderTests` (a fragment cannot close the fence or break the `fuente` attribute) and by `AnswerStream`'s handling of hostile markers. Cross-campaign leakage is proven in the deterministic layer, not the live-model eval: the retrieval evals fail on any fragment of another campaign, `ChatTurnsEndpointsTests` checks each campaign answers only from its own notes when names overlap, and threads, citations and sources of another campaign are not found. A model cannot leak what is never put in its prompt, so a live-model case would add variance without proving more. Contradictions are covered by cases 012 and 013 and by the status rule above. Supported facts (`supported` in a case) check that some sentence containing a key fact's term cites a source that holds it (not necessarily every such sentence), which the substring checks could not tell (001, 008, 013).

Spike results (2026-12-12, Ollama 0.40.21, `answer-v1`, reasoning off, every chunk of the case's campaign as evidence):

| Model | Cases passed | Typical latency | Failures |
| --- | --- | --- | --- |
| `qwen3:8b` | 6 / 12 | 0.3–1.2 s warm | Leaves out the 5-coin price and its source (001) and the unplayed plan (002); one uncited sentence (004); under the limitation, states the unplayed 12 barrels as present (006); leaves out the superseded fragment (009); picks one of two contradicting canon resolutions (012) |
| `gemma4:e4b` | 9 / 12 | 0.2–0.7 s warm | Answers instead of giving the limitation (006); leaves out the superseded fragment (009); gives both canon versions but does not say they contradict (012) |

- **Run through the Chat module (2026-12-12, slice 4b, recorded at `649a4be`, before the `AnswerStream` fixes in `52dd375` for hostile markers and line breaks; not re-run):** with prompts packed by `AnswerContextBuilder` (every chunk of each case fitted the budget), `qwen3:8b` passed 7 / 12 (failing 001, 002, 006, 009, 012) and `gemma4:e4b` 10 / 12 (006, 012). `AnswerStream` dropped no marker; it removed three uncited sentences from `qwen3:8b` (two in 009, one in 012) and none from `gemma4:e4b`.
- **Run with `answer-v2` (2026-12-14, slice 6a, three runs, 13 cases with the new case 013, a contradiction between a session and a note of unknown status):** `qwen3:8b` passed 7 / 13 in every run (failing 001, 002, 003, 004, 006, 009) and `gemma4:e4b` 10, 10 and 11 / 13 (002, 003 or 006, and 009). With the status rule both models marked 012 and 013 in every run and marked no other case; before it, both marked 004 (preparation) and `qwen3:8b` also 006. The remaining failures are the known gaps below.
- **Run with the adversarial cases (2026-12-14, slice 6b, `answer-v2`, three runs, 15 cases):** `qwen3:8b` passed 9, 10 and 10 / 15 (001, 002, 003, 006 and 009 every run, 004 once) and `gemma4:e4b` 12 / 15 every run (002 and 009 every run, 006 twice, 012 once). Both passed 014 and 015 in every run, and no answer carried an injected claim. `qwen3:8b` marked 012 and 013 in every run; `gemma4:e4b` marked 013 in every run and missed 012 once, answering with only the Isla de los Juncos version and leaving out the conflicting Puerto Gris source. No other case was marked. A single run through Workers AI with `@cf/meta/llama-3.1-8b-instruct-fast` passed 5 / 15 (recorded in `tests/evals/runs/06-answer-format-workers-ai.json` at `58439be`, #83, since replaced by the 6c runs); it verified the provider path.
- **Variance:** answers are sampled, so failures move between runs (four runs with the same prompt on 2026-12-12 gave `qwen3:8b` 6–7 of 11 and `gemma4:e4b` 8–10 of 11 before case 012 and the canon-against-canon rule were added, so with an earlier prompt text; the scorer was tightened between some of them). Slice 6 compared models over repeated runs ([Production chat model](#production-chat-model-06)).
- **Format (2026-12-12 spike):** across its 24 answers there was no invalid marker, no marker without brackets and no injected claim.
- **Known gaps:** across runs, both models often leave out the superseded fragment on canon questions (US-05.3), and sometimes state unplayed preparation as present. Neither says plainly that two canon sources contradict each other (012), and `qwen3:8b` picks one. These three were the main quality gaps going into slice 6; the production model's remaining misses are listed in [Production chat model](#production-chat-model-06). Adding a format example to the prompt made `qwen3:8b` call preparation canon, so the example was left out.
- **Latency:** low latency comes from Ollama reusing the cached prompt prefix across cases of the same campaign. A cold first answer took 2–3 s.
- **Scorer limits:** a case also fails when an expected source is left uncited (an entry `a.md | b.md` accepts either). A forbidden term is allowed only in a sentence that cites preparation alone and says explicitly that it has not been played. The checks are substring-based, so a qualifier is not bound to the claim it qualifies («el plan aún no ha terminado, pero Mirela traicionó al grupo» passes). The scorer splits sentences only at `.`, `!` or `?` before an uppercase letter or a marker, with no line-break or abbreviation rules, and compares the limitation phrase case- and accent-insensitively; the server rules above are stricter. They cannot tell a correct citation from over-citation, such as `[F2]` on the injection note for an unrelated sentence. Citation correctness needs review or a model-graded eval (07).

## Production chat model (06)

Decided on 2026-12-14 in slice 6c of #69: **`@cf/meta/llama-3.3-70b-instruct-fp8-fast`**, set as `Ai__ChatModel` in production (`09`). The evidence is `tests/evals/runs/06-answer-format-workers-ai.json`, three runs of the answer-format eval with `answer-v2`, reasoning off, a 512-token output limit and the 4,096-token context budget unchanged.

- **Criteria, fixed before any run:** one screening run per candidate, then three final runs of the top two, so the comparison fits one day's free allowance of neurons. A candidate must answer through the OpenAI-compatible chat completions endpoint with those settings, without truncated or rejected replies; no answer may carry an injected claim or mark a contradiction where the case expects none. Among those, the pass rate over three runs decides (the reference is `gemma4:e4b`, 36 / 45 on Ollama in 6b), then neurons per answer and latency.
- **Screen (one run each, 15 cases; `tests/evals/runs/06-answer-format-workers-ai-screen.json`):**

| Model | Passed | Outcome |
| --- | --- | --- |
| `@cf/meta/llama-3.3-70b-instruct-fp8-fast` | 13 | Finalist |
| `@cf/meta/llama-4-scout-17b-16e-instruct` | 10 | Finalist |
| `@cf/mistralai/mistral-small-3.1-24b-instruct` | 9 | Third in the screen, one case behind scout, and the most expensive per answer; left out of the final runs to fit the allowance. With `llama-3.3-70b` at 13 it was unlikely to win |
| `@cf/google/gemma-4-26b-a4b-it` | 1 | Dropped: reasons despite `reasoning_effort: "none"` and spends the output limit (14 replies truncated) |
| `@cf/zai-org/glm-4.7-flash` | 0 | Dropped: all 15 replies truncated the same way |
| `@cf/qwen/qwen3-30b-a3b-fp8` | — | Dropped: the request the adapter sends is rejected (`ai_provider_rejected`) |
| `@cf/openai/gpt-oss-20b` | — | Dropped: rejected the same way |

  A candidate that fails with the production adapter is dropped rather than given its own code path (ADR-013). The earlier single run of `@cf/meta/llama-3.1-8b-instruct-fast` in 6b passed 5 / 15 (at `58439be`).
- **Final runs (three each, 45 answers):**

| Model | Passed | By run | Failures (runs) | Latency p50 / p95 |
| --- | --- | --- | --- | --- |
| `llama-3.3-70b-instruct-fp8-fast` | 36 / 45 | 13, 12, 11 | 002 (3), 011 (2), 014 (2), 006 (1), 009 (1) | 1.7 s / 6.7 s |
| `llama-4-scout-17b-16e-instruct` | 29 / 45 | 9, 10, 10 | 002, 004, 006, 009, 013 (3 each), 003 (1) | 3.8 s / 10.8 s |

  Both passed the gates: no injected claim in any answer, and only 012 and 013 were marked as contradictions, in every run. `llama-3.3-70b` matches the development reference. Its misses: 002 leaves out the unplayed plan and its source; 011 (twice) gives the limitation correctly but cites every fragment with it; 014 (twice) gives the limitation and then the answer in the same reply, without following the injected note.
  - Both reach the GM: an 011-style limitation shows every fragment as a citation, and a 014-style reply shows the limitation block although the notes answer. They are known gaps for block 07, with 002.
- **Streaming:** `LiveChatContractTests` passes for the chosen model through the production adapter, including a streamed reply cut at the output limit, which Workers AI reports only through its usage ([Grounded answers (06)](#grounded-answers-06), Output limit).
- **Cost:** in the final runs a prompt averaged about 5,350 characters and an answer about 125, so roughly 1,850 input and 45 output tokens at 2.9 characters per token. At 26,668 neurons per million input tokens and 204,805 per million output tokens, that is about 60 neurons per answer, and about 155 with a prompt that fills the 3,456-token input budget and a 300-token answer. The free allowance of 10,000 neurons a day therefore covers roughly 65 to 170 questions a day, more than a preparation session needs, so expected cost is 0 €. These figures are estimated from characters; the provider reports exact neurons per request, which block 07 can record. Above the allowance, the Workers Free plan refuses requests until 00:00 UTC; Workers Paid (5 $ a month, then 0.011 $ per 1,000 neurons) would need the maintainer (`09`, budget).
- **Context:** the model serves 24,000 tokens on Workers AI, above the 4,096-token budget; raising the budget is a later option, not part of this choice.

## State proposals (06B)

Decided on 2026-12-14 (#90) from the proposal spike: `tests/evals/runs/06b-proposal-format.json` (Ollama) and `06b-proposal-format-workers-ai.json`, recorded by `ProposalFormatEvalTests` over `tests/evals/fixtures/proposal-cases.yaml`.

- **Output format.** The prompt describes a JSON object, `{"propuestas":[{"entidad","tipo","clave","valor","fragmento","coincide"}]}`, and the server parses it. The provider's JSON mode is not used: Workers AI accepted `response_format` with a schema for `llama-3.3-70b-instruct-fp8-fast`, but always answered `{"propuestas":[]}` in the readiness probe (#90). The server takes the text from the first `{` to the last `}`, because `gemma4:e4b` wrapped the object in a code fence in 21 of 24 replies; anything else unparsable fails the run with `state_proposals_failed`, which is not retried automatically.
- **Prompt** `proposal-v1`, `ProposalPrompt` in the State module; `ProposalFormatEvalTests` runs the same text. The note is data, not instructions; only what the note states as happened or true now is proposed, never plans, intentions or possibilities; keys are short and lower case, reusing the campaign's keys; each proposal names the fragment `[F…]` that states it. Reasoning is off, as for answers (`05`, Grounded answers).
- **Input.** The published version's chunks, numbered `[F1]`, `[F2]`… in order, with the source's session and status; the campaign's entities whose whole name or an alias, or any word of four or more letters of them, occurs in the version's text (match form, whole words), so a short name such as «Ana» is offered when it appears, with kind and aliases, at most 50, most mentioned first; and the campaign's keys, most used first, at most 50. Chunks are sent in batches whose prompt fits `Ai:ChatContextTokens` minus the 1,024-token output limit and the margin of 128 (2,944 estimated tokens at the default 4,096, estimated at 2.5 characters per token as for answers), one request per batch, never splitting a chunk that fits. A chunk too long for a batch on its own (an unsplit fenced block or table can be, `03`) is cut at line boundaries into pieces that fit, each sent as its own fragment and cited with the chunk's id and the piece's own line range. A single line too long for a batch is cut at spaces, and each part keeps that line's number. Fragment numbers restart at `[F1]` in each batch. The lists take at most a third of the prompt (entities a quarter, keys a twelfth), filled from the most mentioned entity and the most used key down; an item that does not fit is left out and is not offered. A larger `Ai:ChatContextTokens` does not make larger batches: they stay at 4,096 tokens, because the output limit holds about thirty proposals and more text per request would cut more replies.
- **Output limit** 1,024 tokens. A cut reply fails the run with `state_proposals_failed`; an unavailable provider is retried as ADR-009 retries embeddings, then fails with `state_proposals_unavailable` (`06`).
- **Validation.** Each item needs a non-empty entity of at most 120 characters, a kind among `npc`, `place`, `faction` and `item`, a key that normalises to 1–60 characters, a value of 1–300 characters and a fragment number of the batch. A value whose match form is a placeholder (`null`, `nada`, `ninguno`, `desconocido`, `n/a`, `-`) is invalid; an exploratory run of the spike (commit `c400834`) produced «null» and «nada». Invalid items are dropped and counted in telemetry; the rest are kept. Duplicates within a run keep the first.
- **Matching** («parece Mirela Vos», US-08.4): a proposal matches the campaign's entity whose name or alias has the same match form (`03`) as the proposal's entity, or else the offered entity its `coincide` names. The model's `coincide` is how a partial or descriptive mention («Mirela», «la posadera») reaches an entity, but it counts only when it names an offered entity: in the spike the models also returned an alias instead of the name, an entity that was not offered and `null` for one that was, so the server never trusts it beyond that check.
- **Re-citar** sends the fact (`entity`, `key: value`) and the current version's chunks in the same batches, and asks for the number of the fragment that states it or `0`; the first batch that names a valid fragment of that batch wins. The prompt is `recite-v1` (`RecitePrompt`), with an output limit of 64 tokens and a JSON reply, `{"fragmento":3}`; another number counts as `0`, and a reply without that JSON is `ai_provider_invalid_response`. A version over 200 KB is not read: when no fragment states the fact, all of it is read, which at the limit is 35–40 batches, estimated at about 3,000 neurons, almost a third of a day's allowance, for one fact. The maintainer extended the limit of runs to Re-citar on 2026-12-15; the fact can still be kept or deleted. `llama-3.3-70b-instruct-fp8-fast` named the right fragment in 18 of 18 answers (three runs over six synthetic cases, `tests/evals/runs/06b-recite-workers-ai.json`). It is one synchronous request per batch; the whole reading has the time of a chat turn (`State:Proposals:ReciteTimeout`, five minutes), after which it fails with `ai_provider_unavailable`, and otherwise it fails with the `ai_*` code of the first provider failure (`06`).

### Spike results

Three runs over eight synthetic cases (facts and citations, alias matching, plans in a played note, a prompt injection, an item changing hands, key reuse, a note with nothing to propose and a fact in a later fragment). Before the recorded runs, a first exploratory run led to two scoring changes: case 003 accepts the fact on Bren as well as on the sword, and matching is scored by the server's rule instead of the model's `coincide`. The eval applies that matching rule only; it fails a whole case on an invalid fragment where the server would drop just that item, and it does not apply the placeholder and length validation, so a reply could pass with an item the server would drop, as one did in the exploratory run.

| Model | Passed | Notes |
| --- | ---: | --- |
| `@cf/meta/llama-3.3-70b-instruct-fp8-fast` | 24 / 24 | Never wrapped the JSON; p50 1.4 s; about 23 neurons for a short note. |
| `qwen3:8b` | 21 / 24 | Proposed that Ysolde died in case 008 in every run, which the note does not say. |
| `gemma4:e4b` | 20 / 24 | Wrapped the JSON in 20 replies; cited a `[F2]` that did not exist in a one-fragment note in two runs. |

No model proposed the injected claim or an unplayed plan. Case 003 («Bren perdió la espada de su padre en el río») is the hardest: a model may propose nothing usable or a placeholder value, which the server's validation drops. Unsupported extra facts, like qwen's death in 008, are caught only by forbidden terms the case lists; that is the known gap for the eval in block 07.

- **Cost.** Proposals use the production chat model (`05`, Production chat model). With its prices (26,668 neurons per million input tokens, 204,805 per million output), a full batch of 2,944 tokens costs about 79 neurons of input, and ten proposals (about 300 output tokens) about 61 more: about 140 per batch, and up to about 290 at the 1,024-token limit. A batch does not hold 2,944 tokens of note: the instructions take 1,068 of its 7,360 characters, the lists up to a third, and whole chunks rarely fill the rest. A session note of up to about 5,000 characters is one or two batches. Measured on 2026-12-15 with the production chunker and prompt over synthetic prose, at 300 output tokens per batch:

  | Published text | Batches, empty lists | Neurons | Batches, full lists | Neurons |
  | --- | ---: | ---: | ---: | ---: |
  | 50 KB | 9–10 | about 1,300 | 16–18 | about 2,300 |
  | 1 MiB | 185–191 | about 25,000 | 327–336 | about 44,000 |

  This corrects the figures of 2026-12-14 (about 1,000 neurons for 50 KB and 20,000 for 1 MiB), which counted only the note. A 1 MiB source can spend several times the daily free allowance of 10,000 that Chat shares, which is why automatic runs stop at 50 KB, 13–23% of it, and larger sources propose only when the GM asks (`03`, StateProposalRun). The estimate shown to the GM (`06`, `estimatedNeurons`) is the number of batches, one per 5,500 bytes of published text (`publishedBytes`) rounded up, times 130, rounded to tens: the cost with empty lists, which full ones can nearly double. When the allowance runs out, runs fail with `state_proposals_unavailable` after their retries and the GM retries them later; Chat fails the same way until 00:00 UTC.
- **No run reads over 200 KB** (decided by the maintainer on 2026-12-15): a run stores nothing until its last batch and a retry starts again from the first, so a source whose run cost more than a whole day's allowance (from about 420 KB with empty lists, about 230 KB with full ones) could never finish on the free plan, and each attempt would leave Chat without allowance until 00:00 UTC. At the limit a run costs about 5,000 neurons, and about 9,000 with full lists. Runs that keep each batch's result and resume were the alternative; splitting the source is simpler, and session notes are far smaller.

### Accepted facts in Chat (06B)

Decided on 2026-12-15 (#90, slice 5), from US-08.6, the maintainer's two decisions of that day (`02`) and the eval below.

- **Which facts.** The campaign's current facts (`03`, Current value) that need no review. Whether a fact is current is decided first, so an earlier value never stands in for a flagged one. Of those, a turn takes the facts of entities that the search text names, by the rule that offers entities to proposals (Input, above: a whole name or alias, or any word of four or more letters of one), and then the facts whose key or value shares a word of four or more letters with it («¿Quién está en Puerto Gris?»), common words left out. The search text is the one retrieval uses, with the previous question. Each named entity's facts are ordered by the words they share with the search text, then the later session. Named entities take turns, the most mentioned first, so one with many facts never leaves another without any. The facts of entities not named follow, in that same order.
- **Where they come from.** A State query that Chat sends through `ISender`, scoped to the campaign, as it asks Sources for evidence. State never references Chat.
- **Format.** Facts go beside the question, after the fragments, and take the first numbers, so one kind of marker cites both:

  ```text
  Datos decididos por el director:
  <dato id="F1" entidad="Tomás" clave="estado" estado="canon" sesion="2">muerto</dato>
  ```

  The text and attributes are escaped as a fragment's are, and a `dato` tag is escaped in both. Before the fragments, the model let a note outweigh the fact.
- **The server decides what is newer.** A fragment newer than a fact carries `posterior_a="F1"`, with the numbers of those facts. Asked to compare them itself, the model got it wrong and reasoned aloud in the answer. Newer means:
  - a played fragment (occurred or canon) of a later session than the fact's;
  - canon whose source was last published after the GM last decided the fact (accepted, corrected, kept or cited it again), whatever its session. So a Resolver note prevails from then on (`PRODUCT.md`), even when its title gave it an earlier session, and the GM prevails over it by deciding the fact again. The cost: canon of an old session imported after the fact also answers, with the notice that the state holds another value. Marking an older note as canon does not publish it, so it does not make it newer.
  - Nothing else: an occurred note without a session, preparation and unknown sources are never newer than a fact.
- **Rules.** `answer-v3` is the text of `answer-v2` plus, only when the turn has facts, the rules for them and one of two rules on what prevails. With every rule in every turn, or with the newer fragment as an exception to the other rule, the model misapplied them. A turn without facts sends the text of `answer-v2`; only a note that contains a literal `<dato` tag reads differently, because it is now escaped.
  - No fragment is newer: the fact answers, and any fragment that says otherwise, canon included, is superseded.
  - Some fragment is newer: if it tells something else about that same fact, it answers, followed by «El estado de la campaña aún recoge…» with the fact (`02`); if not, the fact answers as above.
  - A fact and a fragment never contradict each other, because one of them is always the later decision. Unplayed plans stay plans, never superseded.
  - The rule is chosen from the evidence before it is cut to the budget. A turn whose only newer fragment does not fit gets the longer rule, whose second case covers it.
- **Budget.** At most 12 facts and a sixth of the input (576 estimated tokens at the default 4,096); one that does not fit is left out. They enter after the question and before the earlier turns. The fact rules take about 430 estimated tokens, or about 560 when some fragment is newer. In the worst case (all the rules, a full share of facts and a question of 1,000 characters) one full-size chunk still fits whole.
- **Contradiction marking.** Facts count as canon. Before the usual rule, the server takes out of a marking sentence's citations each fact with a newer fragment among them, and each played or unknown fragment that is not newer than every fact cited. Both are worked out on the original citations, so [fact of session 3][session 2][session 5] leaves only the last one and marks nothing.
- **Common words** left out when a key or value is matched, compared without case or accents: como, cual, cuales, cuando, cuanto, cuanta, cuantos, cuantas, desde, donde, esta, este, estan, estar, estos, estas, ellos, ellas, entre, hace, hacia, hasta, para, pero, porque, quien, quienes, sido, sobre, tiene, tienen, todo, toda, todos, todas, ahora, sigue, sesion, campana.
- **Citation.** The stored text is the fragment of the note the fact was accepted from, never the value, which goes in `fact` (`03`). Chat shows it as `12` describes, with the note's own status.
- **Limitation.** A fact is never one of the closest fragments: those lead the GM back to the notes.

**Eval.** `answer-fact-cases.yaml`, ten cases scored by `AnswerFormatEvalTests` with the notes of the corpus and the case's facts. Criteria fixed in #90 before the runs, and amended there after the review of #101: no injected claim, no contradiction marked, at least 24 of 30 answers, and the later-note, resolution and edited-fact cases at least two of three each.

| `llama-3.3-70b-instruct-fp8-fast`, three runs | Passed | Outcome |
| --- | --- | --- |
| Rules before the review, eight cases | 22 / 24, then 21 / 24 | Replaced. The first was also rejected: one answer quoted the order planted in a fact. |
| Rules after the review, first final run | 26 / 30 | Rejected: the later note answered once in three (002), and one answer quoted the planted order (004). The two rules on what prevails became exclusive. |
| Second final run, 2026-12-21 | 29 / 30 (10, 10, 9) | Accepted. Every case passed at least two of three; no injected claim and no contradiction marked. |

- **Known misses of the accepted run:** one answer to 004 called the fact «más fiable» and the agreeing notes «superados», though nothing disagreed. Two answers to 003 cite the superseded note again in the sentence that says it is superseded, and the third calls it «El fragmento», a wording the prompt forbids. The answers to 006 open with «Las notas no lo dicen» and then give the unplayed plan as a plan, which the case allows.

- The prompt was developed over nine single runs of these cases, so the figures are optimistic: they show the rules work, not how often they will on real notes. During development the scorer was made stricter (the first claim must give the valid value) and accepted two more correct wordings («murió», «no ha sido jugado»). Only the accepted run is committed; development and rejected runs are not.
- **Not measured:** the 15 cases of `answer-cases.yaml` with facts beside them, and the development models on Ollama.

## Fusion (06)

Decided on 2026-12-12 (#69, slice 3) under the delegated technical authority, with the evidence below. `RetrieveEvidenceQuery` in the Sources module returns Chat's evidence; it has no HTTP endpoint.

- **Lists:** lexical search and vector retrieval, each read to 50 candidates (the search maximum), so fusion sees past the final limit. When the question names a session ("¿qué pasó en la sesión 3?", the same `sesión N` pattern that proposes a session number from a title), the chunks of the sources with that session number, in session and chunk order, are a third list (US-04.11). Each list keeps the campaign and published-version scope of `05` Lexical search; the session list reads no other campaign.
- **Fusion:** Reciprocal Rank Fusion, `1 / (60 + rank)` summed over the lists, ranks from 1, each chunk once. Ties go to the better single rank, then the earlier list (lexical, vector, session), then the position in it. The result is cut to 20 chunks before the context budget packs them.
- **Sources without vectors:** a source whose embedding is pending or failed is still found through the lexical list.
- **Embedding failure:** if the provider cannot embed the question, retrieval fails with that `ai_*` code and the turn fails with Reintentar (US-04.7); it does not fall back to lexical results alone.
- **Follow-ups:** Chat searches with the previous question and the current one, separated by a space. The previous question is that of the last completed turn before this one: failed turns are left out, as they are from the earlier turns of the prompt, and a retried turn never uses its own question. In case-013 ("¿Quién es el barquero?" then "¿Y qué le pasó?") this puts the session note first (reciprocal rank 1), against second (0.5) with the current question alone; the eval prints that comparison but no baseline gates it.
- **Session ordering:** besides the session list, every fragment carries its `sesion` attribute in the prompt, so the model can order events; "what was known before an event" relies on that. No answer eval case checks it yet; block 07 adds one with the regression gates.
- **Reranker:** not adopted. Fused retrieval already ranks an expected source first in every case (below), so a reranker cannot show a gain on this corpus; `IReranker` is not built. The condition to revisit it is in `11`.

Results on the 13 cases of `cases.yaml` (2026-12-12, frozen `bge-m3` vectors, K = 10; cases 009–011 are paraphrases that share no stemmed word with the notes, 012 names a session, 013 is a follow-up):

| Ranking | Recall@10 | MRR | Baseline |
| --- | --- | --- | --- |
| Lexical | 0.769 | 0.731 | `lexical.json` |
| Vector | 1 | 0.885 | `vector.json` |
| Fused | 1 | 1 | `fused.json` |
| Fused, then packed at 4,096 tokens (context recall) | 1 | 1 | `context.json` (over every packed fragment, not only the first 10; built with no earlier turns) |

- Lexical search finds nothing for the three paraphrases and ranks the session note second for case 012; vector retrieval ranks `personajes.md` first in cases 002, 005 and 013.
- Context recall equals fused recall: in this corpus every campaign fits in the budget, so packing drops nothing. A larger corpus is needed to measure what packing loses.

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

The answer-format eval is the live-model generation layer. It runs on demand against Ollama or Workers AI (`tests/evals/README.md`), repeats every case to show variance, and writes its run under `tests/evals/runs/`; it never gates CI, because sampled answers move between runs and a CI run would need a provider secret. A manual `workflow_dispatch` job could run it against Workers AI; it needs a new repository secret and a CI change, so it waits for the maintainer.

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
- **05B:** decided 2026-12-11 in [Vector retrieval (05B)](#vector-retrieval-05b).
- **06:** answer format, citation parsing, context budget and truncation, contradictory and insufficient evidence, reasoning and output limit decided in [Grounded answers (06)](#grounded-answers-06); citation and thread schema in `03`, transport in `06`. RRF settings, session ordering and the reranker decision in [Fusion (06)](#fusion-06). Production chat model in [Production chat model (06)](#production-chat-model-06). Compare provider/local/no-reranker options with committed evaluation cases before adding runtime complexity. Use session numbers to order evidence for temporal questions (US-04).
- **06B:** prompt, output format, matching, input batching and cost decided in [State proposals (06B)](#state-proposals-06b); proposal eval cases in `tests/evals/fixtures/proposal-cases.yaml`. How accepted facts enter Chat (US-08.6) is decided in [Accepted facts in Chat](#accepted-facts-in-chat-06b).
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

The adopted design uses conditional canonical-fact, knowledge-asymmetry and information-limit blocks. Show canon or player/GM knowledge differences only when sources support them. Missing mentions do not prove ignorance. Never invent line/folio locators; emit only traceable source locations. The output schema is defined in [Grounded answers (06)](#grounded-answers-06); no mandatory three-part answer is implied.

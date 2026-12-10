# ADR-013 — Cloudflare Workers AI in production, Ollama in development, `bge-m3` embeddings in both

**Status:** Accepted  
**Date:** 2026-12-10  
**Area:** AI

## Context and problem

The MVP is deployed to the cloud (ADR-014) and used from a laptop with 7 GB of RAM and no dedicated GPU, so production inference cannot run on the operator's machines. The development desktop has an 8 GB GPU. The monthly budget is below 10 € and ideally free. Notes are private: the provider must not train on them or retain them.

Embeddings are hard to change: vectors from different models are not comparable, so switching the model means re-embedding every source. Development, evaluation and production must therefore use the same embedding model.

`05` named NaN as the hosted candidate. Research on 2026-12-10 (epic #49) found it starts at 70 €/month, does not publish per-token rates and returns 4,096-dimensional embeddings, above pgvector's index limits.

## Alternatives considered

### Option A — Cloudflare Workers AI for chat and embeddings

- Benefits: OpenAI-compatible `/v1/chat/completions` and `/v1/embeddings`; written policy of no training on customer content and no retention after the response; daily free allowance; `bge-m3` (1,024 dimensions, multilingual) is also available in Ollama; Cloudflare already provides Access (ADR-002).
- Costs/risks: a heavy session can exceed the daily free allowance, requiring the 5 $/month Workers Paid plan; chat model choice is narrower than dedicated LLM providers.

### Option B — Cloudflare embeddings and Mistral chat

- Benefits: Mistral Small is an EU provider with good Spanish at about 0.55 $/month.
- Costs/risks: two providers, two secrets, two data policies; the training opt-out must be set manually.

### Option C — OpenAI

- Benefits: cheapest chat (gpt-5-nano) and embeddings; no training by default.
- Costs/risks: US provider; no local equivalent of its embedding model, so development could not run offline with the same vectors.

### Option D — NaN

- Benefits: zero-log EU provider with a strong Spanish embedding.
- Costs/risks: 70 €/month membership; unverified per-token pricing; 4,096-dimensional embeddings need truncation.

### Option E — Local inference only

- Benefits: nothing leaves the operator's machines.
- Costs/risks: incompatible with a cloud deployment used from the laptop.

## Decision

Use **Cloudflare Workers AI** for chat and embeddings in production, **Ollama** on the development desktop, and **`bge-m3`** as the embedding model in every environment, because it keeps one provider and one data policy within the budget and lets development and evaluation run locally with vectors identical in shape and model to production.

The maintainer authorised sending note content to Cloudflare for embedding and generation on 2026-12-10 (`07`).

## Proposed design

- Both environments are reached through the OpenAI-compatible adapter of block 03; only configuration differs (endpoint, API key, model names).
- Embeddings: `bge-m3`, 1,024 dimensions, stored in a pgvector `vector(1024)` column with an HNSW index.
- Chat: the production model is chosen in block 06 by evaluation among Workers AI chat models; the development model is a 7–8B Ollama model that fits 8 GB of VRAM. Their names are recorded in `05`.
- CI uses the deterministic fakes; live-model evaluations run on demand (`08`).

## Consequences

### Positive

- One hosted provider with an explicit no-training, no-retention policy.
- Zero or 5 $/month AI cost at personal volume.
- Local development and evaluation without network or cost.

### Negative / accepted trade-offs

- Note content leaves the operator's machines in production.
- Development chat quality differs from production; generation evaluations that gate behaviour must run against the production model.
- Changing the embedding model later requires re-embedding all sources.

## Impact on previous decisions

- Replaces the NaN candidacy in `05`.
- Resolves the hosted-provider data decision pending in `07`.

## Success criterion

- The same `bge-m3` embeddings are produced by Ollama and Workers AI for the evaluation corpus, within a small cosine tolerance recorded in 05B.
- Monthly AI cost stays within the budget in `09`.

## Future review

Review when Workers AI changes its data policy or `bge-m3` availability, when monthly cost exceeds the budget, or when evaluations show a chat model elsewhere is clearly better for Spanish grounded answers.

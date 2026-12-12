# 11 — Backlog and Non-goals

This document protects the current scope from attractive distractions.

## Deferred opportunities

| Idea | Why it may matter | Revisit when | Constraints |
| --- | --- | --- | --- |
| Codex Lithographica craft pass (#17): dithered imagery, restrained texture, optical refinement | Gives the product its intended visual finish | After the DS slices (#8) deliver fonts, tokens and primitives; maintainer-led | Decoration stays out of the accessibility tree and never obscures content or captures pointer input; ship exported assets, no runtime image tooling |
| Future product components: `OracleVerdictCard`, `IngestionDropzone`, `SourceStatusRow`, `MarginaliaColumn`, session indicators, indexed-source counters, campaign filters, campaign artwork, archive actions | Patterns already sketched in design references | The block that owns the capability (04A Sources, 05A search, 06 Chat) | Do not render them as disabled placeholders before their capability exists |
| Re-embed a campaign after an embedding-model change | Queries read only vectors of the configured model (`05`, Vector retrieval), so changing the model leaves sources without semantic search until they are embedded again | When the embedding model or its provider name changes | Re-embed from stored chunks without re-importing; never mix vectors of two models in one ranking |
| Reranker behind `IReranker` (provider or local cross-encoder) | Could reorder fused evidence when lexical and vector disagree | A larger corpus or real use shows an expected source outside the first three fused results | Not built in 06: fused retrieval reaches Recall@10 1 and MRR 1 on the committed corpus (`05`, Fusion); measure against `fused.json` before adding it |

Deferred means **not part of the active roadmap**. Do not scaffold it. Optional engineering spikes (#19–#22) are positioned in the roadmap's non-blocking evaluations.

## Rejected ideas

Rejected architecture links to an ADR. Rejected product ideas stay here with a concise rationale.


## Explicit initial non-goals

Accounts, teams, invitations, shared roles/permissions, cross-campaign retrieval and automatic canon modification are outside the personal PoC. Multiuser support requires a fresh scope and ownership/authentication ADR. Application login is deferred pending deployment access design; control of remote access itself is mandatory before exposure.

## Initial workspace/ingestion approach

Neon was adopted for PostgreSQL hosting in ADR-014 (2026-12-10); its constraints moved there and to block 08.

Scheduled Notion synchronisation is deferred: the MVP uses a manual Sincronizar action (US-06). PDF, DOCX and ZIP import are deferred beyond the first ingestion approach. Revisit when real sources require them; define extraction quality and format limits before implementation. Initial formats are Markdown, plain text and pasted text, then Notion.

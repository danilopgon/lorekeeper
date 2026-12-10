# 01 — Current Scope

## Release goal

Demonstrate source-backed campaign recall over the operator's notes, with multiple campaigns isolated within one personal installation.

## Included

- Explicit campaign selection and campaign-scoped ingestion and queries.
- Markdown/text files and pasted text first (04A), then Notion (04B), through canonical documents and traceable citations.
- PostgreSQL lexical/vector retrieval, RRF and evaluated answer generation.
- Chat threads per campaign, canon resolutions and explicit contradiction and insufficient-evidence handling (`PRODUCT.md`, MVP).
- Campaign state maintained through AI proposals the GM approves, and session order for temporal questions (US-08).
- Repeatable evaluation fixtures and campaign-isolation checks.
- Deployment to Railway, Vercel and Neon behind Cloudflare Access (ADR-014).

## Excluded

Accounts, teams, invitations, multiuser permissions, cross-campaign search, automatic canon updates and public anonymous access to private campaign data. Reranking remains conditional on evaluation; extra authoring/session-preparation features require a scope decision.

## Open decisions

Product scope for the MVP was decided on 2026-12-10 (epic #49). Remaining technical settings are delegated to the agent under [autonomous delivery](conventions/autonomous-delivery.md) and resolved at each block's entry gate. Unknowns are not implementation permission.

## Completion

The MVP exit criteria in [roadmap](10-roadmap.md#mvp-exit-criteria) pass; no cross-campaign evidence is returned; the deployment passes the access-control gate in `07-data-security-and-rls.md`.

## Initial UI boundary

Campaign selector/creation, Chat and Sources follow [the first UX approach](12-workspace-and-ingestion-ux.md). PDF, DOCX and ZIP imports are deferred. Source replacement preserves the previous usable version until successful publication; removal excludes the source from subsequent retrieval.

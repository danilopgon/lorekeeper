# Lorekeeper — Product Source of Truth

Lorekeeper is an AI-assisted campaign memory companion for Game Masters, initially a personal PoC for Dani and his campaigns. It recovers relevant notes and answers with sources as a Lazy Lands experiment.

## Product principles

- Support multiple campaigns within one personal installation.
- The operator selects a campaign before ingestion or querying; evidence never crosses campaign boundaries.
- The GM controls canon. Preparation, events that happened and player knowledge are distinct; presence in a note does not prove players discovered it.
- Missing evidence produces an explicit limitation rather than invented facts.

## Core flow

Select a campaign → ingest its configured notes → inspect ingestion outcome → ask within that campaign → review an answer and its sources.

The first implementation slice is narrower: create or select a campaign and enter an empty campaign workspace with Chat and Sources routes. It does not include ingestion, AI chat, retrieval, citations or campaign deletion.

The first useful version follows: import Markdown/text notes and pasted text into a campaign, then search them and open the matching source fragments, without AI-generated answers. Grounded answers in Chat build on that evidence.

Exact screen design, API schemas and generation acceptance criteria remain subject to their roadmap entry gates. This flow does not authorize additional features.

## MVP

Approved by the maintainer on 2026-12-10 (epic #49). The MVP is the complete flow, deployed behind Cloudflare Access:

1. **Sources:** import Markdown/text files, pasted text and Notion pages into a campaign; update, edit, retry and remove them.
2. **Search:** a search box on the Sources page finds note fragments by text and opens each in its source at its real lines, without AI.
3. **Chat:** several conversation threads per campaign. Each answer cites the fragments it relies on and understands follow-up questions within its thread.
4. **Canon:** answers say whether each claim comes from preparation, from what occurred in play or from a source of unknown status, and never present unknown status as canon. When sources contradict each other, the answer shows both versions with their citations without choosing; the GM resolves the contradiction by writing a canon resolution, which prevails from then on.
5. **Limits:** with insufficient evidence the answer says the notes do not contain it and shows the closest fragments; it never fills gaps with general knowledge. Provider failures are shown, never hidden.
6. **Campaign state:** a State section keeps entities (NPCs, places, factions, items) and their facts, each with its citation and session. When a source of status occurred or canon is published, the AI proposes state changes; the GM accepts, edits or rejects each one, and only accepted facts enter the state. Chat uses the accepted state as canon.
7. **Time:** sources carry an optional session number, so Chat answers questions about a session or about what was known before an event, and state facts record the session they come from.
8. **Deployment:** reachable from the operator's laptop at the table through Cloudflare Access, within a budget below 10 € a month.

Outside the MVP: the #17 craft pass, PDF/DOCX/ZIP import, scheduled Notion synchronisation and anything in [backlog](docs/11-backlog.md). Decided on 2026-12-10, after the readiness review: campaign state and session order are inside the MVP.

The roadmap blocks and exit criteria are in [roadmap](docs/10-roadmap.md#mvp-exit-criteria).

## Boundaries

Personal use, multiple campaigns, no multiuser product in the initial release. Application login is deferred; access control must be resolved before Internet exposure. No accounts, teams, invitations, cross-campaign search or automatic canon changes.

See [scope](docs/01-scope.md), [requirements](docs/02-requirements-and-acceptance.md) and [roadmap](docs/10-roadmap.md).

## Initial workspace approach

The selected campaign contains Chat and Sources, with campaign selection/creation accessible from navigation. Sources owns ingestion, progress, updates and removal; Chat consumes available evidence and opens citations. First ingestion supports multiple Markdown/text files and pasted text, followed by Notion. See [workspace and ingestion UX](docs/12-workspace-and-ingestion-ux.md) for the accepted first approach and unresolved slice decisions.

# Lorekeeper Documentation

This folder contains the working documentation for **Lorekeeper**, structured for Spec-Driven Development.

Lorekeeper is a personal campaign memory for a Game Master: it imports campaign notes, finds the fragments that answer a question and answers with citations, keeping preparation, what occurred and GM-decided canon apart. See `PRODUCT.md`.

The goal is to make the product understandable and executable for both humans and AI coding agents.

## How to use these docs

| If you are working on... | Read first |
| --- | --- |
| Product understanding | `00-product-brief.md` |
| Current scope and boundaries | `01-scope.md` |
| User stories and acceptance criteria | `02-requirements-and-acceptance.md` |
| Entities, concepts and domain rules | `03-domain-model.md` |
| Frontend/backend structure | `04-architecture.md` |
| AI, retrieval, prompts and evaluations | `05-ai-system.md` |
| Backend endpoints and integrations | `06-api-contracts.md` |
| Auth, ownership and data protection | `07-data-security-and-rls.md` |
| Testing, CI and quality gates | `08-quality-strategy.md` |
| Delivery, environments and deployment | `09-delivery.md` |
| Implementation roadmap and block status | `10-roadmap.md` |
| Deferred backlog and intentional non-goals | `11-backlog.md` |
| Architecture decisions | `decisions/README.md` |
| Conventions | `conventions/README.md` |

## Recommended reading order for new agents

1. `00-product-brief.md`
2. `01-scope.md`
3. `03-domain-model.md`
4. `04-architecture.md`
5. `05-ai-system.md` when the task touches AI or retrieval.
6. `02-requirements-and-acceptance.md`
7. The specific document related to the task.

## Core product flow

1. Select a campaign.
2. Import its notes and check that they are available.
3. Search them or ask in a Chat thread.
4. Review answers with their citations; resolve contradictions and approve state changes as GM.

## Product principle

Lorekeeper does not decide canon. It recovers, cites and proposes. The GM keeps final control.

## Workspace and ingestion

- [12 — Workspace and Ingestion UX: First Approach](12-workspace-and-ingestion-ux.md): campaign navigation, Chat/Sources, entry formats, import review/progress, updates/removal and implementation gates.

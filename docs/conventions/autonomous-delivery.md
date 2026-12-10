# Autonomous Delivery

How a coding agent delivers the MVP with minimal maintainer intervention. Approved by the maintainer on 2026-12-10 (epic #49). It applies to any agent; it does not replace `AGENTS.md`, the Definition of Ready or the Definition of Done in `08`.

## Decision authority

| Decision | Authority |
| --- | --- |
| Implementation details, bug fixes and regressions | Agent |
| Reversible technical parameters (chunk sizes, limits, timeouts, FTS configuration, RRF and candidate settings, index type) | Agent, with recorded evidence |
| Retrieval and model configuration | Agent, through committed evaluations |
| UX details and screen design consistent with `DESIGN.md` | Agent; the maintainer reviews afterwards without blocking delivery |
| Test and verification implementation | Agent |
| Architecture, providers, public ownership boundaries (ADRs) | Maintainer |
| Product behaviour or scope (`PRODUCT.md`, `01`, story behaviour in `02`) | Maintainer |
| Destructive data operations on non-test data | Maintainer |
| Disclosure of data to a new external party | Maintainer |
| Paid resources, new accounts or secrets, Internet exposure | Maintainer |

A delegated decision still passes the Definition of Ready: record it in its owning document with rationale and evidence before implementing the behaviour that depends on it. Prefer the simplest solution that satisfies the acceptance criteria.

## Execution environment

- Runs on the development desktop (Docker, .NET, Node, Playwright, Ollama with the models in `05`).
- One branch or worktree per pull request; Conventional Commits; never push to `main`.

## Merging

The agent merges its own pull request when all required checks pass and an independent review (a fresh-context reviewer) reports no blocking findings. A pull request waits for the maintainer when it:

- adds, changes or supersedes an ADR;
- changes `PRODUCT.md`, `01-scope.md` or the behaviour of an approved story;
- changes CI workflows, required checks or repository rules.

The agent continues with independent work while such a pull request waits.

## Verification honesty

- Never weaken acceptance criteria, thresholds or gates to get a passing result.
- Never claim that a check passed unless it ran; list skipped checks and their reason in the PR body.
- Visible UI changes link the CI `playwright-report` artifact with screenshots and pass `frontend-design-review.md`.

## Progress, continuity and recovery

- Durable state lives where `documentation.md` says: block status in `10-roadmap.md`, work plans in the block's issue, evidence in each PR.
- Milestones, blocks and stops are also posted as comments on epic #49, so a new session can resume from GitHub alone.
- No content from real campaign notes appears in issues, PRs, comments, logs or notifications.

## Repeated failure, escalation and stopping

- After **3 unsuccessful attempts** at the same problem, mark the affected block or slice **Blocked** in the roadmap with the question, owning document and unblock condition, post it on #49 and continue with independent ready work.
- **Stop** and notify when no independent ready work remains, when the next step needs money, a new account or secret, Internet exposure or a destructive operation, or when the budget in `09` would be exceeded.
- Notifications use Claude Code's native push notification while the executing session is alive, with a short status and no note content; the durable record is always the #49 comment.

## Completion

Delivery ends when the [MVP exit criteria](../10-roadmap.md#mvp-exit-criteria) pass and a fresh-context final review confirms them. The final delivery report is posted on #49 (capabilities and evidence, delegated decisions, evaluation results, risks, maintainer interventions, and where measurable cost, time and retries).

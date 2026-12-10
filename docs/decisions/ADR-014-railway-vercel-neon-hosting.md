# ADR-014 — Railway for the API, Vercel for the web app and Neon for PostgreSQL

**Status:** Accepted  
**Date:** 2026-12-10  
**Area:** operations

## Context and problem

The MVP must be usable from the operator's laptop at the table without depending on the desktop being on. ADR-002 selects Cloudflare Access as the access boundary but leaves hosting open. The budget is below 10 €/month, ideally free. The operator already has Neon, Railway and Vercel accounts. The API is ASP.NET Core with a background worker (ADR-009) and SSE (ADR-010); the database needs pgvector.

## Alternatives considered

### Option A — Desktop as origin through Cloudflare Tunnel

- Benefits: zero cost; notes stay at home; local inference.
- Costs/risks: the desktop must be on during play; home uptime becomes production uptime.

### Option B — Railway API, Vercel web app, Neon PostgreSQL

- Benefits: always available; each piece on a platform the operator already uses; Neon free tier includes pgvector.
- Costs/risks: three platforms; Railway Hobby costs about 5 $/month; platform-provided URLs can bypass Access unless closed.

### Option C — Railway for API and web, Neon PostgreSQL

- Benefits: one fewer platform.
- Costs/risks: serving static Angular from a container uses Railway resources the free Vercel plan covers.

### Option D — AWS Amplify for the web app

- Benefits: newer platform benefits.
- Costs/risks: does not host the .NET API, so it adds a platform without removing one.

## Decision

Use **Railway** for the API container, **Vercel** for the static Angular build and **Neon** for PostgreSQL, with Cloudflare Access in front of both public hostnames, because it keeps the installation available away from home within the budget on accounts the operator already has.

## Proposed design

```text
Laptop browser
   ↓ HTTPS
Cloudflare (DNS proxy + Access: email allowlist, OTP)
   ├─ app hostname → Vercel (Angular static build)
   └─ api hostname → Railway (ASP.NET Core API + ingestion worker)
                         ├─ Neon PostgreSQL + pgvector (pooled connection; direct one for migrations)
                         └─ Cloudflare Workers AI (ADR-013)
```

- The API validates the Cloudflare Access JWT (`Cf-Access-Jwt-Assertion`) on every request outside Development and rejects requests without a valid token, so Railway's own URL cannot bypass Access (ADR-002).
- Vercel Deployment Protection closes `*.vercel.app` URLs; only the custom hostname behind Access serves the app.
- One API instance, as ADR-009 and ADR-010 assume.
- The ingestion worker must not keep Neon awake with constant polling; its idle behaviour is checked in block 08.
- EF migrations use Neon's direct connection string and the API its pooled one; check Npgsql prepared statements against transaction pooling, and Neon storage limits against embedding volume.
- Resources and secrets are created by the maintainer in an assisted flow using the Railway and Vercel plugins; exposure to the Internet needs the maintainer's explicit approval (`conventions/autonomous-delivery.md`).

## Consequences

### Positive

- Available from any device the operator allows.
- Expected cost: about 5 $/month for Railway, 0 for Vercel and Neon free tiers.

### Negative / accepted trade-offs

- Three platforms to configure and monitor.
- Origin protection relies on JWT validation in the API instead of a tunnel.
- Neon free-tier storage and compute limits bound the corpus and embeddings.

## Impact on previous decisions

- Implements ADR-002 with the "origin validates the Access token" path instead of Cloudflare Tunnel.
- Formalizes the Neon candidate in `11`.

## Success criterion

- The US-07 smoke checks pass and are recorded in `09`.
- Monthly hosting cost stays within the budget in `09`.

## Future review

Review when cost exceeds the budget, when Neon limits are reached, or when a second API instance becomes necessary.

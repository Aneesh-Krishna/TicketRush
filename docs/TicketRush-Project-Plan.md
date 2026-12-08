# TicketRush: A High-Demand Event Ticketing Platform (.NET Backend)

A single project for learning end-to-end .NET backend development and preparing for **3+ year .NET backend interviews** at large companies (coding, system design, low-level design, C# internals and behavioral rounds).


## Why this project

"Design Ticketmaster/BookMyShow" is one of the most common system design questions at large companies. It also forces you to solve hard backend problems you can't skip:

- A thousand users try to buy the same 50 seats in 10 seconds.
- A payment succeeds but your service crashes before it confirms the booking.
- A cache entry expires during a flash sale.
- A user asks the support bot "where is my ticket?" and the bot must not leak someone else's booking.

CRUD projects never put you in those spots, and they're what interviewers dig into.

---

## How to use this plan (the rules that make it foolproof)

Most side projects fail for three reasons: scope creep, no proof of what was learned, and stalling at the hardest part. These rules guard against all three.

1. **Every phase has a "Done when" test.** You don't move on until it passes and is automated in CI. No test, not done.
2. **Every phase produces interview artifacts:** at least 1 ADR, 1 measured number, 1 failure-journal entry. Templates are in the [Interview kit](#interview-kit).
3. **Build vertically, not horizontally.** Get one thin flow (browse → hold → pay → ticket) working end to end before polishing any single module.
4. **Time-box.** If a task overruns its budget by 50%, cut scope, write down why in the ADR log and move on. Knowing what you cut and why is itself an interview answer.
5. **Follow the minimum interview-ready path first** (see [Timeline](#timeline-and-scope-cuts)). Everything after it is a bonus.
6. **Explain before you add.** Before adding any library, write two lines: what problem it solves and what you'd use without it. If you can't, don't add it.
7. **Weekly review (30 min):** update the checklist, the metrics log and the failure journal, check the slow-query report (see [Continuous query optimization](#continuous-query-optimization-every-phase-not-a-one-off)), and answer 3 questions from the question bank out loud without notes.

---

## Backend best practices: coverage map

Every practice below is built (not just mentioned) somewhere in this plan. Use this table to find where, and to check nothing is missing before an interview.

| Practice area | What you build | Where in this plan | Phase |
|---|---|---|---|
| API design | REST conventions, versioning, ProblemDetails, idempotency keys, ETags, keyset pagination, OpenAPI | Tech stack, Phase 1 | 1 |
| Authentication & SSO | Identity, JWT + rotating refresh tokens, Google OIDC, OTP, cookies via BFF, OAuth client credentials | Authentication design | 1, 5 |
| Security | OWASP API Top 10 controls, headers, CORS, secrets, encryption, audit log, supply-chain scanning, threat model, DAST | **Security playbook** | 1, 3, 11 |
| Caching (Redis) | Cache-aside with `HybridCache`, output caching, ETags, edge micro-caching, stampede/hot-key/penetration handling, Redis roles, eviction, persistence, failover | **Caching playbook** + **Redis done properly** | 4, 7 |
| Load balancing (Nginx) | Nginx in front of 3+ API instances, algorithms, health checks, TLS, forwarded headers, sticky sessions vs WebSockets, canary/blue-green, Gateway API in k8s | **Load balancing playbook** | 4, 7, 9 |
| Database optimization | Indexing, query plans, N+1 guards, EF/Dapper tuning, pooling, replicas, partitioning, continuous query optimization | **Database playbook** | 1–4, ongoing |
| Data safety | Backups, point-in-time recovery, restore drills, least-privilege DB roles, retention, GDPR export/delete | **Backups, recovery and data safety** | 4 |
| Concurrency | Layered seat holds, optimistic/pessimistic locking, deadlocks, isolation levels | Concurrency design | 2 |
| Reliable messaging | Outbox/inbox, idempotent consumers, DLQ, ordering, versioning, sagas | Microservices playbook | 3 |
| Resilience | Timeouts, retries with jitter, circuit breakers, bulkheads, retry budgets, load shedding, graceful degradation | Microservices playbook | 3, 5 |
| Rate limiting & abuse | Edge limits in Nginx, distributed per-user limits in Redis, waiting room, bot scoring | Load balancing playbook, Phase 7 | 7 |
| Scalability | Stateless instances, horizontal scaling, autoscaling (HPA/KEDA), CQRS read models, capacity tests | Scalability checklist | 4, 9 |
| Microservices | Strangler fig, database per service, gRPC + events, gateway/BFF, contract tests, independent deploys | Microservices playbook | 5, 9 |
| Observability | Structured logs, correlation IDs, distributed tracing, custom metrics, SLOs, alerts, diagnostics tools | Phase 8 | 1, 8 |
| Testing | Unit, integration (Testcontainers), concurrency, contract, architecture, security, load, chaos, AI evals | Testing strategy | all |
| CI/CD & supply chain | Per-service pipelines, NuGet audit, Dependabot, CodeQL, secret scanning, Trivy, SBOM | Phase 0, 1, 5 | 0–5 |
| Configuration & secrets | Options validation, user secrets, Key Vault, managed identity, feature flags | Tech stack, Phase 10 | 1, 10 |
| Containers, orchestration, cloud | Docker, Compose, Kubernetes, Helm, Azure Container Apps, Terraform | Phases 4, 5, 9, 10 | 4–10 |
| .NET performance | Allocation-aware code, async correctness, GC tuning, BenchmarkDotNet, `dotnet-*` tools | C# internals labs | ongoing |
| Decision records | ADRs, metrics log, failure journal | Interview kit | all |

**Deliberately design-only** (whiteboard them, don't build them; say so if asked): multi-region active-active, database sharding, event sourcing, GraphQL, a full service mesh, a CDN in front of the system. Each is either too expensive to run locally or would add a tool you can't justify at this scale, which is itself a good interview answer.

---

## Core domain

- **Organizers** create venues, seat maps, events and pricing tiers.
- **Users** search events (keyword + natural language), view live seat availability, hold seats for 10 minutes, pay and get a ticket with a signed QR code.
- **Flash sales** open at a fixed time and send traffic through a virtual waiting room.
- **Payments** go through a mock gateway you build yourself. It's async, sends webhooks, and is slow, fails or duplicates on purpose.
- **Notifications** send email or SMS (simulated), and **check-in** validates the QR code at the venue (works offline with signature verification).
- **AI assistant** answers support questions about events and the user's own bookings, and powers semantic search ("jazz concerts near me this weekend under $50").

### Non-functional requirements (write these down first; they drive every design decision)

| Requirement | Target |
|---|---|
| Correctness | Zero double-booked seats, ever. Zero "charged but no ticket" after reconciliation. |
| Seat map read latency | p95 < 50 ms (cached), p99 < 150 ms |
| Hold seat latency | p95 < 150 ms under 5k concurrent virtual users |
| Availability | Browsing survives Redis loss (degraded); booking may pause but never corrupts data |
| Hold TTL | 10 minutes, enforced server-side |
| Consistency | Bookings and payments: strong (Postgres is the source of truth). Seat map display, search: eventual (seconds) |
| Scale assumptions (design, not build) | 10M registered users, 1M users hitting one flash sale, 50k seats in the hot event |

### Back-of-envelope numbers (practice saying these out loud)

- 1M users polling a seat map every 5 s = **200k RPS of reads** → why you push updates (SignalR) and cache aggressively instead of polling the DB.
- 50k seats sold in ~2 minutes ≈ **400 writes/s** on one event → one Postgres primary handles it; the hard part is contention on hot rows, not raw throughput.
- Seat map payload: 50k seats × ~20 bytes ≈ 1 MB → send sections/deltas, compress, and cache by version.
- Waiting room: admit ~500 users/s so the booking path stays under its tested capacity.

---

## Architecture: modular monolith → microservices (the migration is the showcase)

The end state is a **full microservices system**: 6 independently deployable services, each with its own database, behind a gateway, on Kubernetes. You get there the way real companies do. Start as a **modular monolith** with strict boundaries, get it correct and measured, then extract services one by one with the **strangler fig** pattern, measuring what each split costs and gains.

This path gives you two stories interviewers want from a 3+ year candidate: "I designed boundaries that made extraction cheap", and "here's what microservices actually cost us (latency, consistency, ops) and how we handled it." Building microservices from day one would skip both.

| Service (end state) | Responsibility | Owns data | Talks to others via |
|---|---|---|---|
| Identity | Email/password signup and login, Google sign-in via OpenID Connect, account linking, JWT and refresh tokens (rotation + reuse detection), roles, policies; OAuth server for service-to-service tokens | `identity_db` | Issues tokens; publishes `UserRegistered` |
| Catalog | Events, venues, seat maps, pricing tiers (read-heavy, so caching matters most here) | `catalog_db` | Publishes `EventPublished`, `EventUpdated`; gRPC read API |
| Booking/Inventory | Seat holds, bookings, tickets: the concurrency-critical core | `booking_db` | Consumes Catalog events (local read copy); saga orchestrator; publishes `BookingConfirmed` etc. |
| Payments | Mock gateway integration, webhooks, refunds, double-entry ledger, reconciliation | `payments_db` | Commands/events over RabbitMQ only |
| Notifications | Email/SMS consumers, retries, dead-letter queue, templates | `notifications_db` | Consumes events only (no inbound sync calls) |
| Search + AI | Hybrid search (FTS + pgvector), embeddings pipeline, RAG assistant, MCP server | `search_db` (a read model built from events) | Consumes Catalog events; calls Booking via gRPC for the assistant's tools |
| Gateway / BFF | YARP reverse proxy, auth offload, rate limiting, request aggregation for the frontend | none | HTTP to services |
| Mock payment gateway | External system you build to misbehave on purpose | own store | Webhooks to Payments |

During the monolith phases these are modules in one process with one schema each. Phase 5 extracts Payments and Notifications, Phase 6 builds Search + AI as a new service, and after Phase 9 each is its own deployable with its own database (separate Postgres databases on one server locally; the design allows separate servers).

### Boundary rules (enforce them with tests, not discipline)

- Each module has `Module.Api` (public contracts) and internal implementation. Other modules may reference **only** `*.Contracts`.
- No cross-schema joins and no shared `DbContext`. If Booking needs an event's name, it stores a copy (from an event) or calls Catalog's contract.
- In-process **domain events** inside a module; **integration events** via the outbox between modules.
- Add **architecture tests** (`NetArchTest.Rules` or `ArchUnitNET`) that fail CI when a boundary is crossed.
- **Design for extraction from day one:** cross-module integration events go through RabbitMQ even inside the monolith (not an in-memory bus), and synchronous cross-module calls go through an interface in `*.Contracts` that can later be swapped for a gRPC client without changing callers. Each module registers itself through one `AddXxxModule()` / `MapXxxEndpoints()` pair, so moving it into its own host is mostly a copy.

### Source of truth and consistency (the most important design decision)

- **Postgres is the only source of truth for seat state.** Redis holds are a fast pre-filter and a load shield; if Redis disagrees with Postgres, Postgres wins.
- Seat state lives in one table: `booking.seat_inventory(event_id, seat_id, status, hold_id, held_until, version)`.
- Every write path must be safe even if Redis is down, a message is delivered twice, or the process dies between any two lines.

---

## Feature map: what you're building and how

The user journey, in order. Each feature names the service that owns it, how it's built, and the phase that builds it.

| # | Feature | Owner | How it's built | Phase |
|---|---|---|---|---|
| 1 | **Sign up / sign in**: email + password, Google, OTP; linked accounts; roles | Identity | ASP.NET Core Identity on Postgres; OIDC (code + PKCE) via `AddOpenIdConnect`; own JWT + rotating refresh tokens; bearer or HttpOnly cookies via the BFF; OpenIddict client credentials for services | 1, 5 |
| 2 | **Markets, venues, events, pricing** for organizers | Catalog | Minimal APIs, FluentValidation, ProblemDetails, versioning; resource-based authorization; `If-Match` ETags; market middleware + EF global query filters + feature flags; changes published as events via the outbox | 1 |
| 3 | **Search**: keyword with typo tolerance, plus natural language | Search + AI | Read model built from Catalog events; Postgres FTS (GIN) + `pg_trgm`; pgvector (HNSW) embeddings; Reciprocal Rank Fusion; LLM → validated structured filters; keyword-only fallback | 6 |
| 4 | **Event page + live seat map** | Catalog + Booking | Gateway BFF composes one response; `HybridCache` with tag invalidation; output caching + ETags; CQRS seat-map read model with versioned keys; SignalR deltas over a Redis backplane; Dapper + covering indexes on the hot path | 4, 7, 9 |
| 5 | **Flash sale**: waiting room, fair admission, bot throttling | Gateway + Redis | Redis sorted-set queue, N admissions/s, signed admission tokens; rate limiting middleware (token bucket, stricter on holds, `429` + `Retry-After`); scheduled opening + cache warm-up; load shedding | 7 |
| 6 | **Hold seats** for 10 minutes, never double-sold | Booking | Redis Lua `SET NX PX` pre-filter → conditional `UPDATE` in Postgres (source of truth) → `xmin` state machine → unique constraint; `Idempotency-Key`; expiry `BackgroundService` with `ExecuteUpdate` + `SKIP LOCKED`; three locking strategies benchmarked | 2 |
| 7 | **Pay**, with refunds when anything goes wrong | Payments (SQL Server) | Controllers; `IPaymentGateway` (Stripe test mode + chaos mock); HMAC-verified, deduplicated webhooks per market; orchestrated saga with compensation; outbox/inbox; double-entry ledger + reconciliation; Polly resilience | 3, 5 |
| 8 | **Ticket + notifications**: email/SMS with QR, reminders | Notifications | Event consumers only; retries → DLQ → replay tool; SendGrid/Twilio sandbox adapters; Hangfire reminders; Azure Functions blob trigger for PDFs | 3, 5, 10 |
| 9 | **Check-in** at the venue, works offline | Booking | Ed25519-signed QR payload verified with the public key; single-use check-in record | 3 |
| 10 | **Support assistant**: "where's my ticket?", refund requests | Search + AI | RAG + tool calling via `IChatClient`; authorization inside tools; SSE streaming with `IAsyncEnumerable`; PII redaction, token budgets, evals in CI; MCP server | 6 |
| 11 | **Cancellations and refunds** | Booking + Payments | Saga compensation (release seats, refund), idempotent and semantic | 3 |

**Behind every feature:** RabbitMQ/Service Bus messaging, gRPC for the few sync calls, OpenTelemetry tracing across everything, the continuous query optimization loop, Testcontainers-based tests, and the platform path Aspire → Docker → Kubernetes → Azure Container Apps.

---

## Tech stack (.NET 10 LTS)

| Area | Choice |
|---|---|
| API | **ASP.NET Core Web API** in both styles: **Controllers** (`[ApiController]`, model binding, filters, attribute routing) for Booking and Payments, the style most companies and your resume use; **Minimal APIs** (endpoint filters, `TypedResults`, route groups) for Catalog, Search and Notifications. API versioning (`Asp.Versioning`), ProblemDetails, FluentValidation. OpenAPI via `Microsoft.AspNetCore.OpenApi` + Scalar, and Swashbuckle on one service so you can explain why the .NET 9+ templates dropped it |
| Architecture | Vertical slices inside modules, a hand-written command/query dispatcher (or Wolverine), Result pattern for expected failures, Options pattern with validation on start |
| Database | **PostgreSQL 17+** for most services: one schema per module in the monolith, then **one database per service** after the split; full-text search and vectors via `pgvector`. **SQL Server 2022 (container) / Azure SQL for Payments**, chosen per service, which is a real microservices argument and keeps your SQL Server skills sharp (`rowversion`, `READ_COMMITTED_SNAPSHOT`, Query Store, actual execution plans, filtered and columnstore indexes). Redis is a cache and lock store, not a database. |
| Data access | EF Core 10 with Npgsql. Dapper on 1–2 hot read paths, compared against EF with BenchmarkDotNet and k6. PgBouncer for pooling (Phase 4). |
| Auth | ASP.NET Core Identity (users, password hashing, lockout, email confirmation) + Google sign-in through the generic `AddOpenIdConnect` handler (so the OIDC flow is visible, not hidden behind `AddGoogle`). The API issues its own JWTs. OpenIddict turns Identity into an OAuth 2.0 server for service-to-service tokens (client credentials) in Phase 5. |
| Service-to-service | gRPC (`Grpc.AspNetCore`, `Grpc.Net.ClientFactory`) for internal synchronous calls; HTTP/JSON only at the edge. RabbitMQ for everything that can be async. |
| Gateway | YARP (routing, auth offload, rate limiting, response aggregation as a BFF) |
| Contract testing | PactNet (consumer-driven contracts for HTTP/gRPC), Verify snapshots + a schema registry folder for message contracts |
| Load balancing / edge | **Nginx** as reverse proxy and L7 load balancer in front of 3+ app instances from Phase 4 (TLS, HTTP/2, algorithms, health checks, micro-caching, edge rate limits); YARP behind it as the application gateway from Phase 5 |
| Platform | Docker, Kubernetes (kind locally), Helm charts, KEDA (autoscale consumers on queue length), HPA (autoscale APIs on CPU/RPS), **Gateway API with NGINX Gateway Fabric** (the community ingress-nginx controller was retired in 2026); Aspire can generate manifests to start from |
| Security tooling | NuGet audit, Dependabot, CodeQL, gitleaks, Trivy, OWASP ZAP; Data Protection keys persisted to Redis |
| Caching | `HybridCache` (L1 in-memory + L2 Redis), Output Caching, ETags / `If-None-Match`, `Cache-Control` headers, Nginx micro-caching; Redis split into a cache instance and a coordination instance |
| Messaging | RabbitMQ, with MassTransit v8 or Wolverine (pick one, ADR it) |
| Resilience | `Microsoft.Extensions.Http.Resilience` (Polly v8): retries with jitter, circuit breakers, timeouts, hedging |
| Background jobs | `BackgroundService` / `IHostedService` + `System.Threading.Channels` for in-process work; **Hangfire** (Postgres storage, dashboard) for persistent and scheduled jobs (reminders, reports); one **Azure Functions isolated-worker** app for timer and blob-triggered jobs in the Azure phase. Know when you'd pick Quartz.NET instead. |
| Payments integration | `IPaymentGateway` with two adapters: the **mock gateway** (chaos testing) and **Stripe test mode** (Checkout Sessions, webhooks with signature verification, refunds). Same idea as your Stripe migration, now with full chaos testing around it. |
| Multi-tenancy | **Markets** (for example IN, UK, US) as tenants: per-market currency, tax, Stripe account and webhook secret, resolved per request; EF Core global query filters by market; per-market feature flags with `Microsoft.FeatureManagement` |
| Real-time | SignalR for live seat maps, Redis backplane |
| AI | `Microsoft.Extensions.AI` (`IChatClient`, `IEmbeddingGenerator`) as the abstraction; Ollama locally, a hosted model (Claude / Azure OpenAI) behind the same interface; `ModelContextProtocol` C# SDK for the MCP server |
| Observability | Serilog (structured logs), OpenTelemetry (traces, metrics, logs), Aspire dashboard locally; Seq, Grafana/Prometheus, Jaeger/Tempo |
| Diagnostics | `dotnet-counters`, `dotnet-trace`, `dotnet-dump`, `dotnet-gcdump` (you'll use each at least once; see the C# internals labs) |
| Local orchestration | .NET Aspire AppHost from Phase 0 (Postgres, Redis, RabbitMQ, Seq, the app) for day-to-day development. Docker Compose from Phase 4 for production-like runs: Nginx in front of 3 Api instances, two Redis instances, backups; extended with each extracted service from Phase 5. |
| Testing | xUnit v3, Testcontainers (real Postgres/Redis/RabbitMQ), `WebApplicationFactory`, Shouldly or plain asserts, Verify (snapshot tests for contracts), NetArchTest, k6 load tests, BenchmarkDotNet |
| Code quality | Nullable enabled, warnings as errors, .NET analyzers, `Directory.Build.props`, Central Package Management, `.editorconfig` |
| CI/CD | GitHub Actions from day one; after the split, **one pipeline per service** (path filters) so each deploys independently; image scanning (Trivy), SBOM. Know the Azure DevOps YAML equivalents (stages, environments, approvals). |
| Cloud (Phase 10) | Azure via **Terraform**: Container Apps, Azure Database for PostgreSQL Flexible Server, Azure SQL, Azure Cache for Redis, Service Bus (swapped in for RabbitMQ through the messaging abstraction), Key Vault + managed identity, Application Insights, Blob Storage, Functions (isolated worker) |

> **Why PostgreSQL (write this as an ADR):** it's free, runs the same in Docker and in every cloud, and one engine covers relational data, JSONB, full-text search and vectors, so you learn indexing and tuning deeply on one system instead of shallowly on four. MVCC, `xmin`, `SKIP LOCKED` and partial indexes are exactly what the booking problem needs. Be ready to compare it with SQL Server (common in .NET shops: row versioning with `rowversion`, `READ_COMMITTED_SNAPSHOT`, filtered indexes are the equivalents) and to say when you'd add something else: OpenSearch for heavy search, a dedicated vector DB at very large scale, a key-value store like DynamoDB/Cosmos for global low-latency reads.

> **Licensing note (an interview question in itself, "how do you evaluate dependencies?"):** MassTransit v9, MediatR, AutoMapper and FluentAssertions v8 moved to commercial licenses. Pin MassTransit v8 or use Wolverine, write your own small dispatcher instead of MediatR, map by hand instead of AutoMapper, and use Shouldly or plain asserts instead of FluentAssertions. Write an ADR on this.

---

## Database playbook

You'll be asked "this query is slow, walk me through it" in almost every senior loop. Use TicketRush to practice every item below, and save `EXPLAIN (ANALYZE, BUFFERS)` output before and after in `docs/perf/`.

### Indexing (implement each one on purpose)

| Index type | Where in TicketRush | Why |
|---|---|---|
| Composite B-tree | `events(status, starts_at)` | Column order matters: equality first, then range |
| Covering (`INCLUDE`) | `seat_inventory(event_id) INCLUDE (seat_id, status)` | Index-only scans for the seat map |
| Partial | `seat_inventory(held_until) WHERE status = 'Held'` | Hold-expiry job scans only held rows; tiny index |
| Unique | `tickets(event_id, seat_id)`, `idempotency_keys(key)`, `processed_webhooks(provider_event_id)` | The final correctness guard |
| GIN | `events.search_vector` (tsvector), JSONB attributes | Full-text search, JSONB containment |
| HNSW (pgvector) | `event_embeddings.embedding` | Approximate nearest neighbour for semantic search |
| BRIN | `ledger_entries(created_at)` on a large append-only table | Tiny index for time-ordered data |

Also learn: why an index on a low-cardinality column alone is useless, why `LIKE '%x%'` can't use a B-tree (use `pg_trgm`), function-based indexes (`lower(email)`), and the write cost of every extra index.

### Query and EF Core practice

- [ ] Find and fix an **N+1** (log EF commands, then fix with projection or `Include` / `AsSplitQuery`).
- [ ] `AsNoTracking` on reads; **projections to DTOs** instead of loading entities.
- [ ] `ExecuteUpdate` / `ExecuteDelete` for bulk changes (hold expiry) and compare with load-modify-save.
- [ ] **Compiled queries** for the hottest EF query; measure the difference.
- [ ] **Keyset pagination** vs offset on 1M rows: show the plan and timings for page 1 and page 10,000.
- [ ] Turn on `pg_stat_statements`, find the top 5 queries by total time, and fix one.
- [ ] Turn on `auto_explain` with a slow-query threshold in dev.

### Transactions and concurrency in the database

- [ ] Know the isolation levels (Read Committed, Repeatable Read, Serializable) and **demonstrate a lost update** under Read Committed, then fix it three ways: conditional `UPDATE ... WHERE`, optimistic concurrency (`xmin`), and `SELECT ... FOR UPDATE`.
- [ ] Reproduce a **deadlock** on purpose (two transactions holding seats in opposite orders), read the Postgres log, then fix it by always locking seats in sorted order.
- [ ] Use `FOR UPDATE SKIP LOCKED` for a "best available seats" picker and for the outbox poller.

### Continuous query optimization (every phase, not a one-off)

Phase 4 is where you do the deep tuning, but queries regress every time you add a feature. Set this loop up in Phase 1 and keep it running until the end.

**Always on (set up in Phase 1):**
- [x] `pg_stat_statements` enabled in the Postgres container; `auto_explain` logging plans for queries over 50 ms in dev/test.
- [x] EF Core logs any command over a threshold as a warning (a `DbCommandInterceptor`), with the endpoint and trace ID attached, so slow SQL shows up in Seq and in traces. (`SlowCommandInterceptor`, `Database:SlowCommandThresholdMs`; the endpoint comes from the query's `TagWith("Module.Feature")` and the trace.)
- [ ] A metric for DB query duration per endpoint (OpenTelemetry Npgsql instrumentation) on the Grafana dashboard.

**Guards in CI (Phase 2 onward):**
- [ ] **Query-count tests:** integration tests assert the number of SQL commands per key endpoint (for example, "seat map = 1 query", "my bookings = 2 queries"). An N+1 fails the build.
- [ ] **Plan tests for hot queries:** run `EXPLAIN (FORMAT JSON)` on 5–10 critical queries against seeded data and fail if a `Seq Scan` appears on a large table or the expected index isn't used.
- [ ] **Performance budget:** a short k6 smoke run in CI (or nightly) with thresholds (for example, hold p95 < 150 ms); failing the threshold fails the job.
- [ ] **Migration review checklist:** every migration that adds a query pattern or column says which index supports it; new indexes on big tables use `CREATE INDEX CONCURRENTLY`.

**Recurring review (weekly, 15 minutes):**
- [ ] Look at the top 10 queries by total time and by mean time in `pg_stat_statements`; pick one to improve or write down why it's fine.
- [ ] Check for unused indexes (`pg_stat_user_indexes.idx_scan = 0`) and duplicate indexes; drop them (indexes cost writes).
- [ ] Check table bloat and autovacuum activity on hot tables (`seat_inventory`, `outbox`); tune per-table autovacuum settings if needed.
- [ ] Reset `pg_stat_statements` after each review so the next one shows fresh data, and log any change in `docs/perf/metrics.md`.

**Interview angle:** "How do you stop performance regressions?" Your answer: observe (pg_stat_statements, slow-query logs, traces), guard (query-count and plan tests, perf budgets in CI), review (weekly top-N), and measure every fix.

### Scaling the database (implement some, design the rest)

- [ ] Connection pooling: Npgsql pool settings, then PgBouncer in transaction mode (and what breaks: prepared statements, session state).
- [ ] Read replica (simulated with a streaming replica in Docker): route queries with a read-only `DbContext`, and handle **read-your-writes** after booking.
- [ ] Table **partitioning** of `ledger_entries` / `notifications` by month; drop old partitions instead of deleting rows.
- [ ] **Zero-downtime migrations**: expand → migrate data → contract; `CREATE INDEX CONCURRENTLY`; never rename a column in one step.
- [ ] Design only (whiteboard): sharding bookings by `event_id`, hot-shard problem for one huge event, and why you'd shard by event rather than user.

### Backups, recovery and data safety

Optimization means nothing if you can lose the data. Interviewers ask "how do you back up and restore?" more often than people expect.

- [ ] **Targets first:** write down RPO (how much data you can afford to lose) and RTO (how long recovery may take) for Booking and Payments; for example RPO 5 minutes, RTO 30 minutes.
- [ ] **Backups:** nightly logical backups (`pg_dump`) plus continuous WAL archiving for **point-in-time recovery** (pgBackRest or WAL-G into a storage container); SQL Server full + transaction-log backups for Payments.
- [ ] **Restore drill:** restore last night's backup and a point-in-time to a fresh container, verify row counts and a few known bookings, and time it. A backup you've never restored is a guess. Repeat once per quarter (or in Phase 11).
- [ ] **Least-privilege database roles:** a `migrator` role that can change schema (used only by the migration job), an `app` role that can only read/write data in its own schema or database, and a `readonly` role for reporting. The app never connects as a superuser.
- [ ] **Data types that don't bite later:** money as `numeric(12,2)` (or integer minor units) plus a currency column, never `float`; timestamps as `timestamptz` stored in UTC; time-ordered GUIDs (`Guid.CreateVersion7()`) for primary keys so inserts don't fragment indexes.
- [ ] **Retention and privacy:** soft delete vs hard delete rules per table; archive or drop old partitions; a GDPR-style "export my data" and "delete my account" flow that also removes PII from read models and caches.
- [ ] **Database health monitoring:** connections in use vs max, blocked queries and lock waits (`pg_stat_activity`, `pg_locks`), buffer cache hit ratio, dead tuples and autovacuum lag, replication lag. These go on the Phase 8 dashboard.

---

## Caching playbook

| Data | Pattern | TTL / invalidation | Notes |
|---|---|---|---|
| Event details, venue | Cache-aside via `HybridCache` | 5–10 min + tag invalidation on `EventUpdated` | Stampede protection is built into `HybridCache` |
| Event listing pages | Output caching + ETag | 30–60 s, vary by query | Return `304 Not Modified` on matching ETag |
| Seat map | Versioned cache key `seatmap:{eventId}:v{version}` | Version bumps on every hold/release event | Clients get deltas over SignalR |
| Seat holds | Redis `SET NX PX` / Lua script for multi-seat | 10 min TTL | Pre-filter only; Postgres is the truth |
| User's bookings | **Not cached** | — | Must be read-your-writes; cache bugs here become support tickets |
| Embeddings of search queries | Redis | 24 h | Saves AI cost and latency |
| LLM answers to FAQ-style questions | Semantic cache (optional) | 1 h | Only for non-personal questions |

Things to implement and be able to explain:

- [ ] **Cache stampede**: reproduce it with k6 against a plain `IDistributedCache` implementation, then fix it with `HybridCache` (request coalescing). Also know: probabilistic early expiry, TTL jitter.
- [ ] **Hot key** problem: one flash-sale event read by everyone → L1 in-memory cache absorbs it; know the Redis cluster limits.
- [ ] **Cache penetration**: requests for event IDs that don't exist → cache negative results briefly.
- [ ] **Invalidation across instances**: `HybridCache` tag invalidation and/or Redis pub/sub so L1 caches on every node drop stale entries.
- [ ] **Redis down**: the app must keep serving from the DB (slower), with a circuit breaker around Redis calls.
- [ ] Explain write-through vs write-behind vs cache-aside, and why you chose cache-aside here.
- [ ] **Edge micro-caching** in Nginx (1–5 s `proxy_cache` on anonymous public GETs such as event listings) for flash-sale spikes; see the Load balancing playbook.

### Redis done properly

Using Redis is easy; running it well is what interviewers probe.

- [ ] **Client usage:** one `IConnectionMultiplexer` for the whole app (it's thread-safe and designed to be shared), async APIs only, batching/pipelining for multi-key reads, Lua scripts for operations that must be atomic across keys.
- [ ] **Two Redis roles, two instances (ADR):**
  - **Cache** (`HybridCache` L2, embeddings): `maxmemory` set, `maxmemory-policy allkeys-lru`, no persistence. Losing it only costs latency.
  - **Coordination** (seat holds, waiting room, distributed rate-limit counters, SignalR backplane): `maxmemory-policy noeviction`, AOF persistence. Evicting a hold or a queue position under memory pressure would be a correctness bug, not a performance one.
  - Eviction policy is per instance, so separate logical databases (`SELECT 1`) aren't enough.
- [ ] **Data structures chosen on purpose:** strings for cached objects, hashes for seat-section state, sorted sets for the waiting room and sliding-window rate limits, pub/sub for cross-instance invalidation, optionally HyperLogLog for unique visitors per event.
- [ ] **Key hygiene:** a naming convention (`tr:{service}:{entity}:{id}:v{n}`), a TTL on every cache key, values kept small (split the 50k-seat map by section; compress large values), no `KEYS *` in production code (use `SCAN`).
- [ ] **Persistence trade-offs:** RDB snapshots vs AOF (`everysec`); what you lose on a crash with each.
- [ ] **High availability:** Redis Sentinel for automatic failover (run it once in Phase 11 and fail over during a load test); Redis Cluster for sharding, including hash tags (`{eventId}`) so multi-key Lua scripts stay on one shard.
- [ ] **Observability:** hit ratio, evictions, memory, connected clients, `SLOWLOG`, big keys (`redis-cli --bigkeys`); alerts on evictions in the coordination instance (should always be zero).
- [ ] **Security:** ACL users with least privilege, password, TLS outside the local network, never exposed to the internet.

---

## Load balancing playbook (Nginx)

Load balancing happens at several layers. Know which tool does what and why:

| Layer | Tool | Job |
|---|---|---|
| Edge (from Phase 4) | **Nginx** | TLS termination, HTTP/2, L7 load balancing across app instances, coarse rate limits, micro-caching, compression, request size limits |
| Application gateway (from Phase 5) | **YARP** | Routing to services, JWT validation, per-user rate limits, BFF response composition. Nginx load-balances across YARP replicas. |
| Inside Kubernetes (Phase 9) | Services (L4) + **Gateway API** with NGINX Gateway Fabric | Spreading traffic across pods. The old community ingress-nginx controller was retired in March 2026, so use the Gateway API (it's also a good "how do you keep up with platform changes?" story). |
| Service to service | gRPC client-side load balancing / L7 proxy | HTTP/2 keeps long-lived connections, so an L4 balancer sends all of one client's calls to one pod. Know why and how to fix it. |
| Cloud (Phase 10) | Container Apps ingress (Envoy); Azure Front Door / Application Gateway (design) | Managed equivalents; global load balancing |

### Build these (Phase 4, extended in Phases 7 and 9)

- [ ] **Nginx in front of 3 instances of the Api** (Docker Compose under `deploy/compose/`). The Api must already be stateless for this to work, which is the point.
- [ ] **Algorithms:** run k6 against round robin, `least_conn` and `hash $request_uri consistent` with a mix of slow and fast endpoints; record the p95 difference. Know when `ip_hash` is used and why it balances badly behind corporate NAT.
- [ ] **Health checks:** passive checks in open-source Nginx (`max_fails`, `fail_timeout`); readiness endpoints in the app; know that active health checks need Nginx Plus, HAProxy, Envoy or Kubernetes probes.
- [ ] **Failover test:** kill one instance during a k6 run. GET requests are retried on another instance (`proxy_next_upstream`); POSTs are **not** retried by default because they aren't idempotent, which is exactly why your hold and payment endpoints take an `Idempotency-Key`.
- [ ] **TLS termination and HTTP/2** at Nginx, HTTP → HTTPS redirect, HSTS.
- [ ] **Forwarded headers:** `X-Forwarded-For` / `X-Forwarded-Proto` set by Nginx, and ASP.NET Core's `ForwardedHeadersMiddleware` configured with `KnownProxies`/`KnownNetworks` so client IPs (rate limiting, audit logs) and URL schemes (OIDC redirect URIs) are correct, and a client can't spoof its IP.
- [ ] **Upstream tuning:** keepalive connections to upstreams, `proxy_connect_timeout` / `proxy_read_timeout` matched to the app's own timeouts, `client_max_body_size`, response buffering on, buffering **off** for SSE (assistant streaming).
- [ ] **WebSockets and SignalR:** `Upgrade`/`Connection` headers forwarded; with WebSockets as the only transport no sticky sessions are needed; with fallback transports (long polling) you need stickiness. Know the trade-off and why Azure SignalR Service exists.
- [ ] **Compression** at one layer only (Nginx gzip/brotli or the app's response compression, not both); never compress responses that mix secrets with user input over TLS (BREACH).
- [ ] **Edge protection:** `limit_req` per IP and `limit_conn` as a coarse first line; the precise per-user limits live in the app (backed by Redis, see Phase 7).
- [ ] **Stateless proof checklist:** ASP.NET Core Data Protection keys persisted to Redis or the database (otherwise cookies and antiforgery tokens issued by instance A fail on instance B), `HybridCache` invalidation reaches every instance, background jobs run once across instances, uploads go to blob storage, not local disk.
- [ ] **Zero-downtime deploys:** rolling restart one instance at a time with readiness-based draining; a canary using `weight=` on a new version; blue/green by switching the upstream. Measure errors during each with k6.

**Be able to explain:** L4 vs L7 load balancing; algorithms and when each fits; health checks (active vs passive); sticky sessions and why to avoid them; the load balancer as a single point of failure (keepalived/VRRP pairs, cloud load balancers); global load balancing (DNS/GeoDNS, anycast, Front Door); connection draining.

---

## Authentication design: local accounts + Google SSO (OpenID Connect)

Two ways in, one identity out. Whichever way a user signs in, TicketRush issues **its own** access and refresh tokens, so the rest of the system never cares about Google.

### Local signup and login
- ASP.NET Core Identity on Postgres (`identity` schema): password hashing (PBKDF2 by default; know why not SHA-256), lockout after failed attempts, email confirmation and password reset with single-use, expiring tokens (emails go through the Notifications module).
- Login returns a short-lived access JWT (~10 min) and a refresh token (opaque, stored hashed, rotated on every use; reusing an old one revokes the whole family).
- Rate limit login, signup and reset endpoints; don't reveal whether an email exists.
- **Passwordless OTP login** (email/SMS code): hashed 6-digit code, 5-minute expiry, max attempts, per-IP and per-account rate limits, single use.
- **Two token delivery modes**, both implemented:
  - **Bearer tokens** for mobile/API clients and Scalar.
  - **HttpOnly, Secure, SameSite cookies** through the gateway acting as a BFF for the web frontend (tokens never reach JavaScript), with antiforgery protection for state-changing requests. Be able to explain XSS vs CSRF trade-offs between the two.

### Google sign-in with OpenID Connect
Use the generic `AddOpenIdConnect` handler pointed at Google's discovery document (`https://accounts.google.com/.well-known/openid-configuration`) instead of `AddGoogle`, so you configure and can explain every part of the flow.

The flow (be able to draw this):
1. Client calls `GET /auth/external/google` → API redirects to Google with `response_type=code`, `scope=openid email profile`, `state`, `nonce` and a **PKCE** `code_challenge`.
2. User signs in at Google → Google redirects back to `/signin-oidc` with an authorization code.
3. The API exchanges the code (plus `code_verifier` and client secret) at Google's token endpoint for an **ID token** (and an access token you don't need).
4. The API validates the ID token: signature against Google's JWKS, `iss`, `aud` = your client ID, `exp`, `nonce`, and `email_verified`.
5. Find the user by the external login (`provider = google`, `providerKey = sub`). Not found → create the account, or **link** it to an existing local account (only after that user proves ownership, for example by logging in with their password; never link on email match alone).
6. Issue TicketRush tokens. For a SPA, hand them over with a one-time code the frontend exchanges, not in the URL fragment.

Things to implement and test:
- [ ] `state` mismatch, wrong `nonce`, expired or wrongly-signed ID token are all rejected (tests with a fake OIDC provider, for example a small test issuer or WireMock).
- [ ] Account linking and unlinking from the profile page; a user can't remove their last sign-in method.
- [ ] A user created through Google has no password and can add one later.
- [ ] Client secret lives in user secrets / environment / Key Vault, never in `appsettings.json`.

Be able to explain:
- **OAuth 2.0 vs OpenID Connect:** OAuth 2.0 is delegated *authorization* (an access token to call an API); OIDC adds *authentication* on top (the ID token says who the user is).
- **ID token vs access token vs refresh token**, and why you never send Google's access token to your own API as proof of identity.
- **Grant types:** authorization code + PKCE (users), client credentials (service to service, Phase 5), and why implicit and password grants are deprecated.
- **PKCE, state and nonce:** what attack each one stops (code interception, CSRF, token replay).
- **JWT validation:** JWKS and key rotation, `alg` confusion attacks, clock skew, why short access-token lifetimes matter when you can't revoke JWTs.
- **Cookies vs bearer tokens** for a browser client, and the BFF (backend-for-frontend) pattern.
- **Phase 5:** run your own OAuth 2.0 / OIDC server with OpenIddict so Payments and Notifications authenticate with client credentials. That lets you explain both sides: being a relying party (Google login) and being the identity provider.

---

## Security playbook

Authentication is one part of security. This section is the full checklist, organized so you can answer "how did you secure it?" methodically.

### OWASP API Security Top 10 (2023) mapped to TicketRush

| Risk | TicketRush control | Proof (test or tool) |
|---|---|---|
| API1 Broken object level authorization (BOLA) | Every query for a booking, ticket or hold filters by the authenticated user; organizers only see their own events | Integration tests: user A requests user B's booking → 404; also through the AI assistant's tools |
| API2 Broken authentication | Identity lockout, rate-limited login/OTP/reset, short-lived JWTs, refresh rotation with reuse detection, full OIDC validation | Bad-token tests (Phase 1) |
| API3 Broken object property level authorization | Separate request/response DTOs (never bind to entities, so no mass assignment); responses never include internal fields (cost price, other users' emails) | Snapshot tests of response shapes |
| API4 Unrestricted resource consumption | Request size limits, pagination limits (max page size), timeouts, rate limits, waiting room, LLM token budgets | k6 abuse scenarios |
| API5 Broken function level authorization | Policies per endpoint group (`Organizer`, `Admin`); admin endpoints in their own group with a fallback "deny" policy | Test that every endpoint requires auth unless explicitly marked `AllowAnonymous` |
| API6 Unrestricted access to sensitive business flows | Bots buying all seats: waiting room, per-user hold limits, admission tokens, bot scoring | Flash-sale k6 test with a "bot" scenario |
| API7 Server-side request forgery | No user-supplied URLs fetched by the server; webhook targets and AI tools use allow-lists | Unit tests on the allow-list |
| API8 Security misconfiguration | Security headers, strict CORS, no stack traces in production errors, HTTPS only, containers run as non-root | OWASP ZAP baseline scan in CI |
| API9 Improper inventory management | OpenAPI is the source of truth; old API versions are deprecated with `Sunset` headers and removed; no forgotten debug endpoints | API inventory in `docs/architecture/` |
| API10 Unsafe consumption of APIs | Stripe webhooks verified by signature, LLM output validated before use, timeouts on every third-party call | Webhook and structured-output tests |

### Baseline controls (Phase 1, applied to every service later)

- [ ] **Transport and headers:** HTTPS everywhere (TLS at Nginx, HSTS), `X-Content-Type-Options: nosniff`, `Referrer-Policy`, `Content-Security-Policy` / `frame-ancestors` for any HTML (Scalar, admin pages), no `Server` header details.
- [ ] **CORS:** an explicit allow-list of origins; never `*` together with credentials.
- [ ] **Cookies:** `Secure`, `HttpOnly`, `SameSite`, plus antiforgery tokens for cookie-authenticated state changes.
- [ ] **Input:** FluentValidation at the edge, EF Core parameterized queries (raw SQL only via `FromSql` with parameters), request body size limits, file uploads (venue images) checked by size and content signature, stored in blob storage with generated names, never in the web root.
- [ ] **Errors:** ProblemDetails without stack traces or SQL in production; generic messages for auth failures (no "this email exists").
- [ ] **Authorization by default:** a fallback policy that requires an authenticated user, so a new endpoint is closed unless someone deliberately opens it.

### Secrets, keys and encryption

- [ ] **Secrets:** user secrets locally, Key Vault + managed identity in Azure, Kubernetes secrets in kind; nothing in `appsettings.json`, images or logs. CI fails if a secret is committed (gitleaks).
- [ ] **Key rotation:** JWT signing keys published via JWKS with `kid`, rotated without downtime; webhook secrets rotated with an overlap window; Data Protection key ring persisted and encrypted.
- [ ] **Encryption:** TLS in transit (including to Postgres and Redis outside localhost); managed-disk encryption at rest in Azure; **field-level AES-256-GCM** for sensitive PII (phone numbers) with envelope encryption (data key wrapped by a Key Vault key). This mirrors the credential-wallet work on your resume.
- [ ] **Passwords and codes:** Identity's PBKDF2 hashing; OTPs and refresh tokens stored hashed; optional breached-password check (Have I Been Pwned k-anonymity API).

### Supply chain and CI security

- [ ] **NuGet audit** (built into `dotnet restore`; with warnings as errors, a known-vulnerable package fails the build)
- [ ] **Dependabot** (or Renovate) for NuGet, Docker base images and GitHub Actions
- [ ] **CodeQL** static analysis on every PR
- [ ] **Secret scanning** (GitHub secret scanning + gitleaks)
- [ ] **Trivy** image scans and an SBOM per image (Phase 5); pinned, minimal base images; non-root containers; read-only root filesystem in Kubernetes
- [ ] **OWASP ZAP** baseline scan against the running system in CI (Phase 11)

### Auditing and threat modelling

- [ ] **Audit log:** security-relevant events (login, failed login, password change, role change, refund, admin actions) written to an append-only `audit` table with who/what/when/where (IP from forwarded headers); optionally hash-chained so tampering is detectable (the same idea as Confidential Ledger on your resume).
- [ ] **PII in logs:** masked by a Serilog destructuring policy; tested.
- [ ] **Threat model:** a STRIDE pass over the hold → pay → ticket flow in `docs/architecture/threat-model.md`, listing each threat, its control and its test. Revisit it after the microservices split, since new network boundaries mean new threats.
- [ ] **Service-to-service security:** see the Microservices playbook (client credentials, scoped tokens, no trusted `X-User-Id` headers, optional mTLS).

**Be able to explain:** authentication vs authorization; defence in depth (which layer stops which attack); XSS vs CSRF and how cookies vs bearer tokens change the risk; how you'd respond to a leaked secret (rotate, revoke, audit, post-mortem); why security tests live in CI, not in a one-off review.

---

## Concurrency design for seat holds (layered defence)

The goal is that any single layer can fail without causing a double booking.

1. **Waiting room** limits how many users reach the booking path at all.
2. **Rate limiter** stops a single user or bot from hammering holds.
3. **Redis pre-filter**: a Lua script does `SET NX PX` on all requested seats atomically (all or none). Rejects ~99% of losing requests without touching Postgres.
4. **Postgres conditional update (the real guard):**
   ```sql
   UPDATE booking.seat_inventory
   SET status = 'Held', hold_id = @holdId, held_until = now() + interval '10 minutes'
   WHERE event_id = @eventId
     AND seat_id = ANY(@seatIds)
     AND (status = 'Available' OR (status = 'Held' AND held_until < now()));
   -- affected rows must equal seat count, otherwise roll back
   ```
5. **Optimistic concurrency (`xmin`)** on the booking aggregate for state transitions (Held → PendingPayment → Confirmed).
6. **Unique constraint** `tickets(event_id, seat_id)` as the last line of defence.

Edge cases you must have a test for:

- [ ] Redis hold expires but the process is paused (GC, debugger) and then writes. Why Redis locks alone are unsafe; what a **fencing token** is.
- [ ] Payment webhook arrives **after** the hold expired and the seat was sold to someone else → automatic refund + notification.
- [ ] Same user double-clicks "Hold" → idempotency key returns the same hold.
- [ ] User holds seats in two tabs → max-holds-per-user rule.
- [ ] Hold-expiry job and payment confirmation race on the same booking → state machine + `xmin` resolves it; one wins, the other is a no-op.
- [ ] Redis is down → booking still works through Postgres alone (slower), and the test proves it.

**Bonus:** implement pessimistic (`FOR UPDATE`), optimistic (`xmin`) and conditional-update versions behind one interface, run the 500-parallel-requests test against each, and record throughput and failure rates. That comparison is a great interview story.

---

## Microservices playbook

Each item below is something interviewers probe when you say "I've worked with microservices." Implement the items marked *build*; be able to whiteboard the ones marked *design*.

### Decomposition and data ownership
- *build* Services follow **bounded contexts**, not technical layers or tables. Write a context map (`docs/architecture/context-map.md`) showing upstream/downstream relationships.
- *build* **Database per service**: no service reads another's tables. Enforce it with separate DB users that only have rights on their own database.
- *build* **Local read copies** instead of runtime calls: Booking keeps a `catalog_snapshot` of events and prices, updated from Catalog's events. Know the trade-off (staleness vs availability and latency).
- *build* **Strangler fig extraction**: route traffic for a module through the gateway, move the module into its own host, switch the route, delete the in-process code. Write down each step and what broke.
- *design* When **not** to split: chatty modules, shared transactions, a small team. Be able to argue that Catalog and Search could stay together.

### Communication
- *build* **Async first**: events over RabbitMQ for anything that doesn't need an immediate answer. Sync (gRPC) only where the caller is blocked on the answer (assistant tools, price check at hold time if not cached locally).
- *build* **Commands vs events**: `ChargePayment` (command, one owner, can be rejected) vs `PaymentSucceeded` (event, fact, many consumers). Different exchange/queue layouts for each.
- *build* **gRPC vs REST** benchmark for one internal call (latency, payload size, CPU); keep the numbers.
- *build* **Avoid call chains**: no request path calls more than one other service synchronously. Draw the dependency graph and keep it a tree, never a cycle.
- *build* **API composition / BFF** in the gateway for the "event page" (event + availability summary + price) instead of the frontend calling three services.

### Messaging done properly
- *build* **Outbox** in every service that publishes; **inbox** (dedupe by message ID) in every consumer.
- *build* **Competing consumers** with prefetch tuning; measure throughput at prefetch 1, 10, 50.
- *build* **Ordering**: per-booking ordering via consistent-hash exchange (or a single active consumer per partition); everywhere else, handlers tolerate out-of-order delivery using versions/sequence numbers.
- *build* **Retries → delayed retries → DLQ**, with a replay tool and an alert on DLQ depth.
- *build* **Message versioning**: additive changes only, `v2` contracts side by side when breaking, consumers ignore unknown fields. Snapshot tests catch accidental breaks.
- *build* **Backpressure**: bounded queues/prefetch, and consumers slow down instead of crashing when Postgres is slow.

### Distributed transactions and consistency
- *build* **Orchestrated saga** for booking (Hold → Charge → Confirm / Compensate) with a persisted saga state and timeouts; **choreography** for notifications. ADR on why each.
- *build* Compensations are **idempotent** and **semantic** (refund, not "delete the charge").
- *build* **Reconciliation jobs** as the safety net for anything the saga misses.
- *design* Why not 2PC; what "eventual" means in seconds for each read model; how the UI shows "processing" states honestly.

### Resilience between services
- *build* Every outgoing call has a **timeout**, a **retry with jitter** (only on idempotent/transient failures), and a **circuit breaker** (standard resilience handler).
- *build* **Bulkheads**: separate `HttpClient`/gRPC channels and concurrency limits per downstream, so slow Payments can't use up Booking's threads.
- *build* **Retry budgets**: cap retries so a struggling service isn't hit with 3× traffic (retry storms).
- *build* **Deadline propagation**: the gRPC deadline and `CancellationToken` flow from the gateway down; work stops when the caller has given up.
- *build* **Graceful degradation**: if Search is down, the event list falls back to Catalog; if AI is down, the assistant shows a support link; if Notifications is down, bookings still confirm.
- *build* **Load shedding**: return `503` with `Retry-After` early (concurrency limiter) instead of queuing forever.

### Security between services
- *build* **Zero trust inside the cluster**: every service validates JWTs; service-to-service uses **client credentials** tokens from Identity (OpenIddict) with narrow scopes (`payments.charge`).
- *build* User context passes downstream as the user's token or a signed internal token, never as a plain `X-User-Id` header that anyone could set.
- *build* Secrets from Kubernetes secrets / Key Vault, rotated without redeploying.
- *design* mTLS with a service mesh (Linkerd/Istio): what it gives you and what it costs.

### Operating microservices
- *build* **Distributed tracing** across HTTP, gRPC and RabbitMQ with one trace per user action; **correlation IDs** in every log line.
- *build* Per-service **RED dashboards** + one system-level dashboard (saga success rate, end-to-end booking latency).
- *build* **Health checks**: liveness (process alive) vs readiness (dependencies ok, warmed up); readiness fails during shutdown so traffic drains.
- *build* **Independent deployability**: each service has its own pipeline, version and Helm chart; a test proves service N can deploy while N-1 versions of others are running.
- *build* **Consumer-driven contract tests** (Pact) between gateway ↔ services and Booking ↔ Catalog gRPC, run in each provider's pipeline.
- *build* **Shared code policy**: only `BuildingBlocks` for cross-cutting plumbing (logging, telemetry, outbox); never shared domain models. ADR it, because a shared domain library is how microservices turn into a distributed monolith.
- *design* Service discovery (Kubernetes DNS vs Consul), service mesh, multi-region active-active, cell-based architecture for the hottest events.

---

## Scalability and optimization checklist (apply across all services)

Use this as a review checklist at the end of every phase. Each line should be either done, or written down as a deliberate "not needed yet, because…".

**Load balancing**
- [ ] Nginx at the edge with health checks and failover; YARP gateway replicas behind it; Gateway API in Kubernetes; gRPC load balancing handled (see Load balancing playbook).
- [ ] No sticky sessions required anywhere (WebSockets-only SignalR, shared Data Protection keys).

**Statelessness and horizontal scale**
- [ ] No in-memory state that matters: sessions, holds, waiting-room positions and SignalR groups live in Redis/Postgres, so any pod can serve any request.
- [ ] Every service runs as **3+ replicas** in the k8s setup and the load tests pass with a random pod killed mid-test.
- [ ] Autoscaling: **HPA** on CPU/RPS for APIs, **KEDA** on RabbitMQ queue length for consumers; scale-up tested with k6.
- [ ] Background jobs safe at N replicas (`SKIP LOCKED`, leases, or Quartz clustering).

**Data tier**
- [ ] Database per service, connection pooling (PgBouncer), pool size tuned to `replicas × pool ≤ DB max_connections`.
- [ ] Read replicas for read-heavy services (Catalog, Search) with read-your-writes handled.
- [ ] CQRS read models where reads and writes differ (seat-map view, "my bookings" view), built from events.
- [ ] Partitioning for large append-only tables; design for sharding Booking by `event_id`.
- [ ] Continuous query optimization loop running (see Database playbook).

**Caching and edge**
- [ ] Multi-level caching (L1 in-process, L2 Redis, HTTP caching/ETags, CDN for static and public event pages).
- [ ] Cache keys versioned; invalidation by events; stampede and hot-key protection.
- [ ] Response compression (Brotli/gzip) and pagination on every list endpoint.

**Async and throughput**
- [ ] Anything slow or non-critical leaves the request path (emails, embeddings, analytics, PDF/QR generation).
- [ ] Batching where it helps: bulk inserts for outbox publishing, batched consumer acks, `ExecuteUpdate` for bulk state changes.
- [ ] Bounded queues and backpressure everywhere; no unbounded `Task.Run` fan-out.

**Runtime efficiency (.NET-specific)**
- [ ] `async` all the way down, no sync-over-async; `CancellationToken` everywhere.
- [ ] `IHttpClientFactory` / gRPC client factory; no `new HttpClient()` per call.
- [ ] `System.Text.Json` source generation for hot DTOs; `ArrayPool`/`Span` in hot parsing paths; `LoggerMessage` source-generated logging.
- [ ] Server GC settings and container memory limits understood (`DOTNET_GCHeapHardLimit`); measure with `dotnet-counters` under load.
- [ ] Startup time and image size measured; consider ReadyToRun or Native AOT for one small service (Notifications) and record the difference.

**Protection**
- [ ] Rate limiting at the gateway (global) and per service (local); waiting room for flash sales.
- [ ] Timeouts, circuit breakers, bulkheads, retry budgets, load shedding on every network hop.
- [ ] Capacity test per service: find the RPS at which p99 breaks, write it down, and set autoscaling and rate limits from that number.

---

## AI features (scoped so they teach backend skills, not prompt tricks)

Interviewers in 2026 increasingly ask "have you integrated an LLM into a production backend?" What they want to hear about is **reliability, cost, security and evaluation**, not the prompt itself. Keep AI in its own module, behind interfaces, so the rest of the system never depends on it being up.

### Features

1. **Semantic + hybrid search**
   - When an event is created or updated, an outbox event triggers an embedding job (`IEmbeddingGenerator`) that writes to `ai.event_embeddings` (pgvector, HNSW index).
   - Search runs keyword (Postgres FTS) and vector queries in parallel and merges them with **Reciprocal Rank Fusion**.
   - Optional: the LLM turns "jazz this weekend under $50" into structured filters (date range, max price, genre) using **structured output**, validated before use.
   - Fallback: if the embedding provider is down, return keyword-only results.

2. **Support assistant (RAG + tool calling)**
   - Retrieves from FAQ/refund policy docs (chunked + embedded) and calls **tools** like `GetMyBookings`, `GetEventDetails`, `StartRefundRequest`.
   - **Authorization lives in the tools, not the prompt.** Tools receive the authenticated user ID from the server, never from the model. Write a test where a prompt-injected message asks for another user's booking and the tool refuses.
   - Streams responses with Server-Sent Events (`IAsyncEnumerable`).
   - Write actions (refund request) need explicit user confirmation outside the model.

3. **MCP server**: expose read-only tools (search events, get event details) through the `ModelContextProtocol` C# SDK so any MCP client can use TicketRush. Good conversation starter.

4. **Optional: bot/abuse scoring in the waiting room**: start with rules (request rate, device fingerprint repeats); optionally an ML.NET anomaly model. The interview value is the trade-off between false positives and fairness.

### Engineering concerns (this is what you'll actually be questioned on)

- [ ] Provider abstraction via `IChatClient` with middleware pipeline: logging, OpenTelemetry (GenAI semantic conventions), caching, rate limiting.
- [ ] **Resilience**: timeouts, retries only on retryable errors, circuit breaker, fallback answer ("I can't answer that right now; here's a link to support").
- [ ] **Cost control**: per-user daily token budget, max tokens per request, cached embeddings, metrics for tokens/request and cost/day.
- [ ] **PII**: redact emails/phones before sending to the model; don't log prompts with PII.
- [ ] **Prompt injection**: treat retrieved documents and user text as data; allow-list tools; no secrets in prompts.
- [ ] **Evals**: a golden set of ~50 questions with expected facts/tool calls, run in CI as a non-blocking job; track pass rate over time. Use `Microsoft.Extensions.AI.Evaluation` or a simple custom scorer.
- [ ] **Async processing**: embeddings are generated off the request path via the outbox + queue; reindexing is idempotent.

---

## Where each skill shows up

| Concern | Where you apply it | Interview question it prepares you for |
|---|---|---|
| **Concurrency** | Layered seat holds (Redis Lua pre-filter, conditional update, `xmin`, unique constraint) | "How do you prevent double booking?" |
| **Idempotency** | `Idempotency-Key` header on hold/booking/payment (stored response + request hash); dedupe table for webhooks; idempotent consumers | "Client retries a payment request. What happens?" |
| **Outbox / inbox** | Booking saved and event written in one transaction; consumers dedupe by message ID | "DB commit succeeded, message publish failed. Now what?" |
| **Saga / compensation** | Hold → Pay → Confirm, or Expire → Release with refund; orchestration vs choreography (ADR) | "Distributed transactions without 2PC?" |
| **Caching** | See Caching playbook | "Cache invalidation strategy? Cache stampede? Hot keys?" |
| **Database** | See Database playbook | "This query is slow. Walk me through it." "Isolation levels?" |
| **Rate limiting** | Nginx per-IP limits at the edge; distributed per-user limits in Redis (the built-in limiter is per instance); stricter on holds | "Protect the system from a bot surge?" "Rate limiting across 10 instances?" |
| **Load balancing** | Nginx in front of 3+ instances: algorithms, health checks, failover, TLS, forwarded headers, canary/blue-green; Gateway API in Kubernetes; gRPC load balancing | "How does your load balancer work? What happens when an instance dies?" |
| **Data safety** | Backups + point-in-time recovery, timed restore drills, least-privilege DB roles, retention and GDPR deletion | "How do you back up and restore? What's your RPO/RTO?" |
| **Waiting room** | Redis sorted-set queue, admits N users/s, signed admission token | "1M users hit 'Buy' at 10:00:00?" |
| **Logging** | Structured logs, correlation IDs across HTTP and messages, PII masking, log levels per environment | "How do you debug a failed request across 4 services?" |
| **Tracing/metrics** | OTel spans gateway → booking → queue → payment; custom metrics (holds/s, payment failure rate, queue depth, LLM tokens) | "How do you know the system is healthy?" |
| **Resilience** | Mock gateway slow 20% / failing 5%; retries with jitter, circuit breaker, timeouts, fallback | "Downstream dependency is flaky?" |
| **Security** | JWT + refresh rotation with reuse detection, policy authorization, BOLA tests, signed webhooks (HMAC + timestamp), signed QR codes, secrets out of code | "How do you secure service-to-service calls?" "OWASP API Top 10?" |
| **API design** | Versioning, ProblemDetails, 409 vs 422 vs 429, `If-Match` ETags for organizer edits, keyset pagination | "Design a REST API for X." |
| **Background work** | Hold expiry, scheduled event opening, notification retries with DLQ, reconciliation job | "How do you handle poison messages?" |
| **AI integration** | Hybrid search, RAG assistant with authorized tools, evals, cost budgets | "How did you make an LLM feature reliable and safe?" |
| **Performance** | BenchmarkDotNet, k6, `dotnet-counters`/`dotnet-trace` | "How did you find and fix a performance problem?" |
| **Microservices** | Strangler-fig extraction, database per service, gRPC + events, gateway/BFF, contract tests, per-service pipelines | "Monolith or microservices? How did you split it? What did it cost?" |
| **Scalability** | Stateless pods, HPA + KEDA autoscaling, CQRS read models, read replicas, multi-level caching, capacity tests | "How does this scale to 100×? Where's the bottleneck?" |
| **Distributed consistency** | Saga state, local read copies, rebuildable read models, reconciliation | "How do you keep data consistent across services?" |

---

## Roadmap (about 7 months part-time at 10–12 h/week)

Each phase lists tasks, a hard "Done when", the questions you can answer afterwards, and common traps.

### Phase 0: Groundwork (1 week)

Step-by-step instructions with the reasoning behind each step: [TicketRush-Setup-Guide.md](TicketRush-Setup-Guide.md).

- [x] Repo layout: `src/Aspire/*` (AppHost, ServiceDefaults), `src/Api` (the one host), `src/BuildingBlocks` (plumbing only), `src/Modules/<Module>/` (module + `.Contracts`), `tests/*`, `docs/adr`, `docs/architecture`, `docs/perf`, `docs/journal`, `load-tests/` (later: `src/Services/*`, `deploy/` for Dockerfiles, Helm and Terraform)
- [x] `global.json`, `Directory.Build.props` (nullable, warnings as errors, `AnalysisLevel` latest, code style enforced in build), Central Package Management, `.editorconfig`
- [x] Identity and Catalog modules with `AddXModule()` / `MapXModule()` entry points
- [x] Aspire AppHost with Postgres 17 (pgvector image, `pg_stat_statements` + `auto_explain` preloaded), Redis, RabbitMQ (management UI), Seq
- [x] Architecture tests: no module references another module's internals; Contracts don't depend on ASP.NET Core
- [x] GitHub Actions: restore, format check, build (Release), test
- [x] ADR-0001: modular monolith first; ADR-0002: vertical slices vs Clean Architecture; ADR-0003: dependency licensing

**Done when:** a fresh clone runs with one command, CI is green, and three ADRs are written.

### Phase 1: Foundation (2–3 weeks)
- [x] Identity: register, login, email confirmation, password reset, lockout (ASP.NET Core Identity on Postgres); Mailpit for local email (ADR-0007)
- [x] JWT access tokens (short-lived) + refresh tokens (rotated, stored hashed, reuse detection revokes the family), roles and policies
- [x] Google sign-in via OpenID Connect (authorization code + PKCE), account linking, tests with a fake OIDC provider
- [x] OTP login; bearer and HttpOnly-cookie token modes
- [x] Markets (tenants): market resolution middleware, per-market settings via the Options pattern, EF Core global query filter by market, feature flags per market
- [x] Continuous query optimization "always on" setup: `pg_stat_statements`, `auto_explain`, slow-command interceptor, `TagWith` per slice, `docs/perf/query-review.sql` + first baseline in `docs/perf/metrics.md`
- [x] Catalog CRUD: venues, seat maps, events, pricing tiers; organizers can edit only their own events (resource-based authorization)
- [x] EF Core migrations, one schema per module; extend the architecture tests as modules gain code
- [x] Shared integration-test fixture: one Postgres container per test run (Testcontainers), Respawn to reset data, `WebApplicationFactory`
- [x] Global exception handling (`IExceptionHandler`) + ProblemDetails; Result pattern for expected failures
- [x] FluentValidation; Options pattern with `ValidateOnStart`
- [x] Serilog + OpenTelemetry basics (Aspire gives you traces from day one), health checks (liveness vs readiness)
- [x] API versioning, OpenAPI + Scalar
- [x] Security baseline from the Security playbook: security headers, strict CORS, fallback "authenticated" policy, request size limits, PII-masking log policy, audit log table, least-privilege DB roles (`migrator` vs `app`)
- [x] CI security: NuGet audit failing on vulnerable packages, Dependabot, CodeQL, gitleaks
- [x] ADRs: 0004 logging and health, 0005 security baseline, 0006 migrator and least-privilege roles, 0007 local accounts, 0008 own ES256 JWTs and refresh families, 0009 cookie mode and OTP, 0010 OIDC handler over `AddGoogle` and linking rules, 0011 market tenancy with query filters, 0012 ownership and concurrency, 0013 EF Core directly, no repositories ([index](adr/README.md))
- [x] Phase 1 questions answered in [questions.md](questions.md)

**Done when:** every request log carries a correlation ID and trace ID, and a test proves User A cannot read or edit User B's resources (BOLA).

**Done when (also):** a user can sign up locally, sign in with Google, link both to one account, and every bad-token test (state, nonce, signature, expiry, audience) fails as expected.

**Phase 1 closed 2026-12-06.** `dotnet build -c Release` (0 warnings), `dotnet test -c Release --no-build` (913 passed, 0 failed, 0 skipped) and `dotnet format --verify-no-changes` all pass. Evidence for both "Done when" lines (all in `tests/TicketRush.IntegrationTests`):
- [x] **Correlation ID and trace ID on every request log:** `CorrelationIdTests.Request_logs_carry_correlation_and_trace_id` checks every log line of a normal request and of a failing one (500): the same correlation ID as the response header, a trace ID on every line, one trace per request. Also `Replaced_correlation_id_is_the_one_in_the_logs`.
- [x] **BOLA:** `Catalog/EventOwnershipTests`. Organizer B gets 404 for organizer A's draft and changes nothing with put, delete, publish or tier writes; "not yours" and "doesn't exist" are identical 404s; an admin who isn't the owner gets 404; anonymous gets 401, a customer 403; the owner in another market gets 404.
- [x] **Local signup, Google sign-in, linking:** `Identity/RegisterTests` + `ConfirmEmailTests` + `LoginTests` (local account); `Identity/GoogleSignInTests.First_sign_in_creates_a_passwordless_user_and_redirects_with_a_one_time_code` and `Exchanging_the_code_returns_tokens_for_the_google_user` (Google); `Link_adds_google_to_the_signed_in_user_who_can_then_sign_in_with_it` (registers and confirms a local user, links Google while signed in, then signs in with Google and gets the same `sub`); `Sign_in_never_links_to_a_local_account_on_email_alone` (the linking rule).
- [x] **Bad-token tests:** Google ID token, `GoogleSignInTests.An_invalid_id_token_is_rejected_and_creates_no_user` (wrong nonce, foreign signing key, expired, wrong audience, wrong issuer, each asserting its IdentityModel error code), plus `A_tampered_state_is_rejected_before_the_code_is_redeemed`, `A_state_from_another_browser_is_rejected` and `A_code_issued_for_another_pkce_challenge_is_refused`. Our access token, `Identity/AccessTokenTests`: expired, not yet valid, no expiry, tampered signature, tampered payload, `alg: none`, HS256 confusion, signed by another key, wrong issuer, wrong audience, all 401 without saying why.

**You can now answer:** middleware pipeline order; DI lifetimes and captive dependencies; JWT vs session; refresh token rotation; OAuth 2.0 vs OIDC; authorization code + PKCE; authentication vs authorization; liveness vs readiness.

**Traps:** generic repositories over EF (EF is already a unit of work/repository; ADR it); putting business rules in controllers.

### Phase 2: Booking core (3 weeks)
- [ ] `seat_inventory` table and the layered hold design above
- [ ] Booking aggregate + state machine (Held → PendingPayment → Confirmed / Expired / Cancelled), illegal transitions throw/return errors and are unit-tested
- [ ] `Idempotency-Key` on hold and booking endpoints
- [ ] Hold-expiry `BackgroundService` using `ExecuteUpdate` and the partial index; safe with multiple instances (`SKIP LOCKED` or leader election)
- [ ] Implement the three locking strategies behind one interface and compare them
- [ ] Deadlock reproduction and fix

**Done when:** a test fires 500 parallel requests at one seat and exactly one succeeds, on each locking strategy, with Redis on **and** off.

**You can now answer:** optimistic vs pessimistic locking; isolation levels; why Redis locks alone aren't safe; how to make a background job safe on N instances.

**Traps:** trusting Redis as the truth; using `DateTime.Now` (use `TimeProvider` so tests can control time); forgetting that `SaveChanges` without a concurrency token silently overwrites.

### Phase 3: Payments + messaging (3 weeks)
- [ ] Payments module on **SQL Server** (its own `DbContext`, `rowversion` concurrency); ADR on choosing a different database for one service
- [ ] `IPaymentGateway` with a mock adapter and a **Stripe test-mode** adapter (Checkout Sessions, refunds); one webhook endpoint that verifies signatures with the right per-market secret
- [ ] Mock payment gateway (separate project) with async webhooks, random delays, failures and duplicate/out-of-order deliveries
- [ ] HMAC-signed webhooks with timestamp to block replays; dedupe table
- [ ] Transactional outbox + idempotent consumers (inbox)
- [ ] Booking ↔ Payments ↔ Notifications talk **only** through RabbitMQ (no in-process calls), so Phase 5 can lift them out unchanged
- [ ] Saga with compensation (release seats, refund on failure); ADR on orchestration vs choreography
- [ ] Double-entry ledger in Payments; nightly **reconciliation job** that compares gateway records with bookings and fixes drift
- [ ] Notification consumers with retries (exponential backoff + jitter) and a dead-letter queue; a tool to replay DLQ messages; `INotificationSender` with a console/file adapter and SendGrid/Twilio sandbox adapters
- [ ] Hangfire for event reminders (24 h before) and a post-event report job
- [ ] Polly ordering lab: build the retry-outside vs retry-inside-circuit-breaker pipelines, show how the wrong order multiplies load on a failing dependency, and write it up (this backs the "4x amplification" bullet on your resume)
- [ ] QR ticket: signed payload (HMAC or Ed25519) so check-in can verify offline

**Done when:** a chaos test kills the app at random points mid-payment 100 times and the reconciliation report always shows zero "charged but no ticket" and zero "ticket but not charged".

**You can now answer:** outbox vs dual write; exactly-once is a myth, at-least-once + idempotency; saga vs 2PC; poison messages; message ordering.

**Traps:** publishing to RabbitMQ inside the DB transaction; idempotency keys without a stored request hash (same key, different body must be rejected).

### Phase 4: Database, caching + load balancing (4 weeks)
- [ ] Seed realistic data (1M bookings, 10k events, 50k-seat venue) with a generator
- [ ] Baseline k6 runs and save p50/p95/p99 and RPS
- [ ] Work through the **Database playbook** checklist, including **Backups, recovery and data safety** (backups, a timed restore drill, DB roles)
- [ ] Work through the **Caching playbook** checklist, including **Redis done properly** (cache vs coordination instances, eviction, persistence, monitoring)
- [ ] Dapper on the seat map read path; compare with EF (tracked, no-tracking, compiled, projected) using BenchmarkDotNet
- [ ] PgBouncer + read replica routing
- [ ] Docker Compose (`deploy/compose/`) with **Nginx in front of 3 Api instances**; work through the **Load balancing playbook** (algorithms, health checks, failover, TLS, forwarded headers, Data Protection keys in Redis, rolling and canary deploys)
- [ ] k6: 1 instance vs 3 instances behind Nginx; record how throughput and p95 change, and what stops scaling (usually the database pool)

**Done when:** before/after k6 numbers and `EXPLAIN` plans are written down in `docs/perf/` for at least 5 optimizations, a restore drill has been timed against the RPO/RTO targets, and killing one of the 3 Api instances during a k6 run causes no failed GET requests and no lost bookings.

**You can now answer:** "walk me through a slow query"; index design; keyset pagination; EF vs Dapper trade-offs; connection pooling; cache invalidation strategies; Redis eviction, persistence and failover; load balancing algorithms, health checks and sticky sessions; how you back up and restore a database.

**Traps:** optimizing without a baseline; benchmarking in Debug mode; caching personalized data under a shared key; the built-in rate limiter, Data Protection keys or in-memory caches silently behaving differently once there are 3 instances; retrying non-idempotent POSTs at the load balancer.

### Phase 5: First extraction: Payments + Notifications become services (3 weeks)
- [ ] Baseline k6 + trace of the booking flow **before** the split, so you can show the cost afterwards
- [ ] Strangler fig: put the YARP gateway in front of the monolith first, then move Payments and Notifications into their own hosts, own databases (`payments_db`, `notifications_db`), own Dockerfiles; switch routes; delete the in-process code
- [ ] Data migration from the module schemas to the new databases with no lost messages (drain the outbox, cut over, verify counts)
- [ ] Gateway: routing, JWT validation (auth offload), global rate limiting, correlation-ID injection
- [ ] Service-to-service auth: OpenIddict in Identity issues client-credentials tokens; Payments only accepts tokens with the `payments` scope
- [ ] One gRPC call (Booking → Catalog price/availability lookup) with deadlines; benchmark against HTTP/JSON
- [ ] Resilience per hop: timeouts, retries with budget, circuit breakers, bulkheads
- [ ] Per-service CI pipelines (path filters), container images (`dotnet publish /t:PublishContainer`, non-root, multi-stage), image scan
- [ ] Extend the Phase 4 Docker Compose setup with the extracted services: Nginx → YARP gateway (2 replicas) → services (used by end-to-end tests and anyone without the .NET SDK)
- [ ] Pact contract test between gateway and Payments' public endpoints; Verify snapshots for every message contract
- [ ] ADR: why these two services first (clear boundaries, async-only, different scaling and failure profiles)

**Done when:** the Phase 3 chaos test still passes across process boundaries, Payments can be redeployed during a k6 run with zero failed bookings, and you've written down the before/after latency and what the split cost.

**You can now answer:** how you extracted a service safely; database per service and data migration; sync vs async between services; service-to-service auth; gRPC vs REST; contract testing; when microservices are worth it and when they aren't.

**Traps:** a shared database "just for now"; synchronous chains (Booking → Payments → Notifications) instead of events; a shared domain library that couples deployments.

### Phase 6: Search + AI as a new service (3 weeks)

New capabilities are a natural place to start as separate services. Search + AI is built as its own service from the start, with a read model fed only by events.

- [ ] Search service with its own `search_db`, built by consuming Catalog events (idempotent, replayable: you can rebuild the whole index from an event replay)
- [ ] Postgres FTS with weighted `tsvector` + GIN; `pg_trgm` for typo tolerance
- [ ] Embedding pipeline via outbox, pgvector HNSW index, hybrid search with RRF
- [ ] Support assistant: RAG + authorized tools + streaming + PII redaction + token budget
- [ ] MCP server with read-only tools
- [ ] Eval suite in CI; dashboard for latency, tokens and cost
- [ ] Prompt-injection and BOLA tests for the assistant

**Done when:** the eval set passes ≥ 85%, the injection test can't leak another user's booking, and search still works with the AI provider turned off.

**You can now answer:** RAG architecture; embeddings and vector indexes (HNSW vs IVFFlat); making LLM calls reliable, cheap and safe; evaluating non-deterministic features.

**Traps:** calling the LLM synchronously on the hot path; letting the model choose the user ID; no fallback; a read model with no way to rebuild it.

### Phase 7: Flash sale (2 weeks)
- [ ] Virtual waiting room (Redis sorted set by arrival time, admits N users/s, signed admission token with expiry, queue position endpoint)
- [ ] Rate limiting in layers:
  - Nginx `limit_req` / `limit_conn` per IP at the edge (coarse, cheap)
  - **Distributed** per-user limits backed by the Redis coordination instance (token bucket or sliding window in a Lua script). `Microsoft.AspNetCore.RateLimiting` keeps its counters in memory per instance, so with 3 instances behind Nginx every limit is effectively 3×. Use the built-in limiter for per-instance concurrency limits and load shedding only.
  - Stricter limits on hold; `429` with `Retry-After`
- [ ] Nginx micro-caching (1–5 s) for anonymous event listings during the spike; compare origin RPS with and without it
- [ ] SignalR live seat map with Redis backplane; send deltas, not full maps
- [ ] Scheduled event opening (Quartz) and cache pre-warming before the sale starts

**Done when:** a k6 spike test of 5k virtual users stays up, p95 for hold stays under target, and nobody is double-booked.

**You can now answer:** "1M users at 10:00:00"; fairness vs throughput; rate limiting algorithms (token bucket, sliding window, leaky bucket); WebSockets at scale.

### Phase 8: Distributed observability (2 weeks)
- [ ] OpenTelemetry traces end to end across gateway, HTTP, gRPC and RabbitMQ (context propagation in message headers), one trace per booking including the saga steps
- [ ] Custom metrics: holds/s, hold conflicts, payment failure rate, outbox lag, queue depth, cache hit ratio, LLM tokens and cost
- [ ] Grafana dashboards based on RED (rate, errors, duration) and USE; SLOs with error budgets and burn-rate alerts
- [ ] Diagnostics labs: find a thread-pool starvation (sync-over-async) with `dotnet-counters`, a memory leak with `dotnet-gcdump`, a hot path with `dotnet-trace`

**Done when:** someone injects a failure (you can script it) and you find the root cause using only dashboards, traces and logs, in under 15 minutes.

**You can now answer:** logs vs metrics vs traces; SLI/SLO/SLA; how you debug production issues; how you diagnose high CPU, memory leaks and thread-pool starvation.

### Phase 9: Full split + Kubernetes platform (4 weeks)
- [ ] Extract Identity, Catalog and Booking into their own services and databases; the monolith host is gone at the end of this phase
- [ ] Booking keeps a local `catalog_snapshot` from Catalog events; measure how stale it gets under load
- [ ] CQRS read models: "my bookings" and the seat-map view, built from events
- [ ] Gateway as a BFF: aggregate the event page (Catalog + availability + price) in one call
- [ ] Kubernetes (kind): Helm chart per service, 3+ replicas, resource requests/limits, readiness/liveness/startup probes, PodDisruptionBudgets, ConfigMaps/Secrets
- [ ] Traffic in: Gateway API with NGINX Gateway Fabric (TLS, routes per service, canary by weight); gRPC load balancing between pods (headless Service + client-side round robin, or an L7 proxy), with a test showing the imbalance before the fix
- [ ] Security in the cluster: non-root, read-only root filesystem, NetworkPolicies so only the gateway can reach services and only owners can reach their databases
- [ ] Autoscaling: HPA for APIs, KEDA on queue length for consumers; demonstrate scale-up during a k6 spike and scale-down after
- [ ] Graceful shutdown: readiness fails on `SIGTERM`, in-flight requests and messages finish, then exit
- [ ] Rolling deploys with version skew: deploy a new Booking while old Payments runs (contracts must be backward compatible)
- [ ] Capacity test per service: find where p99 breaks, set autoscaling and rate limits from that number
- [ ] Optional: Native AOT for Notifications (startup time, image size, memory) and a Linkerd service mesh for mTLS

**Done when:** each service deploys from its own pipeline, a rolling deploy of any service causes zero failed requests during a k6 run, killing any one pod mid-test causes no errors visible to users, and the system autoscales under the 5k-VU spike test.

**You can now answer:** designing a microservices system end to end; database per service and data duplication; CQRS; autoscaling (HPA vs KEDA); zero-downtime deploys and version skew; Kubernetes basics; what you'd do differently next time.

**Traps:** autoscaling consumers past what Postgres can handle (pool exhaustion: check `replicas × pool size`); missing resource limits; liveness probes that check dependencies (cascading restarts).

### Phase 10: Azure deployment with Terraform (2 weeks, can run in parallel with Phase 11)

Your resume lists Azure heavily; this phase lets you talk about it with a system you designed end to end. Use free credits, keep everything in one resource group, and `terraform destroy` after each demo session to keep cost near zero.

- [ ] Terraform modules: resource group, Container Apps environment, one Container App per service, Azure Database for PostgreSQL Flexible Server, Azure SQL (Payments), Azure Cache for Redis, Service Bus, Key Vault, Application Insights + Log Analytics, Blob Storage; remote state in a storage account
- [ ] **Managed identity** everywhere (no connection-string secrets): services read Key Vault and connect to Postgres/SQL/Service Bus with Entra ID auth
- [ ] Swap RabbitMQ for **Service Bus** through the messaging abstraction (MassTransit/Wolverine transport); compare sessions, dead-lettering and duplicate detection with RabbitMQ
- [ ] **Azure Functions (isolated worker)**: a timer trigger for hold-expiry reconciliation and a blob trigger that generates ticket PDFs; compare with Hangfire and `BackgroundService`
- [ ] OpenTelemetry exporting to Application Insights (Azure Monitor distro); one KQL query per dashboard panel
- [ ] Container Apps scale rules (HTTP concurrency, Service Bus queue length = KEDA under the hood)
- [ ] Pipeline: GitHub Actions with OIDC federated credentials to Azure (no stored secrets), `terraform plan` on PR, `apply` on main with approval

**Done when:** `terraform apply` + one pipeline run brings up the whole system on Azure, the k6 smoke test passes against it, and `terraform destroy` removes everything.

**You can now answer:** App Service vs Container Apps vs AKS vs Functions; managed identity vs secrets; Service Bus vs Storage Queues vs RabbitMQ; Terraform state and drift; how you'd set up environments (dev/test/prod).

### Phase 11: Chaos + hardening (ongoing)
- [ ] Kill Redis during a sale; then fail over the coordination Redis with Sentinel during a sale
- [ ] Kill an Api instance and the gateway's replicas one at a time behind Nginx
- [ ] Restore Booking's database to a point in time and reconcile (quarterly restore drill)
- [ ] Kill RabbitMQ mid-saga
- [ ] Kill a whole service (Payments) for 5 minutes during a sale; bookings queue up and finish when it returns
- [ ] Add latency to Postgres and to one gRPC dependency (Toxiproxy); verify circuit breakers and bulkheads contain it
- [ ] Make the AI provider time out
- [ ] Fill the disk / exhaust the connection pool
- [ ] Network partition between Booking and RabbitMQ (outbox keeps everything safe)
- [ ] Security pass against the OWASP API Security Top 10 table in the Security playbook; OWASP ZAP baseline scan in CI; update the threat model
- [ ] Write down what broke and how you fixed it

---

## Testing strategy

| Layer | What | Tools |
|---|---|---|
| Unit | Domain rules, state machine, pricing, idempotency logic | xUnit v3 |
| Integration | Endpoints against real Postgres/Redis/RabbitMQ | `WebApplicationFactory` + Testcontainers + Respawn |
| Concurrency | 500 parallel holds, race between expiry and payment | xUnit + `Parallel.ForEachAsync` / `Task.WhenAll` |
| Contract | Integration event and API schemas don't break silently; consumers and providers agree | Verify snapshots, PactNet |
| End-to-end | Full booking flow across all services in containers (a few tests only) | Aspire testing host / Docker Compose + xUnit |
| Architecture | Module boundaries | NetArchTest / ArchUnitNET |
| Security | BOLA, expired/forged tokens, replayed webhooks, prompt injection, "every endpoint requires auth" | Integration tests |
| Security scanning | Vulnerable packages, leaked secrets, code-level flaws, image CVEs, running-app misconfiguration | NuGet audit, gitleaks, CodeQL, Trivy, OWASP ZAP |
| Infrastructure | Load-balancer failover, Redis failover, backup restore | k6 + `docker kill`, restore scripts |
| Load | Baselines, spike, soak | k6 |
| Micro-benchmarks | EF vs Dapper, serializers, string handling | BenchmarkDotNet |
| AI evals | Golden set of questions and expected tool calls | Custom runner / `Microsoft.Extensions.AI.Evaluation` |
| Chaos | Dependency failures | Toxiproxy, `docker kill` |

Be ready to explain: why integration tests against real dependencies beat mocking `DbContext`; how you keep tests fast (shared containers, Respawn); and how you test time-dependent code (`TimeProvider` / `FakeTimeProvider`).

---

## Interview kit

The code alone isn't what gets you hired. These habits turn the project into answers.

### 1. ADRs (`docs/adr/NNN-title.md`)

Template: **Context → Options considered → Decision → Consequences → What would make us revisit this.**

Write at least these:
1. Modular monolith before microservices
2. Vertical slices vs Clean Architecture
2a. PostgreSQL as the single database (vs SQL Server, vs adding a document/vector DB)
2b. Own JWTs after external login; generic OIDC handler instead of `AddGoogle`; account-linking rules
3. Dependency licensing (MediatR, MassTransit, AutoMapper, FluentAssertions)
4. Postgres as source of truth; Redis as pre-filter
5. Conditional update vs `xmin` vs `FOR UPDATE` for holds (with numbers)
6. Outbox vs direct publish
7. Saga orchestration vs choreography
8. Cache-aside with `HybridCache`; what is not cached and why
9. Keyset vs offset pagination
10. EF Core vs Dapper per path
11. Hybrid search with pgvector vs a dedicated vector DB
12. LLM provider abstraction, fallback and cost budget
13. Extraction order (Payments + Notifications first, then the rest) and the measured cost of each split
14. Sync (gRPC) vs async (events) per interaction
15. Shared code policy: `BuildingBlocks` only, no shared domain models
16. Service-to-service auth (client credentials vs mTLS)
17. Autoscaling strategy (HPA vs KEDA) and connection-pool limits
18. Nginx at the edge vs YARP as the gateway: which layer does what
19. Redis topology: separate cache and coordination instances, eviction and persistence per role
20. Distributed rate limiting in Redis vs the built-in per-instance limiter
21. Backup strategy and RPO/RTO targets
22. Gateway API instead of the retired ingress-nginx controller

### 2. Metrics log (`docs/perf/metrics.md`)

| Date | Change | Scenario | p50 | p95 | p99 | RPS | Error % | Notes |
|---|---|---|---|---|---|---|---|---|

Target: at least 10 rows by the end, each one a sentence you can say in an interview ("I cut seat map p95 from 480 ms to 35 ms with a covering index and HybridCache; here's the k6 report").

### 3. Failure journal (`docs/journal/`)

Template, in STAR form: **Situation → Symptom → How I investigated (tools, wrong guesses) → Root cause → Fix → How I prevent it now.** Aim for 8–10 entries; they become your behavioral answers ("tell me about a hard bug", "tell me about a time you were wrong").

### 4. System design drills

- Whiteboard TicketRush in 35 minutes: requirements → estimates → API → data model → high-level design → deep dive (holds) → scaling (sharding by `event_id`, hot events, CDN, read replicas, multi-region) → failure modes.
- Practice twice a month, timed, with a friend or recorded.
- Reuse the same patterns for neighbours: **URL shortener, rate limiter, notification system, payment system, chat, news feed, distributed job scheduler, search autocomplete.** For each, write one page mapping it to what you built.

### 5. Low-level design (machine coding) practice

Many .NET interviews include a 60–90 minute LLD round. Practice these in plain C# with tests, using TicketRush concepts:
- Seat-hold manager with TTL (in-memory, thread-safe)
- Rate limiter (token bucket + sliding window)
- LRU cache with TTL
- Booking state machine
- In-memory pub/sub with `Channel<T>`
- Parking lot / elevator / splitwise (classic ones still show up)

Focus on SOLID, testability, thread safety and naming, not frameworks.

### 6. C# and .NET internals, with labs in the repo (`labs/`)

Don't just read about these; prove each with a tiny experiment or benchmark.

| Topic | Lab |
|---|---|
| async/await state machine, `ConfigureAwait`, `ValueTask` | Decompile an async method (SharpLab); benchmark `Task` vs `ValueTask` on a cache hit |
| Sync-over-async, thread-pool starvation | `.Result` in a hot endpoint, watch `dotnet-counters` queue length grow, then fix |
| GC generations, LOH, Server vs Workstation GC | Allocate large seat maps, inspect with `dotnet-counters`/`gcdump`; switch to `ArrayPool<T>` |
| `Span<T>` / `Memory<T>` / `stackalloc` | Parse QR payloads without allocations; BenchmarkDotNet with `[MemoryDiagnoser]` |
| DI lifetimes, captive dependency | Inject a scoped `DbContext` into a singleton, watch `ValidateScopes` catch it; use `IServiceScopeFactory` in background services |
| Middleware pipeline | Write custom correlation-ID and timing middleware; explain order bugs |
| EF Core change tracking | Show tracked vs no-tracking memory and speed; `ChangeTracker.DebugView` |
| Collections and concurrency | `ConcurrentDictionary` vs `lock`; `SemaphoreSlim`; `Interlocked`; `Channel<T>` |
| `IAsyncEnumerable` and streaming | Stream large exports and AI responses |
| Records, structs, boxing, `readonly struct` | Benchmark boxing in a hot loop |
| `IHttpClientFactory` | Socket exhaustion demo with `new HttpClient()` per call |
| Cancellation | `CancellationToken` flows from HTTP request to EF and HTTP calls; test client disconnect |
| Source generators / AOT (awareness) | Logging source generator (`LoggerMessage`), `System.Text.Json` source gen |

### 7. Question bank (answer out loud weekly)

Keep a running list in `docs/questions.md` with your own 3–5 sentence answer and a link to the code. Seed list:

- How do you prevent double booking? What if Redis is down?
- A client retries a payment request. What happens, step by step?
- The DB commit succeeded but publishing the message failed. Now what?
- How does your saga recover if the process dies between "charged" and "confirmed"?
- Walk me through a slow query you fixed.
- When would you use Dapper over EF Core?
- Offset vs keyset pagination?
- Explain your cache invalidation. What's a stampede and how did you prevent it?
- How do you make a background job safe when running 3 instances?
- How do you debug a failed request across 4 services?
- What are your SLOs, and what alerts fire when they're at risk?
- How do you secure webhooks? Service-to-service calls? Refresh tokens?
- Walk me through "Sign in with Google" end to end. What do PKCE, state and nonce each protect against?
- OAuth 2.0 vs OpenID Connect? ID token vs access token?
- How do you stop query performance from regressing as the code grows?
- What happens in ASP.NET Core from socket to your endpoint?
- Explain DI lifetimes and a captive dependency bug.
- How does async/await work under the hood? What's thread-pool starvation?
- How did you make your LLM feature reliable, cheap and safe? How do you test it?
- Why a modular monolith? When would you split, and what did splitting cost you?
- How did you extract a service without downtime or lost data?
- A service needs data owned by another service. What are your options?
- How do services authenticate to each other? How does the user's identity flow downstream?
- How do you deploy one service without breaking the others (version skew, contract tests)?
- How do you avoid a distributed monolith?
- What do you autoscale on, and what stops autoscaling from overloading the database?
- One downstream service is slow. How do you stop it taking down everything else?
- L4 vs L7 load balancing? Which algorithm did you pick and why?
- An instance dies mid-request. What does the user see? Why aren't POSTs retried automatically?
- Do you need sticky sessions for SignalR? What breaks when you add a second instance? (Data Protection keys, in-memory rate limits, in-memory caches)
- Which Redis eviction policy do you use, and what happens if Redis runs out of memory?
- How do you rate limit accurately across many instances?
- How do you back up the database, and when did you last test a restore?
- Walk me through the OWASP API Top 10 for your system.
- A secret was committed to the repo. What do you do?
- What would you change to handle 100× the traffic?
- Tell me about a bug that took you the longest to find.
- Tell me about a technical decision you'd make differently now.

### 8. The C#/.NET topics this project lets you discuss with evidence

These count only once you've built them and written them up (ADR, metrics log or journal entry). Tick them off as you go.

- **C# language and runtime:** async/await internals, `Task` vs `ValueTask`, `ConfigureAwait`, sync-over-async and thread-pool starvation; value vs reference types, boxing, records, `readonly struct`; `Span<T>`, `Memory<T>`, `ArrayPool<T>`; GC generations, LOH, Server GC and container limits; `IEnumerable` vs `IQueryable` vs `IAsyncEnumerable`; thread safety (`lock`, `SemaphoreSlim`, `Interlocked`, `ConcurrentDictionary`, `Channel<T>`); cancellation; `IAsyncDisposable`; nullable reference types; source generators
- **ASP.NET Core Web API:** request pipeline from Kestrel to endpoint; middleware vs filters vs endpoint filters; Controllers vs Minimal APIs; DI lifetimes, captive dependencies, keyed services; configuration and Options; validation, ProblemDetails, `IExceptionHandler`; versioning; rate limiting, output caching, ETags; authentication and authorization (Identity, JWT, cookies, OIDC, OAuth 2.0, OpenIddict, policies, resource-based); `IHttpClientFactory`; health checks; graceful shutdown; OpenAPI; running behind a load balancer (`ForwardedHeadersMiddleware`, shared Data Protection keys, per-instance vs distributed rate limiting); security headers, CORS, antiforgery
- **EF Core and data:** change tracking, projections, N+1, split queries; migrations in production; `xmin` and `rowversion` concurrency; transactions, execution strategies, isolation levels; `ExecuteUpdate`, compiled queries, global query filters, `DbContext` pooling; EF Core vs Dapper with numbers; indexing and execution plans on Postgres and SQL Server; keyset pagination; pooling, replicas, partitioning
- **Background and distributed processing:** `BackgroundService` vs Hangfire vs Quartz vs Azure Functions; outbox/inbox, idempotent consumers, sagas, DLQs; ordering and versioning; MassTransit/Wolverine on RabbitMQ and Service Bus; gRPC vs REST
- **Resilience, caching, real-time:** Polly v8 and the standard resilience handler (and why order matters); `HybridCache`, Redis, stampedes, hot keys, event-driven invalidation; SignalR groups, `IHubContext`, Redis backplane
- **Observability and performance:** Serilog, `ILogger`, OpenTelemetry; `dotnet-counters` / `-trace` / `-dump` / `-gcdump`; BenchmarkDotNet and k6 with before/after numbers
- **Testing:** xUnit v3, `WebApplicationFactory`, Testcontainers, Respawn, `TimeProvider`, concurrency tests, architecture tests, Pact, Verify
- **Architecture and platform:** modular monolith → microservices via strangler fig, database per service, CQRS, BFF; dependency licensing; Aspire, containers, Native AOT trade-offs; Kubernetes probes and autoscaling; Azure Container Apps, Functions, managed identity, Terraform
- **AI in .NET:** `Microsoft.Extensions.AI`, RAG with pgvector, tool calling with server-side authorization, streaming, budgets, fallbacks, evals, the C# MCP SDK

---

## Timeline and scope cuts

| Phase | Weeks | Cumulative |
|---|---|---|
| 0 Groundwork | 1 | 1 |
| 1 Foundation | 3 | 4 |
| 2 Booking core | 3 | 7 |
| 3 Payments + messaging | 3 | 10 |
| 4 DB, caching + load balancing | 4 | 14 |
| 5 First extraction (Payments + Notifications) | 3 | 17 |
| 6 Search + AI service | 3 | 20 |
| 7 Flash sale | 2 | 22 |
| 8 Distributed observability | 2 | 24 |
| 9 Full split + Kubernetes | 4 | 28 |
| 10 Azure + Terraform | 2 | 30 |
| 11 Chaos + hardening | ongoing, alongside 10 | — |

**Minimum interview-ready path (~17 weeks):** Phases 0–5. That covers concurrency, idempotency, outbox, saga, the security baseline, database tuning and backups, Redis caching, Nginx load balancing across multiple instances **and** a real monolith-to-microservices extraction with its own databases, gateway, gRPC, service auth and per-service deploys, which are the topics most 3+ year interviews focus on. Start applying once this path is done; keep building during the process.

**If you're behind, cut in this order:** Phase 10 Azure (keep the Terraform for one service only) → MCP server → Native AOT / service mesh → OpenSearch → bot scoring → SignalR (use polling + ETags) → extracting Identity in Phase 9 (keep it with Catalog) → Kubernetes (run the services on Docker Compose and design the k8s part on the whiteboard). **Never cut:** the concurrency tests, outbox/inbox, idempotency, the security baseline, Nginx with multiple instances, the restore drill, the Phase 5 extraction, the perf log or the failure journal.

### Weekly rhythm (10–12 h)
- 7–8 h building the current phase
- 1 h writing (ADR, metrics, journal)
- 1–2 h DSA problems (keep 3–4 per week going alongside; no project replaces this)
- 30 min weekly review + 3 questions out loud
- Every other week: one timed system design drill

---

## Resume alignment

Everything on your resume is fair game in an interview. The companion file [Resume-Interview-Prep.md](Resume-Interview-Prep.md) maps every resume line to where TicketRush lets you practise it and to the follow-up questions you should expect.

## Gaps to fill outside this project

- **DSA rounds:** big-company interviews include LeetCode-style problems. Focus on arrays/strings, hash maps, two pointers, sliding window, heaps, graphs (BFS/DFS, topological sort), intervals and basic DP. Solve them in C# so you know the BCL (`PriorityQueue`, `SortedSet`, `LinkedList`, `Span`).
- **Behavioral:** prepare 8–10 STAR stories (from your job and the failure journal) covering conflict, ownership, failure, ambiguity, mentoring and delivering under pressure.
- **Your current job:** interviewers for 3+ years will dig into your real experience more than a side project. Map each TicketRush topic to something similar you did at work where possible.
- **Cloud basics:** know the Azure (or AWS) equivalents of what you used: managed Postgres, Azure Cache for Redis, Service Bus, App Service/Container Apps/AKS, Key Vault, Application Insights.

## Avoid

- Building a fancy frontend (a basic React or Blazor page, or just Scalar, is enough)
- Splitting into microservices before the monolith works
- A distributed monolith: shared databases, shared domain libraries, synchronous call chains, or services that must deploy together
- Adding tools you can't explain
- Optimizing without a baseline measurement
- Mocking the database in tests that are meant to prove concurrency or query behaviour
- Letting the AI module become the project: it's one module, behind an interface, with a fallback

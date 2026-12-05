# Metrics log

One row per measured change. Each row should be a sentence you can say in an interview.

| Date | Change | Scenario | p50 | p95 | p99 | RPS | Error % | Notes |
|---|---|---|---|---|---|---|---|---|

## Query reviews (pg_stat_statements)

How: run [query-review.sql](query-review.sql) (the header says how), write down the top rows and what you did about
them, then `SELECT pg_stat_statements_reset();` so the next review starts clean. Role `ticketrush_app` (the Api)
unless noted. Times are server execution time, as pg_stat_statements measures it.

### 2026-12-05: first baseline (Phase 1 start, before any feature slice)

Setup: throwaway `pgvector/pgvector:pg17` (PostgreSQL 17.12) container set up exactly like the AppHost's (same
preload flags and init scripts), migrations applied by TicketRush.MigrationService, then the Api (Development,
slow-command threshold 50 ms) served 500 × `GET /health` and 200 × `GET /api/v1/catalog/ping` (100 of those got 429
from the global rate limiter, as intended). Local Docker Desktop on Windows, so absolute numbers are only a reference.

Api role: 6 distinct statements, 1,003 calls, 14.3 ms total. 0 slow-command log entries.

| # by total | Tag | Statement | Calls | Total ms | % of total | Mean ms | Where it comes from |
|---|---|---|---|---|---|---|---|
| 1 | (untagged) | `DISCARD ALL` | 499 | 9.1 | 63.7 | 0.02 | Npgsql resets each pooled connection when the health check returns it |
| 2 | (untagged) | `SELECT $1` | 500 | 2.7 | 19.1 | 0.01 | The Npgsql health check (`/health`) |
| 3 | (untagged) | Npgsql type loading (`SELECT ns.nspname, t.oid, ...`) | 1 | 2.4 | 16.5 | 2.36 | Once per data source at startup; also the slowest by mean |

Migrator role (one run, all three schemas): every statement is migration DDL or history-table bookkeeping, each under 2.2 ms.

Takeaways:
- No feature queries yet, so the first real review comes after the first Catalog/Identity slice ships. Its rows
  should carry tags (`Catalog.GetEvent`, ...); an "(untagged)" row that isn't SaveChanges means a missing `TagWith`.
- `DISCARD ALL` is the top item, and that's fine for now: it keeps one request's session state (temp tables, `SET`)
  from leaking into the next request on the same pooled connection. `No Reset On Close=true` would remove it but
  gives up that isolation. Look at it again only if it shows up under real load.
- The slowest statement (2.4 ms) runs once per process. Nothing here needs fixing.

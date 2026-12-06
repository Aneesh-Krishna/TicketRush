# ADR-0011: Markets as tenants

- **Status:** Accepted
- **Date:** 2026-12-06

## Context
TicketRush sells in several markets (IN, UK, US). Each has its own currency, time zone and order limits, and later its
own tax rules and Stripe account. One market's venues, events and orders must never show up in, or be changed from,
another. All markets share one database and one deployment, so the isolation has to live in the application. It must
also be hard to forget: a single handler that leaves out `WHERE market_id = ...` would leak data across markets.

## Options considered
1. **Database (or schema) per market.** The strongest isolation, but it multiplies migrations, connection pools and
   the migrator's work, and makes cross-market reporting awkward. Too much for three markets.
2. **A `market_id` column filtered by hand in every query.** Simple, but one forgotten `Where` leaks data, and
   reviewers would have to catch it every time.
3. **A `market_id` column with an EF Core global query filter and a SaveChanges interceptor.** Reads are filtered and
   writes are stamped and checked by default. Code has to opt out explicitly (`IgnoreQueryFilters(["Market"])`), and
   an opt-out is easy to search for.

## Decision
Option 3:
- `IMarketContext` (scoped) holds the request's market. `MarketResolutionMiddleware` sets it from the `X-Market`
  header, or else from a host-to-market map. A missing or unknown market is a 400 ProblemDetails. There is no default
  market. Health probes, API docs and unmatched routes are exempt.
- The markets are the child sections of `Markets` in configuration. Each one's settings are named options
  (`IOptionsMonitor<MarketOptions>.Get(code)`), and every market is validated at startup.
- Entities that implement `IMarketScoped` get the named query filter `"Market"`:
  `e.MarketId == context.CurrentMarket`. The filter reads a member of the DbContext, never a captured value, because EF
  Core caches the model, and a captured value would freeze the first request's market for every later request.
  `MarketSaveChangesInterceptor` stamps `MarketId` on insert and throws `CrossMarketWriteException` on any write that
  would cross markets, or on any write when no market is set.
- Feature flags come from `Microsoft.FeatureManagement` (MIT, Microsoft). A flag declared with the `Market` filter is
  on only where `Markets:{code}:Features:{flag}` is true. Without the library we would hand-write one option per flag,
  with no filters and no per-request snapshot.

## Consequences
- **Easier:** module code doesn't think about markets. A handler gets its own market's data, and a mistake fails loudly
  (no rows, or an exception) instead of leaking.
- **Harder:** cross-market work (admin reports, background jobs) must set a market on its own scope
  (`MarketContext.SetCurrent`), or opt out of the filter by name. Adding or removing a market needs a restart, because
  each market registers its own named options. A market's settings do reload.
- **We now have to:** make every market-owned entity implement `IMarketScoped`, call `ApplyMarketQueryFilters(this)`
  last in `OnModelCreating` (an architecture test checks this), and start composite indexes with `market_id`.
- **Security:** a market is not an authorization boundary. Any caller can pick any market, so ownership checks are
  still needed. The market only guarantees that one request reads and writes one market's data.

## What would make us revisit this
A market with legal data-residency rules (its data must live in its own region), or one market's load starting to
hurt the others. Either one points to a database per market (option 1) for that market.

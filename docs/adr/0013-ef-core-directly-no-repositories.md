# ADR-0013: EF Core directly in handlers, no repository layer

- **Status:** Accepted
- **Date:** 2026-12-06

## Context
ADR-0002 chose vertical slices and, in one line, ruled out a generic repository over EF Core. Phase 1 lists
"generic repositories over EF" as its first trap, and Identity and Catalog now have about 25 slices that read and
write data, so the decision gets its own record, backed by the code.

The forces:
- **EF Core already is the pattern.** `DbContext` is a unit of work (change tracking, one `SaveChanges`, one
  transaction) and each `DbSet<T>` is a repository (a collection you query with LINQ).
- **The slices use features a repository would hide or have to re-expose one by one:** `AsNoTracking` and `Include`
  for reads; `ExecuteUpdate`/`ExecuteDelete` where the check and the write must be one statement (a one-time code is
  consumed with `WHERE consumed_at IS NULL`, an OTP's attempt counter is incremented in SQL); explicit transactions
  (register, refresh rotation, Google sign-in); `xmin` concurrency tokens (refresh tokens, events); the named
  `"Market"` query filter and `IgnoreQueryFilters`; and `TagWith("<Module>.<Feature>")` on every query, so
  `pg_stat_statements` and the slow-command log point at one file.
- **Testing.** The usual reason for a repository is to mock it. The bugs that matter here only exist on the real
  engine: unique-index races, `xmin` conflicts, query filters, READ COMMITTED behaviour while a family is revoked.
  A mocked repository or the EF InMemory provider would pass those tests while production fails.
- **Module isolation** is already enforced without a repository: one internal DbContext per module, internal
  entities, and no module can reach another's DbContext (`PersistenceTests`).

## Options considered
1. **Generic repository + unit of work** (`IRepository<T>` with `GetById`/`Add`/`Update`/`Delete`, `IUnitOfWork`).
   Familiar from many codebases. But it is a second unit of work wrapped around the first, and it offers the lowest
   common denominator: either it returns `IQueryable<T>` (EF leaks through anyway) or every new query becomes a new
   method. Each EF feature above needs its own escape hatch.
2. **A specific repository per aggregate** (`IEventRepository.GetForUpdateAsync`, ...). Worth it when an aggregate
   has invariants that must always be loaded and saved as a whole. For CRUD slices it is pass-through code, and
   queries that only one slice needs end up in a shared class that every slice depends on.
3. **The module's DbContext injected straight into the handler, the query living in the slice.** A small, named
   helper only where several slices share the same load-and-check.

## Decision
Option 3.
- A handler takes its module's internal DbContext. Its queries live in its slice folder and are tagged
  `.TagWith("<Module>.<Feature>")`.
- Reads use `AsNoTracking` (with `Include` or a projection as needed). Writes load tracked entities and call
  `SaveChanges`, or use `ExecuteUpdate`/`ExecuteDelete` when the condition and the change must be atomic.
- When several slices share a load-plus-rule, it becomes a narrow, feature-named service, not a CRUD wrapper.
  Example: `OwnedEvents.FindForWriteAsync` (load, then ownership, then If-Match, in that order, so "not yours" and
  "doesn't exist" are the same 404). It exposes one decision, not "get by id".
- Handlers are tested against real Postgres (Testcontainers, Respawn). No EF InMemory provider and no DbContext
  mocks. Logic without data access (validators, the owner authorization handler, token and OTP primitives) is unit
  tested on its own.

## Consequences
- **Easier:** every EF Core feature is one call away; reading a slice shows the SQL it will send; a tag in
  `pg_stat_statements` leads to one file; there is no interface/implementation pair per entity to maintain.
- **Harder:** handlers depend on EF Core, so changing the ORM touches every slice that uses it. That is acceptable
  because slices let us change one at a time (Phase 4 may move a hot read to Dapper without touching the rest).
- **Harder:** handler tests need a database. One container per test run plus Respawn between tests avoids a container
  per test, but the integration suite is still the slow part: about 15 minutes for 913 tests on a dev laptop
  (Windows, Docker Desktop) on 2026-12-06, against seconds for the unit and architecture tests.
- **We now have to:** keep EF Core types out of `.Contracts` (an architecture test checks it), and accept some
  duplicated queries between slices until a third copy shows a real shared rule (the ADR-0002 rule).

## What would make us revisit this
- The Booking aggregate (Phase 2): if its invariants (holds, expiry, no double booking) need one load-and-save
  path, it gets a repository for that aggregate only. That is a domain decision, not a data-access layer.
- Phase 4's EF Core vs Dapper numbers: a slice that moves to Dapper still owns its SQL; it doesn't bring in a
  repository.
- If the integration suite gets too slow to run on every change, first make it faster (parallel test collections, one
  database per collection, a shared host where it is safe). Add a test seam only if that isn't enough, and measure
  before adding one.

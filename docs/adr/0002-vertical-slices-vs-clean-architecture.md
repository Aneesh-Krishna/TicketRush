# ADR-0002: Vertical slices instead of Clean Architecture layers

- **Status:** Accepted
- **Date:** 2026-12-04

## Context
Each module is feature-heavy: "create event", "list events", "hold seats", "confirm booking". Most changes touch one use case end to end (endpoint, validation, business rule, query). Only a few areas have genuinely hard domain rules, mainly the Booking aggregate (holds, expiry, no double booking).

How code is organised *inside* a module decides how many files and projects one change touches.

## Options considered
1. **Clean Architecture layers per module** (Domain / Application / Infrastructure / Api projects).
   - Pros: clear dependency direction, familiar to many teams, the domain is isolated from frameworks.
   - Cons: one feature is spread across 4 projects and many folders; lots of pass-through interfaces and mapping; with 6 modules that's 24+ projects. A generic repository over EF Core usually comes along, which hides EF Core's own unit of work and query power.
2. **Vertical slices inside each module.**
   - Pros: one folder per feature holds its endpoint, handler, validator and data access; a change stays in one place; slices can choose their own approach (EF Core for writes, Dapper for a hot read).
   - Cons: some duplication between slices; needs judgement to know when shared logic belongs in a domain model.

## Decision
Use vertical slices: one folder per feature (endpoint + handler + validator + data access) inside each module. Use a rich domain model only where the rules are hard (the Booking aggregate). Use EF Core directly in handlers; no generic repository on top of it.

## Consequences
- **Easier:** fewer projects and less ceremony; a feature can be read, changed and deleted as one unit; each slice can be tuned on its own.
- **Harder:** some code is duplicated between slices. This is accepted: duplication is cheaper than the wrong abstraction.
- **We now have to:** watch for real shared business rules and move them into the domain model when they appear, rather than copying them a third time.
- EF Core's `DbContext` is already a unit of work and its `DbSet` is already a repository, so wrapping it adds code without adding value. ADR-0013 records this in full.

## What would make us revisit this
Several slices keep duplicating the same complex domain logic, or slices start calling each other's handlers. Either is a sign that a shared domain model (or a layer) is needed in that module.

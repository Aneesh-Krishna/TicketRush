# ADR-0001: Modular monolith first

- **Status:** Accepted
- **Date:** 2026-12-04

## Context
TicketRush is built by one developer, part-time. The end goal is 6 independently deployable services (Identity, Catalog, Booking, Payments, Notifications, Search + AI), each with its own database. But the domain boundaries are not proven yet: I don't know where the hard consistency rules will sit until the booking core (holds → payment → ticket) works end to end.

Getting a boundary wrong in microservices is expensive: you pay with network calls, distributed transactions and redeploys to move it. Getting it wrong inside one process is a refactor.

## Options considered
1. **Microservices from day one.** Shows the target architecture early. But it means paying the full distributed-systems cost (service discovery, retries, eventual consistency, many deployables) before any feature works, and every boundary mistake is costly to fix. It also removes the before/after comparison.
2. **Modular monolith with enforced boundaries.** One deployable, one debugger session, one database server with one schema per module. Modules talk only through `*.Contracts` and integration events. Extract services later with the strangler fig pattern.
3. **Plain layered monolith** (Controllers / Services / Repositories across the whole app). The fastest start, but nothing stops modules from reaching into each other's tables and classes, so a later split turns into untangling.

## Decision
Start as a modular monolith with strict, test-enforced boundaries, and extract services with the strangler fig pattern from Phase 5 (Payments and Notifications first).

Boundaries are enforced in code, not by discipline:
- Each module has an implementation project and a `.Contracts` project. Other modules may reference only `.Contracts`.
- Architecture tests ([ModuleBoundaryTests.cs](../../tests/TicketRush.ArchitectureTests/ModuleBoundaryTests.cs)) fail CI when a module uses another module's internals, or when Contracts depend on ASP.NET Core.
- One schema per module, no cross-schema joins, no shared `DbContext`.
- Cross-module integration events go through RabbitMQ even inside the monolith, so extraction doesn't change how modules talk.

## Consequences
- **Easier:** one process to run and debug, refactors across boundaries are cheap while the domain is being discovered, and features ship sooner.
- **Easier later:** because modules already talk only via contracts and RabbitMQ, extracting one is mostly moving its `AddXModule()` / `MapXModule()` pair into a new host.
- **Harder:** the boundary rules add some ceremony (two projects per module, events instead of direct calls) that a plain monolith wouldn't need yet.
- **We now have to:** keep the architecture tests green, and measure each extraction (latency, consistency, ops cost) so "what the split cost" is a real number, not a guess.

## What would make us revisit this
A module needs to scale or deploy independently of the rest (for example, Booking during a flash sale needs 10× the instances of Catalog), or a second team takes ownership of a module and needs its own release cycle.

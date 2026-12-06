# ADR-0012: Catalog ownership checks and optimistic concurrency

- **Status:** Accepted
- **Date:** 2026-12-06

## Context
Organizers create events and only the owner may change them. Event ids appear in public lists, so anyone can try an
id against any endpoint (OWASP API1, broken object level authorization). A role check on the endpoint ("is an
organizer") can't help: organizer B passes it as easily as organizer A. The check needs the event in hand.

Two people (or two tabs) can also edit the same event. Without a version check, the later save silently overwrites
the earlier one (the lost update).

Catalog will become its own service (Phase 5), so it must not depend on Identity's code or data.

## Options considered
1. **Ownership in the WHERE clause** (`WHERE id = @id AND organizer_id = @sub`). Simple and fast, but the rule hides
   in every query, can't be tested on its own, and can't grow (admin override, co-organizers) in one place.
2. **Resource-based authorization**: load the event, then `IAuthorizationService.AuthorizeAsync(user, evt, OwnerRequirement)`,
   decided by `EventOwnerAuthorizationHandler : AuthorizationHandler<OwnerRequirement, Event>`. One rule, in one
   class, unit-tested, and the ASP.NET Core way to do it.
3. For "not yours": **403** (honest) vs **404** (hides existence).
4. For concurrency: last write wins; a version column we maintain; Postgres's **xmin** system column.

## Decision
- Option 2. The handler compares the event's `organizer_id` with the caller's `sub` claim. Catalog references only
  `Identity.Contracts` (claim and policy names); an architecture test forbids anything more.
- "Not yours" is a **404 identical to a missing id** (same error object, same body). A 403 would confirm the event
  exists. Policy failures stay 401/403 (anonymous, or a customer): they say nothing about any particular event.
- Writes run in this order: load (404) → ownership (404) → `If-Match` (428/412) → business rules (409) → save. The
  ETag check comes after ownership, because a 412 would also confirm existence.
- **xmin** is the concurrency token on the aggregate roots (Venue, Event). The ETag is `"<xmin>"`. Updates and
  deletes need `If-Match`: missing or `*` is 428, stale is 412. A race between the ETag check and the save is caught
  by EF Core's `WHERE xmin = @original` (DbUpdateConcurrencyException → 412).
- Pricing tiers belong to the event aggregate: every tier write also updates the event row, so one ETag covers the
  event and its tiers (publish can't race with deleting the last tier).
- Request and response DTOs are separate types, mapped by hand: fields a client must not set (owner, status, market,
  id) simply don't exist on the request types.

## Consequences
- **Easier:** one place to change the ownership rule; BOLA tests prove each endpoint; no lost updates.
- **Harder:** clients must GET before they write and resend the ETag; a tier change invalidates the event's ETag.
  Every write loads the event first (one extra read), which is fine at Catalog's write volume.
- **We now have to:** route every new event write through `OwnedEvents.FindForWriteAsync`, and give every new
  owned resource its own `AuthorizationHandler<OwnerRequirement, T>` and BOLA tests.

## What would make us revisit this
Co-organizers or delegated access (ownership becomes a membership table, still behind the same requirement), or a
write volume where the extra read per write shows up in pg_stat_statements.

# ADR-0005: API security baseline

- **Status:** Accepted
- **Date:** 2026-12-04

## Context
Phase 1 adds the first real endpoints (Identity, Catalog). Before they arrive, the Api needs safe defaults so a
forgotten attribute or a missing limit fails closed: authorization by default (OWASP API5), security headers,
strict CORS, request size limits and rate limits (API4, API8). Real authentication (JWT) is not built yet, and
there is no reverse proxy until Phase 4.

## Options considered
1. **Authorization: fallback policy `RequireAuthenticatedUser`** vs. `RequireAuthorization()` on every group.
   The fallback closes endpoints nobody remembered to protect; per-group calls fail open when forgotten.
   Cost: the fallback also covers requests that match no endpoint, so an anonymous caller gets 401 instead of 404
   for an unknown URL. Accepted: it also stops anonymous route enumeration. A custom
   `IAuthorizationMiddlewareResultHandler` could restore 404 for unmatched requests, at the price of exactly that.
2. **Placeholder authentication scheme** vs. JWT bearer now. A fallback policy needs a scheme to answer the
   challenge with 401. JWT belongs to the Identity work in Phase 1, so a placeholder that authenticates nobody
   stands in until then.
3. **Rate limiting: built-in in-memory `Microsoft.AspNetCore.RateLimiting`** vs. Redis now. In-memory is enough
   for one instance and costs nothing; with 3 instances behind Nginx each limit is effectively 3x. Distributed
   per-user limits come with the flash sale (Phase 7).
4. **Body size: Kestrel's global `MaxRequestBodySize` (1 MB) plus lower per-endpoint metadata** vs. a custom
   middleware. Kestrel enforces it while reading, also for chunked bodies, with no extra code.

## Decision
Fallback policy requiring an authenticated user, every public endpoint marked `.AllowAnonymous()` with a reason,
enforced by an endpoint inventory test. Security headers on every response, HSTS outside Development, no
`Server` header. One named CORS policy from validated `Cors:AllowedOrigins` (no `*`, no empty entries, no
credentials). 1 MB global body limit, 16 KB for Identity. Global per-IP fixed-window limiter plus a strict
per-IP `auth` policy on the Identity group.

## Consequences
- New endpoints are private until someone writes `.AllowAnonymous()`; the inventory test makes that explicit.
- Anonymous callers get 401, not 404, for unknown routes. Tests for "route does not exist" need a signed-in
  caller once JWT exists.
- Phase 1 replaces the placeholder scheme with JWT bearer; nothing else in the baseline changes.
- Phase 4 must add `UseForwardedHeaders()` (trusting only Nginx) before anything else, or every client shares
  Nginx's IP in the rate limiter and HSTS never sees HTTPS.
- An over-limit body makes Kestrel close the connection; clients that don't send `Expect: 100-continue` may see a
  connection reset instead of the 413.

## What would make us revisit this
More than one instance serving traffic (Phase 4: limits must move to Redis or be divided per instance), a
browser client using cookies (CORS credentials, antiforgery), or endpoints that legitimately need bodies over
1 MB (raise the limit for that endpoint only, never globally).

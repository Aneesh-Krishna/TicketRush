# Question bank

Answer 3 out loud every week, without notes. Keep each answer to 3–5 sentences and link to the code.

## Phase 1: you can now answer

Middleware order, DI lifetimes, JWT vs session, refresh rotation, OAuth 2.0 vs OIDC, code + PKCE, authentication vs
authorization, liveness vs readiness, and the Phase 1 trap (repositories over EF). The first two are answered further
down, under "What happens in ASP.NET Core from socket to your endpoint?" and "Explain DI lifetimes and a captive
dependency bug", and the OIDC ones under "Walk me through Sign in with Google".

## JWT vs server-side session?
A session keeps state on the server and gives the client an opaque id: instant revocation, but every request needs
the session store. A JWT is signed and self-contained: any service with the public key checks it offline, but it can't
be revoked before it expires. TicketRush uses both ideas: a 10-minute ES256 access JWT on the hot path, which every
module (and later every service) validates without calling Identity, plus a refresh token that is really a
server-side session row (`identity.refresh_tokens`), revocable and checked only on `/refresh`. So a logout or password
change takes effect within 10 minutes at worst. Cookie vs header is a separate question about transport: in
`?mode=cookie` the same JWT rides in an HttpOnly cookie
([ADR-0008](adr/0008-jwt-access-tokens-and-rotating-refresh-tokens.md),
[ADR-0009](adr/0009-cookie-token-delivery-and-otp-login.md),
[JwtBearerSetup.cs](../src/Modules/Identity/TicketRush.Modules.Identity/Tokens/JwtBearerSetup.cs)).

## How does refresh token rotation work, and what happens when a token is stolen?
A refresh token is 32 random bytes. Only its SHA-256 is stored, and it works once. `POST /refresh` consumes it and
inserts its successor in the same family in one transaction, with `xmin` as the concurrency token, so two parallel uses
can't both win. If a consumed or revoked token comes back, two parties hold it (the user and a thief), so the whole
family is revoked, `identity.refresh_token_reuse` is audited, and the caller gets 401. Both copies of that session die,
and the user's other sessions are untouched. Logout revokes the family; password change and reset revoke all of them
([RefreshHandler.cs](../src/Modules/Identity/TicketRush.Modules.Identity/Features/Refresh/RefreshHandler.cs),
[SessionTokens.cs](../src/Modules/Identity/TicketRush.Modules.Identity/Tokens/SessionTokens.cs),
[RefreshTokenTests.cs](../tests/TicketRush.IntegrationTests/Identity/RefreshTokenTests.cs)).

## Authentication vs authorization? When is it 401, 403 or 404?
Authentication answers "who is calling": `UseAuthentication` runs JwtBearer, which validates the token and builds the
`ClaimsPrincipal`. Authorization answers "may they do this", at three levels. First, a fallback policy makes every
endpoint require a signed-in user unless it is explicitly `AllowAnonymous`. Second, role policies (`Organizer`,
`Admin`). Third, resource checks (`EventOwnerAuthorizationHandler`: is this *your* event). A missing or bad token is
401, the wrong role is 403, and someone else's resource is 404, because a 403 would confirm it exists (BOLA)
([AuthorizationSetup.cs](../src/Api/TicketRush.Api/Infrastructure/Security/AuthorizationSetup.cs),
[EventOwnerAuthorizationHandler.cs](../src/Modules/Catalog/TicketRush.Modules.Catalog/Authorization/EventOwnerAuthorizationHandler.cs),
[EventOwnershipTests.cs](../tests/TicketRush.IntegrationTests/Catalog/EventOwnershipTests.cs)).

## Liveness vs readiness?
Liveness asks "is the process stuck?": if it fails, the orchestrator restarts it, so it must not check dependencies,
or a database outage would restart every instance and make things worse. Readiness asks "can it serve traffic right
now?": if it fails, the load balancer stops sending requests but nothing restarts. Ours: `/alive` runs only the
`self` check, and `/health` runs every check, Postgres included. Outside Development both are served only on the
management port (checked against the connection's real local port, not the `Host` header), and the body says only
Healthy/Degraded/Unhealthy ([ADR-0004](adr/0004-logging-pipeline-and-health-endpoints.md),
[Extensions.cs](../src/Aspire/TicketRush.ServiceDefaults/Extensions.cs)).

## Why no (generic) repository over EF Core?
`DbContext` already is a unit of work and `DbSet` already is a repository. A wrapper adds a second layer that hides
what the slices actually use: `AsNoTracking`, `ExecuteUpdate` for check-and-write in one statement (one-time codes),
explicit transactions, `xmin` concurrency, the market query filter and `TagWith` per slice. The usual argument is
mocking, but our worst bugs (unique-index races, `xmin` conflicts, query filters) exist only on real Postgres, so
handlers are tested against Testcontainers. Where slices share a load-and-check, it gets a narrow named service
(`OwnedEvents`), not a CRUD wrapper ([ADR-0013](adr/0013-ef-core-directly-no-repositories.md),
[OwnedEvents.cs](../src/Modules/Catalog/TicketRush.Modules.Catalog/Features/Events/OwnedEvents.cs)).

## How do you prevent double booking? What if Redis is down?
_Answer after Phase 2._

## A client retries a payment request. What happens, step by step?
_Answer after Phase 3._

## The DB commit succeeded but publishing the message failed. Now what?
_Answer after Phase 3._

## How does your saga recover if the process dies between "charged" and "confirmed"?
_Answer after Phase 3._

## Walk me through a slow query you fixed.
_Answer after Phase 4._

## When would you use Dapper over EF Core?
_Answer after Phase 4._

## Offset vs keyset pagination?
_Answer after Phase 4._

## Explain your cache invalidation. What's a stampede and how did you prevent it?
_Answer after Phase 4._

## How do you make a background job safe when running 3 instances?
_Not answered yet._

## How do you debug a failed request across 4 services?
_Answer after Phase 8._

## What are your SLOs, and what alerts fire when they're at risk?
_Answer after Phase 8._

## How do you secure webhooks? Service-to-service calls? Refresh tokens?
_Refresh tokens: see "How does refresh token rotation work" above. Webhooks after Phase 3, service-to-service after Phase 9._

## Walk me through "Sign in with Google" end to end. What do PKCE, state and nonce each protect against?
1. The web app sends the browser to `GET /api/v1/identity/external/google?returnUrl=...`; a return URL that isn't on
   the allow-list is a 400 and never reaches Google.
2. The OIDC handler redirects to Google with `response_type=code`, a PKCE `code_challenge`, a data-protected `state`
   (with a correlation cookie) and a `nonce` (with a nonce cookie).
3. Google sends the browser back to `/signin-oidc` with a code. The handler checks the state against the correlation
   cookie, redeems the code with the `code_verifier` and client secret, and validates the ID token: RS256 signature
   against Google's JWKS, issuer, audience, lifetime on our clock, and nonce.
4. Our callback requires `email_verified`, finds the user by `(google, sub)` (or creates one; it never links to a local
   account on email alone), and redirects with a 60-second one-time code, never a token.
5. The app POSTs the code to `/external/exchange` and gets **our** tokens.

**State** stops login CSRF (an attacker making your browser finish *their* sign-in). **Nonce** ties the ID token to
this browser's request, so a replayed or injected ID token fails. **PKCE** makes a stolen or injected authorization
code useless without the verifier only we hold
([ADR-0010](adr/0010-google-sign-in-oidc.md),
[ExternalAuthentication.cs](../src/Modules/Identity/TicketRush.Modules.Identity/External/ExternalAuthentication.cs),
[GoogleCallbackHandler.cs](../src/Modules/Identity/TicketRush.Modules.Identity/Features/GoogleSignIn/GoogleCallbackHandler.cs),
[GoogleSignInTests.cs](../tests/TicketRush.IntegrationTests/Identity/GoogleSignInTests.cs)).

## Why authorization code + PKCE (and not the implicit flow)?
With the code flow the browser only ever sees a short-lived code; tokens are fetched over the back channel, so they never
land in the URL, browser history or a `Referer` header. The implicit flow put tokens in the URL fragment and is
deprecated. PKCE adds a per-request secret: we send `SHA-256(code_verifier)` up front and the verifier at redemption,
so a code stolen from a redirect (or injected into our callback) can't be redeemed by anyone else. OAuth 2.1 requires
PKCE for every client, confidential ones like ours included. Test: `A_code_issued_for_another_pkce_challenge_is_refused`,
against a fake provider that checks the hash ([FakeOidcProvider.cs](../tests/TicketRush.IntegrationTests/Infrastructure/FakeOidcProvider.cs)).

## OAuth 2.0 vs OpenID Connect? ID token vs access token?
OAuth 2.0 is delegated authorization: it gets a client an access token to call an API on the user's behalf, and it has
no standard way to say who the user is. OIDC is an identity layer on top: the `openid` scope, a signed **ID token**
(`iss`, `sub`, `aud` = our client id, `nonce`, `exp`, `email_verified`), discovery and a JWKS. The ID token is for the
client, to learn who signed in, and is never sent to an API. The **access token** is for the API (its audience). We
validate Google's ID token once at the callback and throw it away (`SaveTokens = false`). We don't call Google APIs, so
we keep no Google access token, and we issue our own access token whose audience is the TicketRush API
([ADR-0010](adr/0010-google-sign-in-oidc.md), [ADR-0008](adr/0008-jwt-access-tokens-and-rotating-refresh-tokens.md)).

## How do you stop query performance from regressing as the code grows?
_Not answered yet._

## What happens in ASP.NET Core from socket to your endpoint?
Kestrel accepts the connection, parses the request into an `HttpContext`, and passes it down the middleware pipeline.
Each middleware runs code before and after `next`, so its position decides what it can see. Routing runs first
(implicitly), so later middleware knows the matched endpoint and its metadata. Ours, in order: correlation ID (so every
log line carries it), security headers, request logging (wrapping the exception handler, so it logs the final 500),
exception handler, status-code pages, HSTS and HTTPS redirect, CORS (before auth, because a preflight has no token),
authentication, rate limiter, market resolution, authorization. Then come endpoint filters (validation, antiforgery)
and the handler, and the response unwinds back out through the same middleware
([Program.cs](../src/Api/TicketRush.Api/Program.cs)). Phase 4 adds `UseForwardedHeaders` at the very front, or the
rate limiter would see Nginx's IP for every client.

## Explain DI lifetimes and a captive dependency bug.
Transient means a new instance every time it is resolved, scoped means one per request, and singleton means one for the
app. A captive dependency is a longer-lived service holding a shorter-lived one: a singleton that takes a scoped
`DbContext` or `IMarketContext` keeps the *first* request's instance forever, so every later request sees the wrong
market, and a non-thread-safe `DbContext` gets shared across threads. Our `MarketSaveChangesInterceptor` is a singleton
shared by every DbContext, so it deliberately takes no scoped dependency: it reads the market from the DbContext being
saved. The market query filter follows the same rule one level down: it reads a DbContext member, never a captured
value, because EF Core caches the model ([MarketSaveChangesInterceptor.cs](../src/BuildingBlocks/TicketRush.BuildingBlocks/Markets/MarketSaveChangesInterceptor.cs),
[ADR-0011](adr/0011-markets-as-tenants.md)). The host checks lifetimes (`ValidateScopes`, `ValidateOnBuild`) only in
Development by default; tests that build their own container turn both on.

## How does async/await work under the hood? What's thread-pool starvation?
_Not answered yet._

## How did you make your LLM feature reliable, cheap and safe? How do you test it?
_Answer after Phase 6._

## Why a modular monolith? When would you split, and what did splitting cost you?
_Part 1 now (see [ADR-0001](adr/0001-modular-monolith-first.md)); the cost part after Phase 5._

## How did you extract a service without downtime or lost data?
_Answer after Phase 5._

## A service needs data owned by another service. What are your options?
_Answer after Phase 5._

## How do services authenticate to each other? How does the user's identity flow downstream?
_Answer after Phase 9._

## How do you deploy one service without breaking the others (version skew, contract tests)?
_Answer after Phase 9._

## How do you avoid a distributed monolith?
_Answer after Phase 9._

## What do you autoscale on, and what stops autoscaling from overloading the database?
_Answer after Phase 9._

## One downstream service is slow. How do you stop it taking down everything else?
_Not answered yet._

## L4 vs L7 load balancing? Which algorithm did you pick and why?
_Answer after Phase 4._

## An instance dies mid-request. What does the user see? Why aren't POSTs retried automatically?
_Answer after Phase 4._

## Do you need sticky sessions for SignalR? What breaks when you add a second instance? (Data Protection keys, in-memory rate limits, in-memory caches)
_Not answered yet._

## Which Redis eviction policy do you use, and what happens if Redis runs out of memory?
_Answer after Phase 4._

## How do you rate limit accurately across many instances?
_Not answered yet._

## How do you back up the database, and when did you last test a restore?
_Not answered yet._

## Walk me through the OWASP API Top 10 for your system.
_Not answered yet._

## A secret was committed to the repo. What do you do?
_Not answered yet._

## What would you change to handle 100× the traffic?
_Not answered yet._

## Tell me about a bug that took you the longest to find.
_Not answered yet. Pull from the [failure journal](journal/)._

## Tell me about a technical decision you'd make differently now.
_Not answered yet. Pull from the [ADRs](adr/)._

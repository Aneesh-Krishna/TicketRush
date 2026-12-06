# ADR-0010: Google sign-in with OpenID Connect, one-time code hand-off, and account linking

- **Status:** Accepted
- **Date:** 2026-12-05

## Context
Users want to sign in with Google. Whatever way they sign in, TicketRush must issue its own tokens (ADR-0008), so
nothing downstream knows about Google. Three things are easy to get wrong: trusting an ID token that isn't fully
validated, handing tokens to the web app in a URL, and merging a Google identity into an existing account because the
emails match.

## Options considered
1. **`AddGoogle` (OAuth 2.0 handler).** Least code, but it hides the flow and uses Google's userinfo API, not an ID
   token. Nothing to learn or explain.
2. **Generic `AddOpenIdConnect` pointed at Google's discovery document.** Every step is configured and visible:
   code + PKCE, state, nonce, ID token validation against the JWKS.
3. **Hand-written OIDC client.** Full control, and every bug is ours. No.

Tokens to the web app: in the redirect URL (fragment or query), in a cookie set on the redirect, or as a one-time code
the app exchanges with a POST.

Existing local account with the same email: link automatically, or refuse and ask the user to link while signed in.

## Decision
Option 2, with a one-time code hand-off, and never linking on email alone.
- **Handler:** scheme `google`, `Authority = https://accounts.google.com`, `ResponseType = code`,
  `ResponseMode = query`, `UsePkce = true`, scopes `openid email profile`, `MapInboundClaims = false`,
  `SaveTokens = false`, `ValidAlgorithms = [RS256]`, lifetime checked on the app's `TimeProvider` with 1 minute of
  skew. `SignInScheme` is a 5-minute `External` cookie (`__Host-external`, HttpOnly, Secure, SameSite=Lax), read once
  by the callback and then deleted. Client id and secret come from user-secrets (AppHost parameters
  `google-client-id`, `google-client-secret`) and are required at startup.
- **Endpoints** (under `/api/v1/identity`): `GET /external/google?returnUrl=` checks `returnUrl` against
  `Identity:Google:AllowedReturnUrls` (exact scheme, host, port and path; no user info, query or fragment) before the
  challenge; an unlisted URL gets 400 and never reaches Google. `/signin-oidc` is the handler's. Then
  `GET /external/google/callback` requires `email_verified = true` and finds the user by `(google, sub)`:
  found → code; not found and the email is free → new user (no password, email confirmed, Customer role, the login,
  in one transaction) → code; not found but the email has a local account → `?error=link_required`.
  Any failure at `/signin-oidc` (state, correlation, nonce, signature, lifetime, iss, aud, a refused code) logs the
  reason and redirects with `?error=external_login_failed`, or answers 400 when the state can't be trusted.
- **One-time code:** 32 random bytes (Base64Url), stored as SHA-256, 60 seconds, single use enforced in the UPDATE's
  WHERE clause. `POST /external/exchange {code}` returns the tokens (`?mode=cookie` too).
- **Linking:** `POST /external/google/link {returnUrl}` (signed in) puts the user id in the data-protected state and
  returns `{ authorizationUrl }` with the correlation and nonce cookies, instead of a 302: a script sent the POST (it
  has a bearer token or antiforgery header) and a script can't follow a cross-origin redirect. The callback adds the
  login to that user (`?linked=google`), or refuses if that Google account belongs to someone else or the user already
  has one (`?error=already_linked`). `DELETE /logins/google` returns 409 if it is the user's last sign-in method
  (password + external logins). `POST /password` sets a first password; 409 if one exists (use change-password).
- **Tests:** an in-memory fake issuer (a minimal ASP.NET Core app on TestServer) serves discovery, JWKS and a token
  endpoint that checks `SHA-256(code_verifier) == code_challenge`. The handler's back channel is pointed at it in
  tests; `Identity:Google:MetadataAddress` points the handler at its discovery document and is refused at startup in
  every environment but `Testing`.

## Consequences
- Easier: one way to identify users (`sub`), tokens never in a URL, and a full set of bad-token tests.
- A copied External cookie works until it expires (5 minutes). It is HttpOnly and Secure, and gives only a one-time code.
- `/signin-oidc` is handled inside the authentication middleware, before the rate limiter, so the per-IP limits don't
  apply to it. Every request there still needs a valid state and the matching correlation cookie.
- Behind Nginx (Phase 4), `UseForwardedHeaders` must restore the HTTPS scheme and host, or the `redirect_uri` sent to
  Google is wrong and the Secure cookies are refused.
- Correlation, nonce and External cookies are data-protected: several instances need a shared key ring (Phase 4).
- A user created through Google can also sign in with an email OTP (their email is confirmed). The last-method guard
  doesn't count OTP, since it depends on the mailbox rather than a credential the user chose.
- Developers need a Google OAuth client before the Api starts (the dashboard asks for the two parameters).

## What would make us revisit this
A second external provider (generalize `/logins/{provider}` and the callback), the BFF in the gateway (the code
exchange moves server-side), or a requirement to sign in with Google on mobile (native apps use their own PKCE flow
and would exchange a Google ID token instead).

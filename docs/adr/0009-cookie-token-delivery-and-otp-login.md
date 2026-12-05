# ADR-0009: Cookie token delivery with antiforgery, and email OTP login

- **Status:** Accepted
- **Date:** 2026-12-05

## Context
ADR-0008 returns tokens in the JSON body. A browser app then has to keep them where script can read them, so one XSS
bug hands an attacker a refresh token good for 14 days. Separately, users want to sign in without a password.

## Options considered
1. **Tokens in the body only; the browser keeps them in memory or localStorage.** Simple, no CSRF, but XSS reads them.
2. **Tokens in HttpOnly cookies, opt-in per request (`?mode=cookie`), with antiforgery for cookie-authenticated
   state changes.** Script can't read the tokens. Cookies come back with the CSRF problem, which SameSite=Strict
   and antiforgery tokens solve. Mobile apps and services keep using bearer tokens.
3. **A separate BFF that holds the tokens server-side.** Strongest, but a new deployable; Phase 4's gateway is where it goes.

OTP: plain SHA-256 of the code, a slow hash, or HMAC-SHA256 with a pepper kept outside the database.

## Decision
Option 2, and peppered HMAC OTPs.
- **Cookie mode** on login, refresh and OTP verify. Access token in `__Host-access` (HttpOnly, Secure,
  SameSite=Strict, Path=/, Max-Age = token lifetime). Refresh token in `__Secure-refresh` with Path =
  `/api/v1/identity/refresh`. The body carries no token. Refresh in cookie mode reads only the cookie; a failed
  refresh deletes both cookies. Any other `mode` value is a 400.
- **Reading the cookie:** `JwtBearerEvents.OnMessageReceived` uses it only when there is no Authorization header, and
  marks the request as cookie-authenticated.
- **Antiforgery:** `CookieAntiforgeryFilter` runs on every module route group (added by `MapModuleGroup`). POST, PUT,
  PATCH and DELETE requests that are signed in by the cookie must pass `IAntiforgery.ValidateRequestAsync` (header
  `X-XSRF-TOKEN`, cookie `__Host-antiforgery`, bound to the user), or get 400. Bearer and anonymous requests skip the
  check. Tokens come from `GET /api/v1/identity/antiforgery` (signed in). Plain HTTP gets 400, not a 500.
- **OTP:** `POST /otp/request` always 202. Code: `RandomNumberGenerator.GetInt32(0, 1_000_000)`, 6 digits. Stored:
  `HMACSHA256(pepper, code)`; the pepper (`Identity:Otp:Pepper`, at least 32 bytes in Base64) is a secret checked at
  startup. One row per user (unique index); a new request deletes the old code. It expires after 5 minutes, allows 5
  attempts, and works once. Comparison uses `CryptographicOperations.FixedTimeEquals`. Attempts and single use are
  enforced in the WHERE clauses of UPDATEs, so parallel requests can't beat them. Rate limits: the per-IP "auth"
  policy, plus per normalized email (3 requests and 10 verifications per 15 minutes, in memory). A request over its
  limit still gets 202 and nothing is sent; a verify over its limit gets 429.

## Consequences
- Easier: the web app never handles a token, so XSS can act as the user while the page is open but can't steal a
  session. OTP is passwordless and its stored codes are useless without the pepper.
- Harder: cookie clients must fetch an antiforgery token after signing in and send it on every state change, over
  HTTPS. Behind Nginx (Phase 4), `UseForwardedHeaders` must restore the HTTPS scheme or every cookie POST gets 400.
  Antiforgery and Data Protection keys must be shared across instances (Phase 4).
- An OTP request answers a little faster when the email has no account (no insert, no email). That is the same
  timing signal forgot-password already has. Sending the email from a queue (Phase 3) removes it.
- Brute force: at most 3 codes × 5 attempts = 15 guesses per email per 15 minutes, a 1-in-66,000 chance.
- Not done yet: `POST /logout` in cookie mode (the refresh cookie's path doesn't reach /logout, so it can't revoke the
  family or clear the cookies). Per-email counters are per instance until Redis (Phase 7).

## What would make us revisit this
The BFF lands in the gateway (tokens move server-side and this mode becomes the gateway's job); a second API version
(the refresh cookie path is pinned to v1); SMS codes (which need their own sending limits and cost controls).

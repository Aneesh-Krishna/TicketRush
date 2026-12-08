# ADR-0008: ES256 access tokens and rotating refresh-token families

- **Status:** Accepted
- **Date:** 2026-12-05

## Context
ADR-0007 left login answering 204. Clients now need credentials for the API: something every request can carry and
every service can check cheaply without calling Identity, and a way to keep a session alive without the password.
In Phase 5, Payments and Notifications become separate services that must validate the same tokens. Tokens get
stolen (XSS, logs, a lost phone), so the design has to limit what a stolen token is worth.

## Options considered
1. **HS256 JWTs (one shared secret).** Simplest. But every service that validates tokens can also mint them, so the
   Phase 5 services would each hold a key that forges any user's token, Admin included.
2. **ES256 JWTs (asymmetric) + opaque refresh tokens stored hashed, rotated on every use, grouped in families.**
   Only Identity holds the private key; validators get the public key. Short-lived access tokens limit theft;
   rotation plus reuse detection makes a stolen refresh token show itself the first time either party uses it.
3. **Opaque access tokens checked against the database on every request.** Instantly revocable, but every request in
   every service becomes a call to Identity's database, which is what Phase 5 is trying to avoid.
4. **Someone else's tokens:** a separate identity server (Keycloak, an OpenIddict server, a hosted IdP) issues them,
   or the API accepts Google's ID token directly. An identity server is one more deployable (or a bill) for a single
   first-party API. Google's tokens carry no TicketRush roles, tie every service to Google, and would leave local and
   Google users with two kinds of credential. So we issue our **own** JWTs, the same ones whichever way the user
   signed in (password, OTP or Google, ADR-0010).

## Decision
Option 2.
- **Signing:** ES256 (ECDSA P-256 + SHA-256). Private key in `Identity:Jwt:SigningKey` (PEM), from user-secrets or the
  AppHost's secret parameter `identity-jwt-signing-key` (generated on first run, persisted). Checked at startup:
  missing, not PEM, public-only, RSA or another curve all stop the host. `kid` = the key's RFC 7638 thumbprint.
- **Validation:** JwtBearer with the public key only; `ValidAlgorithms = [ES256]` (no `none`, no HS256 confusion),
  issuer, audience, lifetime with an expiry required, `ClockSkew = 30s`, `MapInboundClaims = false`,
  `IncludeErrorDetails = false`. The lifetime check runs on the app's `TimeProvider`.
- **Access token:** 10 minutes. Claims `sub`, `jti`, `role` (array), `email_verified`. No email or name.
- **Refresh token:** 32 random bytes, Base64Url to the client; `identity.refresh_tokens` stores SHA-256 of the bytes,
  with `family_id`, `expires_at` (14 days, renewed by each rotation), `consumed_at`, `revoked_at`, `replaced_by`, and
  `xmin` as the optimistic concurrency token.
- **`POST /refresh`:** unknown or malformed: 401. Consumed or revoked: reuse, so revoke the family, audit
  `identity.refresh_token_reuse`, 401. Expired: 401. Otherwise consume and insert the successor in one transaction.
  A concurrent request that loses on `xmin` is treated as reuse.
- **Revocation:** `POST /logout` revokes the token's family (always 204). Password change (`POST /change-password`,
  new, signed-in) and reset revoke all the user's families; Identity changes the security stamp in both.

## Consequences
- Easier: Phase 5 services validate tokens offline with a public key. A stolen refresh token is single-use and its
  reuse kills the whole session; a stolen access token is worth at most 10 minutes.
- Harder: access tokens can't be revoked early: logout, password change and role changes reach them only when they
  expire (up to 10 minutes). Parallel refreshes from one client (two tabs) are treated as theft and sign the user out:
  clients must serialize refreshes.
- Revoking a family loops its UPDATE until nothing changes, because under READ COMMITTED a revoke can't see a successor
  inserted by a rotation that committed while the revoke was waiting on the row lock.
- The signing key's crypto objects get their own `CryptoProviderFactory`: IdentityModel's default caches signature
  providers process-wide by key thumbprint and would hand a new host one built on a disposed key.
- Not done yet: a JWKS endpoint and key rotation (one key today; rotating it signs everyone out); a cleanup job for
  expired rows; binding refresh tokens to a client (DPoP). (The HttpOnly-cookie delivery mode is ADR-0009.)

## What would make us revisit this
Phase 5 (publish a JWKS document and rotate keys with an overlap window); a need to revoke access tokens instantly
(a deny-list by `jti`, or shorter lifetimes); clients that legitimately refresh in parallel (a short grace period for
the just-consumed token); third-party clients or several of our own apps needing OAuth consent or SSO between them
(run a real authorization server, e.g. OpenIddict, instead of minting tokens in the Identity module).

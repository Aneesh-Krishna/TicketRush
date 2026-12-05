# ADR-0007: Local accounts with AddIdentityCore, our own endpoints, clock-aware lockout and tokens

- **Status:** Accepted
- **Date:** 2026-12-05

## Context
TicketRush needs email + password accounts: registration, email confirmation, login with lockout, and password
reset. The Api is a stateless JSON API: clients authenticate with a bearer **JWT** plus a **refresh token** that rotates
on every use, and reusing an old one revokes the whole family (Step 8). Password hashing, lockout counters, security
stamps and single-use tokens are easy to get subtly wrong, so we want ASP.NET Core Identity to do that part. But
Identity comes in several sizes, and the bigger ones bring things this API must not have.

Two more forces:
- **No user enumeration.** No response (body, status, or as far as practical timing) may reveal whether an email has an
  account, is unconfirmed, or is locked.
- **One clock.** Everything that expires runs on the app's `TimeProvider`, so tests move time with `FakeTimeProvider`
  instead of sleeping. Identity 10 doesn't: `UserManager.AccessFailedAsync`/`IsLockedOutAsync` and
  `DataProtectorTokenProvider` read `DateTimeOffset.UtcNow` directly (checked by scanning their IL).

## Options considered
1. **`AddIdentity<TUser, TRole>()`.** One call, everything wired. But it also registers **cookie authentication**
   (`Identity.Application`, external and 2FA cookies) and makes it the default scheme. An API that takes bearer tokens
   would then accept a session cookie too, which brings CSRF exposure and two auth paths to secure and test.
2. **`AddIdentityApiEndpoints` + `MapIdentityApi()`.** Ready-made `/register`, `/login`, `/refresh`... endpoints. But its
   tokens are opaque Data Protection blobs, **not JWTs** (other services can't validate them offline), its refresh tokens
   are not stored and have **no rotation families or reuse detection**, and its responses follow its own rules
   (`/register` returns an error for a duplicate email, which tells an attacker the email exists).
3. **`AddIdentityCore<AppUser>()` + `AddRoles` + `AddEntityFrameworkStores` + `AddDefaultTokenProviders`, with our own
   endpoints (vertical slices).** Identity does hashing, stores, lockout bookkeeping, security stamps and token
   generation; we own the HTTP surface, the responses, the audit trail and (in Step 8) the tokens. More code, but every
   line is ours to explain and test.

## Decision
Option 3. Concretely:
- **Services:** `AddIdentityCore<AppUser>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<IdentityDbContext>()
  .AddDefaultTokenProviders()`. No `AddIdentity`, no `MapIdentityApi`, no `SignInManager` (it exists to issue cookies).
  `AppUser : IdentityUser<Guid>` with UUIDv7 ids; tables renamed to `identity.users`, `identity.roles`, etc.
- **Options:** confirmed email required to sign in; unique email (Identity's check **plus** a unique index on
  `normalized_email`, because find-then-insert races); lockout after **5** failed logins in a row for **15 minutes**;
  passwords per NIST SP 800-63B: at least **12** characters, at least **4** distinct characters, at most 128, no forced
  digits/symbols.
- **Clock:** `AppUserManager` overrides `AccessFailedAsync` and `IsLockedOutAsync` with the same store calls on
  `TimeProvider`. Email confirmation and password reset use `TimeLimitedTokenProvider` (same design as
  `DataProtectorTokenProvider`: creation time + user id + purpose + security stamp, encrypted with Data Protection, one
  protector per purpose) on `TimeProvider`, with lifetimes from `Identity:Tokens` (24 h and 1 h). The default providers
  stay registered for later flows (2FA).
- **Single use:** a successful reset changes the security stamp, which invalidates that token and every older one.
- **Links:** tokens are sent as `WebEncoders.Base64UrlEncode` of their UTF-8 bytes, in links to the **web app's** pages
  (`Identity:Links:AppBaseUrl`), which POST them to the API. Never a GET that acts: mail scanners open links.
- **Email:** an `IEmailSender` port in BuildingBlocks; the adapter is MailKit over SMTP, to a Mailpit container locally
  (AppHost); tests use an in-memory fake.
- **Slices:** Register, ConfirmEmail, ResendConfirmation, Login, ForgotPassword, ResetPassword, all public
  (`AllowAnonymous`), all under the strict per-IP `auth` rate limiter and a 16 KB body cap.
- **No enumeration:** Register always answers 202 (a taken email gets an "you already have an account" email instead
  of an error); ResendConfirmation and ForgotPassword always answer 202; every login failure (unknown email, wrong
  password, unconfirmed, locked) is the same 401 ProblemDetails. Password rules are checked before the email lookup, so
  a weak password is the same 400 either way. Paths that skip password hashing hash a dummy instead, so they take as
  long as the real ones.
- **Audit:** every login (Success / Failure / Denied), every lockout, every reset request and every reset, with user ids
  only (never emails).
- **Roles and policies:** Customer, Organizer and Admin are seeded by the Identity migration (`HasData`), which the
  migrator applies. Policies `Organizer` (Organizer or Admin) and `Admin`; names in `Identity.Contracts`. The first
  admin is bootstrapped by the migrator from `Identity:BootstrapAdmin` (the password is a secret Aspire parameter):
  only while no admin exists, and never by promoting an unconfirmed account.

## Consequences
- Easier: Step 8 adds JWT bearer and refresh-token families without having to remove a cookie scheme or work around
  `MapIdentityApi`. Lockout and token expiry are tested in milliseconds with the fake clock.
- Harder: we own six endpoints, their validation and their tests, plus two small overrides of Identity classes that
  must be re-checked when Identity is upgraded (their logic mirrors Identity 10's).
- Login currently answers **204** on success: it proves the credentials but issues nothing until Step 8.
- Identity's own queries go through its stores, so they can't carry our `TagWith("<Module>.<Feature>")` tags.
- Data Protection keys use the default per-machine key ring. With several instances (Phase 4) a token issued by one
  instance fails on another until the key ring is shared and persisted.
- Emails are sent inside the request. An SMTP outage turns Register/Forgot into 500s, and the "an email was sent"
  path is slightly slower than the "nothing to send" path. The outbox (Phase 3) fixes both.
- Known residual risk, **pre-account hijacking**: someone can register a victim's email with their own password; if
  the victim later confirms that account (e.g. via ResendConfirmation), the squatter knows its password. Mitigation
  candidates: expire unconfirmed accounts after a few days, or ask for a new password on confirmation.

## What would make us revisit this
Identity gains `TimeProvider` support (drop `AppUserManager` and `TimeLimitedTokenProvider`); we need passkeys or 2FA
(the default token providers are already registered); or accounts move to an external identity provider, at which
point these slices shrink to account linking.

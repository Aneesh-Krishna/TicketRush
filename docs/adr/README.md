# Architecture decision records

One file per decision, from [0000-template.md](0000-template.md). Numbers are never reused or renumbered: a
changed decision gets a new ADR that supersedes the old one.

| ADR | Decision | Phase |
|---|---|---|
| [0001](0001-modular-monolith-first.md) | Modular monolith first | 0 |
| [0002](0002-vertical-slices-vs-clean-architecture.md) | Vertical slices instead of Clean Architecture layers | 0 |
| [0003](0003-dependency-licensing.md) | Dependency licensing (no MediatR, AutoMapper, FluentAssertions, MassTransit v9+) | 0 |
| [0004](0004-logging-pipeline-and-health-endpoints.md) | One logging pipeline (Serilog); health endpoints on an internal port | 1 |
| [0005](0005-api-security-baseline.md) | API security baseline | 1 |
| [0006](0006-module-schemas-migrator-and-db-roles.md) | One schema per module, a separate migrator, least-privilege DB roles | 1 |
| [0007](0007-identity-core-local-accounts.md) | Local accounts with `AddIdentityCore` and our own endpoints | 1 |
| [0008](0008-jwt-access-tokens-and-rotating-refresh-tokens.md) | Own ES256 JWTs and rotating refresh-token families | 1 |
| [0009](0009-cookie-token-delivery-and-otp-login.md) | Cookie token delivery with antiforgery; email OTP login | 1 |
| [0010](0010-google-sign-in-oidc.md) | Google sign-in with the generic OIDC handler (not `AddGoogle`); account-linking rules | 1 |
| [0011](0011-markets-as-tenants.md) | Markets as tenants: global query filter + SaveChanges interceptor | 1 |
| [0012](0012-catalog-ownership-and-optimistic-concurrency.md) | Catalog ownership (BOLA) and optimistic concurrency with ETags | 1 |
| [0013](0013-ef-core-directly-no-repositories.md) | EF Core directly in handlers, no repository layer | 1 |

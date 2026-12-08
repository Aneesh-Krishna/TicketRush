# CLAUDE.md

TicketRush: .NET 10 modular monolith (Aspire, PostgreSQL, Redis, RabbitMQ), headed toward microservices.
Plan: `docs/TicketRush-Project-Plan.md`. Decisions: `docs/adr/`. Read these only when a task needs them.

## Layout
- `src/Api`: HTTP host. `src/Aspire`: AppHost and ServiceDefaults. `src/BuildingBlocks`: shared code.
- `src/Modules/<Name>/TicketRush.Modules.<Name>` (internals) and `.Contracts` (public surface).
- A module may reference another module's `.Contracts` only, never its internals. `tests/TicketRush.ArchitectureTests` enforces this.
- Package versions live in `Directory.Packages.props` (central package management). Never put a version in a `.csproj`.

## Commands
```
dotnet build -c Release
dotnet test -c Release --no-build                       # all tests
dotnet test --project tests/<Project> --filter-class "<Namespace.Class>"   # one class
dotnet format --verify-no-changes
```
CI (`.github/workflows/ci.yml`) runs restore (with NuGet audit), format check, build, test. Every change must pass all four.

## 1. Tests are part of every code change
- Any change to behavior ships with tests in the same change. No "tests later".
- New code: add tests for the happy path, edge cases (empty, null, limits, duplicates) and failure paths (invalid input, not found, unauthorized).
- Changed code: update the tests that cover it. If a test now fails, decide whether the code or the test is wrong; never weaken an assertion or delete a test just to get green. Say so when a test's expectation changed and why.
- Bug fix: first write a test that reproduces the bug and fails, then fix it.
- Refactor with no behavior change: existing tests must pass unchanged.
- Placement: unit tests in `tests/TicketRush.Modules.<Name>.Tests`, cross-module or API tests in `tests/TicketRush.IntegrationTests`. Create the project if it does not exist (xunit v3, add it to `TicketRush.slnx`, version from `Directory.Packages.props`).
- Name tests `Method_or_scenario_expected_result`. One behavior per test. No sleeps, no order dependence, no real network calls in unit tests.
- New module: add `.Contracts` project and reference it from the Api so the architecture tests pick it up.
- Before reporting done: run the affected tests, then the full suite and `dotnet format --verify-no-changes`. Report real results; if something was not run, say so.

## 2. Security comes first
Check every change against this list before finishing. If a change touches auth, payments, ticket inventory, user data or secrets, call out its security impact in the summary.
- **Input**: validate all external input (route, query, body, headers, messages) at the boundary. Enforce lengths, ranges and formats. Reject, don't sanitize-and-continue.
- **Data access**: parameterized queries / EF Core only. Never build SQL, shell commands or file paths from user input.
- **AuthN/AuthZ**: every endpoint requires auth unless explicitly marked public, with a reason. Check ownership on resource access (user A must not read or change user B's orders). Test the unauthorized and forbidden paths.
- **Secrets**: never commit secrets, connection strings with passwords, or keys. Use user-secrets, environment variables or Aspire parameters. Do not log secrets, tokens, passwords or full personal data.
- **Errors**: return ProblemDetails without stack traces or internal details to clients. Log the details server-side.
- **Concurrency**: ticket purchase and seat holds must be safe under parallel requests (no overselling). Use transactions, optimistic concurrency or locks, and idempotency keys for payment/order commands.
- **Abuse**: rate limit public and expensive endpoints. Bound page sizes and request body sizes.
- **Dependencies**: add packages only when needed, from reputable sources, with licenses compatible with ADR 0003. Do not suppress NuGet audit warnings.
- **Transport/config**: HTTPS, restrictive CORS, secure cookie flags. Don't relax them for convenience.
- Never disable a security check, analyzer or test to make something pass. If one blocks you, stop and ask.

## 3. Keep token use low without lowering quality
- Search before reading: use Grep/Glob to locate code, then read only the relevant file or line range. Don't read whole folders, `bin/`, `obj/`, `TestResults/`, `.vs/` or generated files.
- Don't re-read a file you just edited or already have in context.
- Make targeted edits instead of rewriting whole files.
- Run the narrowest test first (one class or project), the full suite once at the end. Pipe long output through `tail`/filters and look at failures, not passing noise.
- Don't spawn subagents unless asked; do the work directly.
- Replies: lead with the result, keep them short, no restating the request, no long summaries of diffs the user can see. Explain the why only where it is not obvious.
- Ask one clear question when a requirement is genuinely ambiguous, instead of guessing and redoing work.
- Saving tokens never justifies skipping tests, security checks or verification. Quality rules above win any conflict.

## Code conventions
- Follow `.editorconfig`; `dotnet format` is the source of truth.
- Vertical slices (ADR 0002): one folder per feature (endpoint + handler + validator + data access) inside a module. EF Core directly in handlers, no generic repository (ADR 0013). Keep module internals `internal`; expose only what `.Contracts` needs.
- Every EF Core query in a handler is tagged with its slice: `.TagWith("<Module>.<Feature>")` (e.g. `Catalog.GetEvent`), so pg_stat_statements (`docs/perf/query-review.sql`) and slow-command logs point back to it. Never turn on `EnableSensitiveDataLogging`: logs must not carry parameter values.
- Banned for licensing (ADR 0003): MediatR, AutoMapper, FluentAssertions, MassTransit v9+. Use the hand-written dispatcher, manual mapping, Shouldly or plain xUnit asserts.
- Significant design decision: add an ADR in `docs/adr/` from `0000-template.md`.

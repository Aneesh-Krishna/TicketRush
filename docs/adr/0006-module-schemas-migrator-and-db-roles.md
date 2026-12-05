# ADR-0006: One schema per module, a separate migrator, least-privilege database roles

- **Status:** Accepted
- **Date:** 2026-12-05

## Context
Modules need to store data in the one shared Postgres database without reaching into each other's tables, so
that extracting a module into its own service later (Phase 3) is a move, not a rewrite. Something also has to run
the EF Core migrations. If the Api applies them on startup, it must connect as a role that can create, alter and
drop tables, and then any SQL injection or bug in the Api has the same power. Security events also need an
audit trail that the Api cannot quietly edit afterwards.

## Options considered
1. **Api runs `Database.Migrate()` on startup as the database owner.** Simplest. But the Api always holds DDL
   rights, several replicas race to migrate, and a bad migration takes the Api down with it.
2. **Migration bundle or SQL scripts applied by CI.** No DDL rights at runtime. But it needs a pipeline step that
   doesn't exist yet, and local development would work differently from production.
3. **A separate migrator process (TicketRush.MigrationService), started first by the AppHost.** It connects as
   `ticketrush_migrator` (owns the schemas), applies every module's migrations, and exits. The Api starts only
   after it succeeds (`WaitForCompletion`) and connects as `ticketrush_app` (data only). Locally and in production
   the flow is the same. It costs one more project and a Postgres init script for the roles.

## Decision
Option 3. Each module has one internal DbContext with its own schema (`identity`, `catalog`; `audit` for the audit
log) and its own `__EFMigrationsHistory` table in that schema. `postgres-init/02-roles-and-schemas.sh` creates the
roles and schemas, owned by the migrator, and sets default privileges so every table the migrator creates is
usable by the app: SELECT/INSERT/UPDATE/DELETE in module schemas, only SELECT/INSERT in `audit`.

## Consequences
- The Api can't create, alter or drop anything, and can't change or delete audit rows: tests prove both.
- No migration needs a GRANT: default privileges cover new tables.
- A new module adds its schema to the init script (and to its default-privileges lines), one `Add<Module>Database()`
  call to the migrator, and a design-time factory for `dotnet ef`. An architecture test fails if the factory is missing.
- The init script runs only when the data volume is new. Changing passwords or adding a schema on an existing
  volume means rerunning the script (it is idempotent) or deleting the volume.
- Audit entries are saved in their own transaction, separate from the caller's DbContext. An audit write can
  succeed while the business change fails (or the reverse). That's acceptable for a security log. If an entry ever
  has to commit atomically with business data, write it through the outbox.

## What would make us revisit this
A module moves to its own database (Phase 3): its schema and role move with it. Or we need a reporting user:
add the `readonly` role from the plan the same way.

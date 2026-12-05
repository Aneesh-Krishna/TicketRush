#!/usr/bin/env bash
# Runs once, the first time the Postgres data volume is created, after 01-extensions.sql.
# Sets up least-privilege access to the TicketRush database:
#
#   ticketrush_migrator  owns the schemas, so it can create and change tables in them. Used only by
#                        TicketRush.MigrationService.
#   ticketrush_app       the Api. USAGE on the schemas, plus SELECT/INSERT/UPDATE/DELETE on module tables
#                        and SELECT/INSERT (only) on the audit log. Cannot create, alter or drop anything.
#
# Passwords come from environment variables (Aspire secret parameters, or the test fixture), never from this file.
# psql's :'name' syntax quotes them as SQL literals, so any character is safe.
#
# Safe to run again (every statement checks first or is idempotent); a rerun also resets both passwords:
#   docker exec <postgres-container> bash /docker-entrypoint-initdb.d/02-roles-and-schemas.sh
#
# Not `set -u`: the entrypoint *sources* this file when it isn't executable, and -u would leak into it.
set -e

: "${TICKETRUSH_MIGRATOR_PASSWORD:?TICKETRUSH_MIGRATOR_PASSWORD is not set}"
: "${TICKETRUSH_APP_PASSWORD:?TICKETRUSH_APP_PASSWORD is not set}"
TICKETRUSH_DATABASE="${TICKETRUSH_DATABASE:-ticketrush}"

psql -v ON_ERROR_STOP=1 --username "${POSTGRES_USER:-postgres}" --dbname postgres \
    -v db_name="$TICKETRUSH_DATABASE" \
    -v migrator_password="$TICKETRUSH_MIGRATOR_PASSWORD" \
    -v app_password="$TICKETRUSH_APP_PASSWORD" <<'EOSQL'

-- 1. Login roles. Created without privileges; everything they can do is granted below.
SELECT 'CREATE ROLE ticketrush_migrator'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ticketrush_migrator')\gexec
SELECT 'CREATE ROLE ticketrush_app'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ticketrush_app')\gexec

ALTER ROLE ticketrush_migrator WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    PASSWORD :'migrator_password';
ALTER ROLE ticketrush_app WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    PASSWORD :'app_password';

-- 2. The database. Created here (from template1, so it gets 01-extensions.sql's extensions) rather than by
--    Aspire, because the schemas below must exist before any app connects. Aspire's own CREATE DATABASE
--    later finds it and skips. Owned by the superuser: neither app role can drop or rename it.
SELECT format('CREATE DATABASE %I', :'db_name')
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = :'db_name')\gexec

-- PUBLIC gets CONNECT and TEMP on every new database by default. Take both away; only our roles may connect.
REVOKE ALL ON DATABASE :"db_name" FROM PUBLIC;
GRANT CONNECT ON DATABASE :"db_name" TO ticketrush_migrator, ticketrush_app;

\connect :db_name

-- 3. Nobody but the superuser creates objects in public (Postgres 15+ already defaults to this; be explicit).
REVOKE CREATE ON SCHEMA public FROM PUBLIC;

-- 4. One schema per module, owned by the migrator: the owner can create, alter and drop tables in it.
--    A new module adds its schema here, and to the module list in step 5.
CREATE SCHEMA IF NOT EXISTS identity AUTHORIZATION ticketrush_migrator;
CREATE SCHEMA IF NOT EXISTS catalog  AUTHORIZATION ticketrush_migrator;
CREATE SCHEMA IF NOT EXISTS audit    AUTHORIZATION ticketrush_migrator;

-- The app may look inside the schemas (USAGE) but not create anything in them (no CREATE).
GRANT USAGE ON SCHEMA identity, catalog, audit TO ticketrush_app;

-- 5. Module tables: every table the migrator creates from now on is readable and writable by the app.
--    (Default privileges apply to objects created later, which is exactly when migrations run.)
ALTER DEFAULT PRIVILEGES FOR ROLE ticketrush_migrator IN SCHEMA identity, catalog
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO ticketrush_app;
ALTER DEFAULT PRIVILEGES FOR ROLE ticketrush_migrator IN SCHEMA identity, catalog
    GRANT USAGE, SELECT ON SEQUENCES TO ticketrush_app;

-- 6. Audit log: append-only by permission. The app can add and read entries, never change or remove them
--    (no UPDATE, DELETE or TRUNCATE), even through a bug or SQL injection.
ALTER DEFAULT PRIVILEGES FOR ROLE ticketrush_migrator IN SCHEMA audit
    GRANT SELECT, INSERT ON TABLES TO ticketrush_app;
EOSQL

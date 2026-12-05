-- Runs once, the first time the Postgres data volume is created.
-- Extensions are created in template1 so every database created later
-- (including "ticketrush", which 02-roles-and-schemas.sh creates) inherits them.
--
-- Why here and not in an EF Core migration: CREATE EXTENSION needs superuser (these extensions are not "trusted"),
-- and migrations run as ticketrush_migrator, which is deliberately not one. This script runs as the superuser.
\connect template1

-- Per-statement stats (calls, total and mean time, rows) for the weekly query review: docs/perf/query-review.sql.
-- Collects only because the AppHost preloads it (shared_preload_libraries); this creates the view to read them.
CREATE EXTENSION IF NOT EXISTS pg_stat_statements;
CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE EXTENSION IF NOT EXISTS vector;
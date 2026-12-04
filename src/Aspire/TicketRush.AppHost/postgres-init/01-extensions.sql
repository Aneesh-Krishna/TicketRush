-- Runs once, the first time the Postgres data volume is created.
-- Extensions are created in template1 so every database created later
-- (including "ticketrush", which Aspire creates) inherits them.
\connect template1
CREATE EXTENSION IF NOT EXISTS pg_stat_statements;
CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE EXTENSION IF NOT EXISTS vector;
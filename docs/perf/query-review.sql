-- Weekly query review: the top N statements in pg_stat_statements, by total time and by mean time.
-- See "Continuous query optimization" in docs/TicketRush-Project-Plan.md, and log every change in docs/perf/metrics.md.
--
-- Run as the superuser (the only role that sees every role's query text), against the ticketrush database:
--   docker exec -i <postgres-container> psql -U postgres -d ticketrush -f - < docs/perf/query-review.sql
--   docker exec -i <postgres-container> psql -U postgres -d ticketrush -v top=20 -v role=ticketrush_migrator -f - < docs/perf/query-review.sql
-- (The Aspire dashboard shows the container's name; `docker ps --filter name=postgres` finds it too.)
--
-- Variables (psql -v name=value):
--   top   rows per list                  default 10
--   role  whose statements to show       default ticketrush_app (the Api). ticketrush_migrator = migrations; '' = all
--
-- Reading it:
--   * total time  = where the database spends its time overall. Fix these first: a 2 ms query called a million
--                   times costs more than a 2 s report run once.
--   * mean time   = the slowest statements per call: the ones a user waits on.
--   * tag         = TagWith("Feature.Name") from the handler, so each row points back to its slice. "(untagged)"
--                   is SaveChanges or a handler that is missing its tag. pg_stat_statements groups statements by
--                   their normalized SQL and ignores comments, so two slices running the identical query share a
--                   row, under the tag it saw first.
--   * hit %       = share of blocks found in shared buffers. Low on a hot query = it reads from disk.
--   * values never appear: pg_stat_statements stores constants and parameters as $1, $2...

\if :{?top}
\else
    \set top 10
\endif
\if :{?role}
\else
    \set role ticketrush_app
\endif

\pset footer off

-- Since when these numbers were collected (reset after every review; see the end of this file).
SELECT stats_reset AS collecting_since,
       dealloc     AS evicted_statements -- > 0: pg_stat_statements.max is too small and some rows were dropped
FROM pg_stat_statements_info;

-- The statements this review covers: this database, the chosen role, top-level only (no statements run
-- inside functions), and never this script's own queries.
\set QUIET on
CREATE TEMP VIEW review AS
SELECT s.calls,
       s.total_exec_time,
       s.mean_exec_time,
       s.max_exec_time,
       s.stddev_exec_time,
       s.rows,
       s.shared_blks_hit,
       s.shared_blks_read,
       coalesce(substring(s.query FROM '^-- ([^\n]*)'), '(untagged)') AS tag,
       left(regexp_replace(s.query, '\s+', ' ', 'g'), 160)     AS query,
       s.queryid
FROM pg_stat_statements AS s
WHERE s.dbid = (SELECT oid FROM pg_database WHERE datname = current_database())
  AND s.toplevel
  AND (:'role' = '' OR s.userid = (SELECT oid FROM pg_roles WHERE rolname = :'role'))
  AND s.query NOT LIKE '%pg_stat_statements%';
\set QUIET off

\echo
\echo '== Top statements by TOTAL time =='
SELECT tag,
       calls,
       round(total_exec_time::numeric, 1)                                       AS total_ms,
       round((100 * total_exec_time / nullif(sum(total_exec_time) OVER (), 0))::numeric, 1) AS pct_of_total,
       round(mean_exec_time::numeric, 2)                                        AS mean_ms,
       round((rows::numeric / nullif(calls, 0)), 1)                             AS rows_per_call,
       round(100.0 * shared_blks_hit / nullif(shared_blks_hit + shared_blks_read, 0), 1) AS hit_pct,
       query,
       queryid
FROM review
ORDER BY total_exec_time DESC
LIMIT :top;

\echo
\echo '== Top statements by MEAN time =='
SELECT tag,
       calls,
       round(mean_exec_time::numeric, 2)                                        AS mean_ms,
       round(max_exec_time::numeric, 2)                                         AS max_ms,
       round(stddev_exec_time::numeric, 2)                                      AS stddev_ms,
       round(total_exec_time::numeric, 1)                                       AS total_ms,
       round((rows::numeric / nullif(calls, 0)), 1)                             AS rows_per_call,
       query,
       queryid
FROM review
ORDER BY mean_exec_time DESC
LIMIT :top;

\set QUIET on
DROP VIEW review;

-- Next: pick one row to improve (EXPLAIN (ANALYZE, BUFFERS) it) or write down why it's fine, add a row to
-- docs/perf/metrics.md, then start a fresh collection window for next week:
--   SELECT pg_stat_statements_reset();

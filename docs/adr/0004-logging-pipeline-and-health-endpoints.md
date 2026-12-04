# ADR-0004: One logging pipeline (Serilog), and health endpoints on an internal port

- **Status:** Accepted
- **Date:** 2026-12-04

## Context
Two platform decisions from Phase 1's plumbing step need writing down.

**Logging.** The Aspire ServiceDefaults register the OpenTelemetry logger provider, which exports every `ILogger` line over OTLP. The plan also wants Serilog (structured logs, LogContext for the correlation ID, a destructuring/masking policy, request logging). If both export, every log line reaches the dashboard twice, and the two copies differ (only the Serilog one has the CorrelationId), which is worse than useless when debugging.

**Health endpoints.** `/alive` (liveness: the "self" check only) and `/health` (readiness: every check, including the Postgres check that Aspire.Npgsql adds) were mapped only in Development. Production needs them, because Nginx and Kubernetes probe them. But they must not be public: they are unauthenticated, they cost a database round trip, and they reveal whether our dependencies are down.

## Options considered
Logging:
1. **OpenTelemetry logger only, no Serilog.** Fewest packages. But no LogContext, no destructuring policies, and no request-summary middleware; we would rebuild them.
2. **Both, with the OTel provider filtering out Serilog's lines.** Two pipelines to configure and keep in step; easy to break.
3. **Serilog only, exporting over OTLP itself (`Serilog.Sinks.OpenTelemetry`).** One place for levels, enrichers and masking. Traces and metrics stay on the OpenTelemetry SDK.

Health endpoints:
1. **Development only (template default).** Probes can't work in production.
2. **Public, behind `RequireAuthorization`.** Probes (kubelet, Nginx) don't carry tokens.
3. **`RequireHost("*:8081")`.** Matches the `Host` header, which the client controls: anyone can send `Host: x:8081` to the public port and reach the endpoint.
4. **A separate management port, checked against the connection's real local port.** The load balancer only forwards the public port, so the management port is unreachable from outside.

## Decision
- **Serilog is the only logging pipeline.** `AddSerilog(..., writeToProviders: false)` replaces Microsoft's `ILoggerFactory`, and the ServiceDefaults no longer call `builder.Logging.AddOpenTelemetry`. Serilog writes to: the console; the Aspire dashboard over OTLP (endpoint, protocol, API-key header and resource attributes from the `OTEL_*` variables Aspire injects; no export if they are absent); and Seq over its OTLP endpoint. Each destination gets each line once. Log levels live in the `Serilog` section of appsettings (`Microsoft.AspNetCore` at Warning, because `UseSerilogRequestLogging` replaces its per-request lines, and those lines are written before any middleware runs, so they could never carry a correlation ID).
- **Health endpoints:** In Development, served on every port, as before. Everywhere else, served only on `HealthEndpoints:ManagementPort` (checked with `HttpContext.Connection.LocalPort`); other ports get 404. Both are `AllowAnonymous` (so a future fallback "authenticated" policy can't break the probes) and excluded from HTTP metrics and tracing. The body is only `Healthy`/`Degraded`/`Unhealthy`, never which check failed. The port is required outside Development: startup fails (`ValidateOnStart`) without it.

## Consequences
- **Easier:** one place to configure logging; the correlation ID, trace ID and PII masking apply to every line; logs link to traces through the trace and span IDs Serilog stamps on each event.
- **Harder:** Serilog owns logging, so OpenTelemetry's log features (log processors, the OTel logs SDK) aren't used. Aspire.Seq's log exporter is registered but receives nothing (Serilog's factory ignores providers); Seq gets traces from Aspire.Seq and logs from Serilog.
- **We now have to:** in each deployment, set `HealthEndpoints__ManagementPort` (e.g. 8081), make Kestrel listen on it (`ASPNETCORE_HTTP_PORTS=8080;8081`), point liveness probes at `:8081/alive` and readiness at `:8081/health`, and never publish 8081 through Nginx or the ingress. With TLS terminated at Nginx, probes use plain HTTP on 8081; `UseHttpsRedirection` doesn't redirect them, because no HTTPS port is configured in the container.
- **Not covered by masking:** an object logged without `@` is captured with `ToString()`, and a record's `ToString()` prints every member. Don't log request objects that hold secrets that way. Exception messages are logged as they are.

## What would make us revisit this
- Logging: we need OpenTelemetry log processors (e.g. tail-based sampling of logs with traces), or Serilog's OTLP sink falls behind the OTel spec.
- Health: we move to Kubernetes with NetworkPolicies that already isolate probe traffic, or Nginx Plus/Envoy active health checks need a different path.

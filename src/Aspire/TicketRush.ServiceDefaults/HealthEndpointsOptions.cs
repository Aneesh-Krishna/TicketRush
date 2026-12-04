using System.ComponentModel.DataAnnotations;

namespace Microsoft.Extensions.Hosting;

/// <summary>Where the /health and /alive probes are served outside Development. See ADR 0004.</summary>
public sealed class HealthEndpointsOptions
{
    public const string SectionName = "HealthEndpoints";

    /// <summary>
    /// Internal port the probes answer on (e.g. 8081). Kestrel must also listen on it (ASPNETCORE_HTTP_PORTS=8080;8081),
    /// and only the orchestrator should reach it: never publish it through the load balancer or ingress.
    /// Required outside Development; startup fails without it.
    /// </summary>
    [Range(1, 65535)]
    public int? ManagementPort { get; init; }
}

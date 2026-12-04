# TicketRush: Setup Guide (Phase 0: Groundwork)

This guide takes you from an empty folder to the Phase 0 "Done when" in [TicketRush-Project-Plan.md](TicketRush-Project-Plan.md#phase-0-groundwork-1-week):

> A fresh clone runs with one command, CI is green, and three ADRs are written.

Every step says **what** to do and **why**, because the "why" is what you will be asked in interviews. The commands are for **PowerShell on Windows**. Where a step creates a file, the full file content is given.

> **Tested on 3 Dec 2026** with .NET SDK 10.0.404, Aspire 17.0.0, xUnit v3 templates 4.0.3 and Docker 27.4. The whole flow below was run start to finish: build, tests, format check and a full `dotnet run` of the AppHost with all containers healthy. If your template versions are newer, use the versions your templates generate (see [Step 6](#step-6-turn-on-central-package-management)).

---

## Contents

0. [What you will have at the end](#what-you-will-have-at-the-end)
1. [Install the prerequisites](#step-1-install-the-prerequisites)
2. [Create the repository](#step-2-create-the-repository)
3. [Add the repo-wide config files](#step-3-add-the-repo-wide-config-files)
4. [Install the project templates](#step-4-install-the-project-templates)
5. [Create the projects](#step-5-create-the-projects)
6. [Turn on Central Package Management](#step-6-turn-on-central-package-management)
7. [Wire up project references](#step-7-wire-up-project-references)
8. [Write the module entry points](#step-8-write-the-module-entry-points)
9. [Write the Api host](#step-9-write-the-api-host)
10. [Write the Aspire AppHost (Postgres, Redis, RabbitMQ, Seq)](#step-10-write-the-aspire-apphost)
11. [Write the architecture tests](#step-11-write-the-architecture-tests)
12. [Build, test and format locally](#step-12-build-test-and-format-locally)
13. [Run everything with one command](#step-13-run-everything-with-one-command)
14. [Add the docs folders and the first three ADRs](#step-14-add-the-docs-folders-and-the-first-three-adrs)
15. [Add the README](#step-15-add-the-readme)
16. [Add GitHub Actions CI](#step-16-add-github-actions-ci)
17. [Commit and push](#step-17-commit-and-push)
18. [Phase 0 checklist](#step-18-phase-0-checklist)
- [Troubleshooting](#troubleshooting)
- [What comes next (Phase 1)](#what-comes-next-phase-1)

---

## What you will have at the end

```
ticketrush/
├─ .github/workflows/ci.yml
├─ docs/
│  ├─ adr/            0001, 0002, 0003 + template
│  ├─ architecture/
│  ├─ journal/
│  ├─ perf/metrics.md
│  └─ questions.md
├─ labs/
├─ load-tests/
├─ src/
│  ├─ Aspire/
│  │  ├─ TicketRush.AppHost/          (starts Postgres, Redis, RabbitMQ, Seq and the Api)
│  │  └─ TicketRush.ServiceDefaults/  (OpenTelemetry, health checks, resilience)
│  ├─ Api/TicketRush.Api/             (the one host in the monolith)
│  ├─ BuildingBlocks/TicketRush.BuildingBlocks/   (plumbing only, never domain models)
│  └─ Modules/
│     ├─ Identity/  TicketRush.Modules.Identity  + .Contracts
│     └─ Catalog/   TicketRush.Modules.Catalog   + .Contracts
├─ tests/TicketRush.ArchitectureTests/
├─ .editorconfig  .gitattributes  .gitignore
├─ Directory.Build.props  Directory.Packages.props  global.json
├─ README.md
└─ TicketRush.slnx
```

---

## Step 1: Install the prerequisites

| Tool | Why you need it | Install |
|---|---|---|
| .NET 10 SDK | The plan targets .NET 10 LTS | `winget install Microsoft.DotNet.SDK.10` |
| Docker Desktop (WSL 2 backend) | Aspire runs Postgres, Redis, RabbitMQ and Seq as containers; Testcontainers needs it from Phase 1 | `winget install Docker.DockerDesktop` |
| Git | Version control | `winget install Git.Git` |
| GitHub CLI (optional) | Create the GitHub repo from the terminal | `winget install GitHub.cli` |
| An IDE | Visual Studio 2026, JetBrains Rider, or VS Code with the C# Dev Kit | your choice |

Check them (open a **new** terminal after installing):

```powershell
dotnet --list-sdks          # expect a 10.0.x line
docker info --format "{{.ServerVersion}} {{.OSType}}"   # expect "... linux"
git --version
```

Trust the ASP.NET Core HTTPS development certificate (a Windows dialog asks you to confirm):

```powershell
dotnet dev-certs https --trust
```

**Why:** the Aspire dashboard and the Api use HTTPS locally. An untrusted cert gives browser warnings and failed calls between services.

Make sure Docker Desktop is **running** (whale icon in the tray) before Step 13.

---

## Step 2: Create the repository

Pick a folder for the code. This guide uses `C:\Learning\ticketrush`; any path works.

```powershell
mkdir C:\Learning\ticketrush
cd C:\Learning\ticketrush
git init -b main
```

Copy the plan into the repo, so the plan, the ADRs and the code stay together:

```powershell
mkdir docs
copy "C:\Learning\Backend project\TicketRush-Project-Plan.md" docs\
copy "C:\Learning\Backend project\TicketRush-Setup-Guide.md"  docs\
```

---

## Step 3: Add the repo-wide config files

These files apply to every project in the repo. Setting them up first means each project you add later inherits the same rules automatically.

### 3.1 `global.json`: pin the SDK

```powershell
dotnet new globaljson --sdk-version 10.0.100 --roll-forward latestFeature
```

**Why:** every machine and the CI runner build with the same SDK major/minor version. `latestFeature` allows any 10.0.x patch (10.0.1xx, 2xx, 3xx, 4xx...), so you get security fixes without editing the file.

> In Step 5 the xUnit v3 template adds a `"test": { "runner": "Microsoft.Testing.Platform" }` section to this file. **Keep it**: `dotnet test` on .NET 10 needs it to run xUnit v3 tests.

### 3.2 `.gitignore`

```powershell
dotnet new gitignore
```

### 3.3 `.gitattributes`: one line-ending style

Create `.gitattributes` with this content:

```gitattributes
* text=auto eol=lf
*.cmd text eol=crlf
*.bat text eol=crlf
*.ps1 text eol=crlf
```

**Why:** you write code on Windows (CRLF), but CI runs on Linux (LF). Without this, `dotnet format --verify-no-changes` passes on your machine and fails in CI with `WHITESPACE` errors. This setting was needed during testing of this guide.

### 3.4 `.editorconfig`: code style

```powershell
dotnet new editorconfig
```

Then make two edits in the generated `.editorconfig`:

1. Directly under the first `[*]` section header, add `end_of_line = lf`:

   ```ini
   # All files
   [*]
   end_of_line = lf
   indent_style = space
   ```

2. Find `insert_final_newline = false` (in the `[*.cs]` section) and change it to `true`.

**Why:** with `end_of_line` set, the formatter behaves the same on Windows and Linux. A final newline keeps Git diffs clean.

### 3.5 `Directory.Build.props`: build rules for every project

Create `Directory.Build.props`:

```xml
<Project>
  <PropertyGroup>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>

    <!-- Quality gates: a warning is a failed build -->
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest</AnalysisLevel>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>

    <!-- Supply chain: a known-vulnerable package (direct or transitive) fails the build -->
    <NuGetAudit>true</NuGetAudit>
    <NuGetAuditMode>all</NuGetAuditMode>
    <NuGetAuditLevel>low</NuGetAuditLevel>
  </PropertyGroup>
</Project>
```

**Why each setting:**

| Setting | What it gives you | Interview angle |
|---|---|---|
| `Nullable` | The compiler warns about possible null dereferences | "How do you avoid `NullReferenceException`?" |
| `TreatWarningsAsErrors` | Warnings can't pile up and be ignored | Quality gates in CI |
| `AnalysisLevel=latest` | The newest .NET code analyzers run in the build | Static analysis. Move to `latest-recommended` later for stricter rules |
| `EnforceCodeStyleInBuild` | `.editorconfig` style rules run in the build, not just the IDE | Consistent code across a team |
| `NuGetAudit*` | `dotnet restore` checks every package against the GitHub Advisory Database; with warnings as errors, a vulnerable package breaks the build | "How do you evaluate and secure dependencies?" |

> Don't create `Directory.Packages.props` yet. If it exists while the templates run, their automatic restore fails (`NU1008`). You'll add it in Step 6.

---

## Step 4: Install the project templates

```powershell
dotnet new install Aspire.ProjectTemplates
dotnet new install xunit.v3.templates
```

**Why:** the Aspire templates create the AppHost and ServiceDefaults projects; the xUnit v3 template creates test projects on the current xUnit version. The SDK's built-in `xunit` template is still v2.

---

## Step 5: Create the projects

Run from the repo root:

```powershell
dotnet new sln -n TicketRush

# Aspire: orchestration + shared service defaults
dotnet new aspire-apphost         -n TicketRush.AppHost         -o src/Aspire/TicketRush.AppHost
dotnet new aspire-servicedefaults -n TicketRush.ServiceDefaults -o src/Aspire/TicketRush.ServiceDefaults

# The single host of the modular monolith
dotnet new webapi -n TicketRush.Api -o src/Api/TicketRush.Api

# Plumbing shared by modules (outbox, logging helpers later). Never domain models.
dotnet new classlib -n TicketRush.BuildingBlocks -o src/BuildingBlocks/TicketRush.BuildingBlocks

# Modules: implementation + public contracts
dotnet new classlib -n TicketRush.Modules.Identity           -o src/Modules/Identity/TicketRush.Modules.Identity
dotnet new classlib -n TicketRush.Modules.Identity.Contracts -o src/Modules/Identity/TicketRush.Modules.Identity.Contracts
dotnet new classlib -n TicketRush.Modules.Catalog            -o src/Modules/Catalog/TicketRush.Modules.Catalog
dotnet new classlib -n TicketRush.Modules.Catalog.Contracts  -o src/Modules/Catalog/TicketRush.Modules.Catalog.Contracts

# Tests
dotnet new xunit3 -n TicketRush.ArchitectureTests -o tests/TicketRush.ArchitectureTests
```

Delete the template placeholder files:

```powershell
Get-ChildItem src, tests -Recurse -Include Class1.cs, UnitTest1.cs, *.http | Remove-Item
```

Then remove the weather-forecast sample from `src/Api/TicketRush.Api/Program.cs`. You'll rewrite that file in Step 9.

**Fix the test project's target framework.** The xUnit v3 template targets `net8.0`. In `tests/TicketRush.ArchitectureTests/TicketRush.ArchitectureTests.csproj` change:

```xml
<TargetFramework>net8.0</TargetFramework>
```
to
```xml
<TargetFramework>net10.0</TargetFramework>
```

**Add every project to the solution.** `dotnet new` doesn't do it for you:

```powershell
dotnet sln add (Get-ChildItem src, tests -Recurse -Filter *.csproj | ForEach-Object FullName)
```

**Why this layout:** each module has two projects. `TicketRush.Modules.X` is the implementation; `TicketRush.Modules.X.Contracts` is the only thing other modules may reference. This makes boundaries visible in the project graph and enforceable by tests (Step 11). It's also what makes the Phase 5 extraction cheap: a module's `.Contracts` becomes the service's public API.

> On .NET 10, `dotnet new sln` creates the new XML solution format, `TicketRush.slnx`. Visual Studio, Rider and the `dotnet` CLI all open it.

---

## Step 6: Turn on Central Package Management

Central Package Management (CPM) keeps every NuGet version in one file, `Directory.Packages.props`. Projects list packages **without** versions.

**Why:** across 10+ projects (and later 6 services) you never end up with two versions of the same package, and upgrading means editing one line. Dependabot (Phase 1) also opens one PR per package instead of one per project.

### 6.1 Create `Directory.Packages.props`

Create it at the repo root. The versions below are the ones the templates generated on 3 Dec 2026. **If your templates wrote newer versions** into the `.csproj` files, use those instead (look at the `Version="..."` attributes before you remove them in 6.2).

```xml
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>

  <ItemGroup Label="Aspire hosting (AppHost only)">
    <PackageVersion Include="Aspire.Hosting.AppHost" Version="17.0.0" />
    <PackageVersion Include="Aspire.Hosting.Dotnet" Version="17.0.0" />
    <PackageVersion Include="Aspire.Hosting.PostgreSQL" Version="17.0.0" />
    <PackageVersion Include="Aspire.Hosting.Redis" Version="17.0.0" />
    <PackageVersion Include="Aspire.Hosting.RabbitMQ" Version="17.0.0" />
    <PackageVersion Include="Aspire.Hosting.Seq" Version="17.0.0" />
  </ItemGroup>

  <ItemGroup Label="Aspire client integrations">
    <PackageVersion Include="Aspire.Npgsql" Version="17.0.0" />
    <PackageVersion Include="Aspire.Seq" Version="17.0.0" />
  </ItemGroup>

  <ItemGroup Label="ServiceDefaults">
    <PackageVersion Include="Microsoft.Extensions.Http.Resilience" Version="10.10.0" />
    <PackageVersion Include="Microsoft.Extensions.ServiceDiscovery" Version="10.10.0" />
    <PackageVersion Include="OpenTelemetry.Exporter.OpenTelemetryProtocol" Version="1.18.0" />
    <PackageVersion Include="OpenTelemetry.Extensions.Hosting" Version="1.18.0" />
    <PackageVersion Include="OpenTelemetry.Instrumentation.AspNetCore" Version="1.18.0" />
    <PackageVersion Include="OpenTelemetry.Instrumentation.Http" Version="1.18.0" />
    <PackageVersion Include="OpenTelemetry.Instrumentation.Runtime" Version="1.18.0" />
  </ItemGroup>

  <ItemGroup Label="API">
    <PackageVersion Include="Microsoft.AspNetCore.OpenApi" Version="10.0.15" />
  </ItemGroup>

  <ItemGroup Label="Testing">
    <PackageVersion Include="xunit.v3.mtp-v2" Version="4.0.3" />
  </ItemGroup>
</Project>
```

To check the latest version of any package: `dotnet package search Aspire.Hosting.PostgreSQL --exact-match`.

### 6.2 Remove the versions from the `.csproj` files

With CPM on, a `Version=` on a `<PackageReference>` is an error (`NU1008`). This command strips them all:

```powershell
Get-ChildItem src, tests -Recurse -Filter *.csproj | ForEach-Object {
    $text = Get-Content $_.FullName -Raw
    $text -replace '(<PackageReference Include="[^"]+") Version="[^"]+"', '$1' |
        Set-Content $_.FullName -NoNewline -Encoding utf8
}
```

Check that nothing is left (no output means you're done):

```powershell
Select-String -Path (Get-ChildItem src, tests -Recurse -Filter *.csproj) -Pattern 'PackageReference.*Version='
```

From now on, `dotnet add package X` adds a version-less reference to the `.csproj`. If the package isn't in `Directory.Packages.props` yet, add a `<PackageVersion>` line for it there first.

---

## Step 7: Wire up project references

```powershell
# The Api hosts the modules and uses the service defaults
dotnet add src/Api/TicketRush.Api reference src/Aspire/TicketRush.ServiceDefaults src/Modules/Identity/TicketRush.Modules.Identity src/Modules/Catalog/TicketRush.Modules.Catalog

# Each module references its own Contracts and BuildingBlocks. Nothing else.
dotnet add src/Modules/Identity/TicketRush.Modules.Identity reference src/Modules/Identity/TicketRush.Modules.Identity.Contracts src/BuildingBlocks/TicketRush.BuildingBlocks
dotnet add src/Modules/Catalog/TicketRush.Modules.Catalog   reference src/Modules/Catalog/TicketRush.Modules.Catalog.Contracts   src/BuildingBlocks/TicketRush.BuildingBlocks

# Architecture tests see every module through the Api
dotnet add tests/TicketRush.ArchitectureTests reference src/Api/TicketRush.Api
```

The module projects need ASP.NET Core types (`IEndpointRouteBuilder`, `TypedResults`) to map their own endpoints. Add this to **both** `TicketRush.Modules.Identity.csproj` and `TicketRush.Modules.Catalog.csproj`, before `</Project>`:

```xml
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>
```

Do **not** add it to the `.Contracts` projects. Contracts are plain C# (DTOs, interfaces, integration events), so they can later be shared with a gRPC client or a worker service that isn't a web app. Step 11 tests this.

> The AppHost does **not** reference the Api project. In Aspire 17 the AppHost adds projects by path (Step 10), not through a project reference.

---

## Step 8: Write the module entry points

Each module exposes one `AddXxxModule()` (services) and one `MapXxxModule()` (endpoints). The Api calls those two methods and nothing else from the module.

**Why:** moving a module into its own host in Phase 5 or 9 then means creating a new `Program.cs` that calls the same two methods.

`src/Modules/Identity/TicketRush.Modules.Identity/IdentityModule.cs`:

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TicketRush.Modules.Identity;

public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Phase 1: register this module's DbContext (schema "identity"), validators and handlers here.
        return services;
    }

    public static IEndpointRouteBuilder MapIdentityModule(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/identity").WithTags("Identity");

        // Placeholder so you can see the module is wired up. Replace in Phase 1.
        group.MapGet("/ping", () => TypedResults.Ok(new { module = "identity" }));

        return endpoints;
    }
}
```

`src/Modules/Catalog/TicketRush.Modules.Catalog/CatalogModule.cs`: same shape, with `Catalog` / `catalog` in place of `Identity` / `identity`:

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TicketRush.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Phase 1: register this module's DbContext (schema "catalog"), validators and handlers here.
        return services;
    }

    public static IEndpointRouteBuilder MapCatalogModule(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/catalog").WithTags("Catalog");

        // Placeholder so you can see the module is wired up. Replace in Phase 1.
        group.MapGet("/ping", () => TypedResults.Ok(new { module = "catalog" }));

        return endpoints;
    }
}
```

Give each Contracts project and BuildingBlocks one type, so the assembly isn't empty and the tests can load it:

`src/Modules/Identity/TicketRush.Modules.Identity.Contracts/IdentityContractsAssembly.cs`:

```csharp
namespace TicketRush.Modules.Identity.Contracts;

/// <summary>Public surface of the Identity module. Other modules may reference only this project.</summary>
public static class IdentityContractsAssembly;
```

`src/Modules/Catalog/TicketRush.Modules.Catalog.Contracts/CatalogContractsAssembly.cs`:

```csharp
namespace TicketRush.Modules.Catalog.Contracts;

/// <summary>Public surface of the Catalog module. Other modules may reference only this project.</summary>
public static class CatalogContractsAssembly;
```

`src/BuildingBlocks/TicketRush.BuildingBlocks/BuildingBlocksAssembly.cs`:

```csharp
namespace TicketRush.BuildingBlocks;

/// <summary>Cross-cutting plumbing only (outbox, logging helpers). Never domain models.</summary>
public static class BuildingBlocksAssembly;
```

---

## Step 9: Write the Api host

Two client packages are added here. Following plan rule 6 ("explain before you add"):

| Package | Problem it solves | Without it |
|---|---|---|
| `Aspire.Npgsql` | Registers an `NpgsqlDataSource` from the connection string the AppHost injects, plus a health check, tracing and metrics for Postgres | Read the connection string and register `NpgsqlDataSource` yourself, add `AspNetCore.HealthChecks.NpgSql` |
| `Aspire.Seq` | Sends logs and traces to Seq over OTLP | Configure an extra OTLP exporter by hand, or use `Serilog.Sinks.Seq` (Phase 1 adds Serilog anyway) |

```powershell
cd src/Api/TicketRush.Api
dotnet add package Aspire.Npgsql
dotnet add package Aspire.Seq
cd ../../..
```

Replace `src/Api/TicketRush.Api/Program.cs` with:

```csharp
using TicketRush.Modules.Catalog;
using TicketRush.Modules.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();                 // OpenTelemetry, health checks, resilience, service discovery
builder.AddNpgsqlDataSource("ticketrush");    // connection string injected by the AppHost
builder.AddSeqEndpoint("seq");                // also send logs and traces to Seq

builder.Services.AddOpenApi();

builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapDefaultEndpoints();                    // /health and /alive
app.MapIdentityModule();
app.MapCatalogModule();

app.Run();
```

**Why `"ticketrush"` and `"seq"`:** these are resource names from the AppHost (Step 10). Aspire injects `ConnectionStrings__ticketrush` and `ConnectionStrings__seq` as environment variables into the Api, so no connection string ever goes into `appsettings.json`.

**Why `/health` vs `/alive`:** `/alive` = liveness (is the process up?); `/health` = readiness (are dependencies like Postgres reachable?). The plan comes back to this in Phases 1 and 9. By default the ServiceDefaults template maps both only in Development.

---

## Step 10: Write the Aspire AppHost

The AppHost is a small C# program that starts your containers and projects, wires connection strings between them, and opens a dashboard with logs, traces and metrics. It's your "one command" for local development.

### 10.1 Add the hosting integrations

```powershell
cd src/Aspire/TicketRush.AppHost
dotnet add package Aspire.Hosting.PostgreSQL
dotnet add package Aspire.Hosting.Redis
dotnet add package Aspire.Hosting.RabbitMQ
dotnet add package Aspire.Hosting.Seq
cd ../../..
```

### 10.2 Postgres init script

Create `src/Aspire/TicketRush.AppHost/postgres-init/01-extensions.sql`:

```sql
-- Runs once, the first time the Postgres data volume is created.
-- Extensions are created in template1 so every database created later
-- (including "ticketrush", which Aspire creates) inherits them.
\connect template1
CREATE EXTENSION IF NOT EXISTS pg_stat_statements;
CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE EXTENSION IF NOT EXISTS vector;
```

**Why `template1`:** Postgres init scripts run before Aspire creates the `ticketrush` database. Every new database is copied from `template1`, so installing the extensions there means `ticketrush` (and later `catalog_db`, `booking_db`...) get them automatically.

| Extension | Used for | Phase |
|---|---|---|
| `pg_stat_statements` | Top-N slow queries, the weekly query review | 1 onward |
| `pg_trgm` | Typo-tolerant search, `LIKE '%x%'` with an index | 6 |
| `vector` (pgvector) | Embeddings + HNSW index for semantic search | 6 |

### 10.3 `AppHost.cs`

Replace `src/Aspire/TicketRush.AppHost/AppHost.cs` with:

```csharp
var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL 17 with pgvector. pg_stat_statements and auto_explain are preloaded so
// slow queries are visible from day one (see "Continuous query optimization" in the plan).
var postgres = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "pg17")
    .WithArgs(
        "-c", "shared_preload_libraries=pg_stat_statements,auto_explain",
        "-c", "pg_stat_statements.track=all",
        "-c", "auto_explain.log_min_duration=50ms",
        "-c", "auto_explain.log_analyze=on")
    .WithInitFiles("./postgres-init")
    .WithDataVolume("ticketrush-postgres-data")
    .WithLifetime(ContainerLifetime.Persistent);

var db = postgres.AddDatabase("ticketrush");

var redis = builder.AddRedis("redis")
    .WithLifetime(ContainerLifetime.Persistent);

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithManagementPlugin()
    .WithLifetime(ContainerLifetime.Persistent);

var seq = builder.AddSeq("seq")
    .WithLifetime(ContainerLifetime.Persistent);

builder.AddDotnetProject("api", "../../Api/TicketRush.Api/TicketRush.Api.csproj")
    .WithReference(db).WaitFor(db)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithReference(seq).WaitFor(seq);

builder.Build().Run();
```

**Why each piece:**

- **`pgvector/pgvector:pg17` image**: the official Postgres image plus pgvector, so you don't need a custom Dockerfile for Phase 6.
- **`WithArgs(... shared_preload_libraries ...)`**: `pg_stat_statements` and `auto_explain` must be loaded at server start. `auto_explain` writes the execution plan of any query over 50 ms to the Postgres log. This is the "always on" part of the plan's continuous query optimization loop.
- **`WithDataVolume`**: your data survives restarts. A named volume makes it easy to find and reset (see [Troubleshooting](#troubleshooting)).
- **`ContainerLifetime.Persistent`**: containers keep running after you stop the AppHost, so the next start takes seconds instead of a minute.
- **`WithManagementPlugin()`**: RabbitMQ's web UI, where you'll watch queues, retries and dead-letter queues from Phase 3.
- **`AddDotnetProject(name, path)`**: Aspire 17 adds projects **by path**. The older `AddProject<Projects.X>()` is obsolete, and with warnings as errors it fails the build (`CS0618`). The path is relative to the AppHost folder.
- **`WithReference(...).WaitFor(...)`**: injects the connection string, and the Api doesn't start until the dependency is healthy, so the first request doesn't fail.

> The plan's Phase 4 splits Redis into a *cache* and a *coordination* instance. One Redis is enough for now.

---

## Step 11: Write the architecture tests

Plan rule: *"enforce boundaries with tests, not discipline."* Two rules for Phase 0:

1. A module may use only the `.Contracts` of another module, never its implementation.
2. A `.Contracts` assembly must not depend on ASP.NET Core or on any module implementation.

Create `tests/TicketRush.ArchitectureTests/ModuleBoundaryTests.cs`:

```csharp
using System.Reflection;

namespace TicketRush.ArchitectureTests;

public class ModuleBoundaryTests
{
    private const string ModulePrefix = "TicketRush.Modules.";
    private const string ContractsSuffix = ".Contracts";

    // Every TicketRush.Modules.*.dll next to the test assembly. New modules are picked up
    // automatically, as long as this test project references the Api (which references every module).
    private static readonly Assembly[] ModuleAssemblies = Directory
        .GetFiles(AppContext.BaseDirectory, ModulePrefix + "*.dll")
        .Select(path => Assembly.LoadFrom(path))
        .ToArray();

    public static TheoryData<string> ImplementationAssemblies() =>
        new(ModuleAssemblies.Select(a => a.GetName().Name!).Where(n => !n.EndsWith(ContractsSuffix, StringComparison.Ordinal)));

    public static TheoryData<string> ContractsAssemblies() =>
        new(ModuleAssemblies.Select(a => a.GetName().Name!).Where(n => n.EndsWith(ContractsSuffix, StringComparison.Ordinal)));

    [Fact]
    public void Module_assemblies_are_found()
    {
        Assert.NotEmpty(ImplementationAssemblies());
        Assert.NotEmpty(ContractsAssemblies());
    }

    [Theory]
    [MemberData(nameof(ImplementationAssemblies))]
    public void Modules_reference_only_the_contracts_of_other_modules(string assemblyName)
    {
        var offending = Referenced(assemblyName)
            .Where(r => r.StartsWith(ModulePrefix, StringComparison.Ordinal))
            .Where(r => !r.EndsWith(ContractsSuffix, StringComparison.Ordinal))
            .ToList();

        Assert.True(offending.Count == 0,
            $"{assemblyName} uses another module's internals: {string.Join(", ", offending)}. Reference its .Contracts project instead.");
    }

    [Theory]
    [MemberData(nameof(ContractsAssemblies))]
    public void Contracts_do_not_depend_on_AspNetCore_or_module_internals(string assemblyName)
    {
        var offending = Referenced(assemblyName)
            .Where(r => r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                     || (r.StartsWith(ModulePrefix, StringComparison.Ordinal) && !r.EndsWith(ContractsSuffix, StringComparison.Ordinal)))
            .ToList();

        Assert.True(offending.Count == 0,
            $"{assemblyName} must stay a plain contracts library, but references: {string.Join(", ", offending)}");
    }

    // Note: the compiler only records references that the code actually uses, so this
    // catches real boundary breaks (using a type), not an unused <ProjectReference>.
    private static IEnumerable<string> Referenced(string assemblyName) =>
        ModuleAssemblies.Single(a => a.GetName().Name == assemblyName)
            .GetReferencedAssemblies()
            .Select(r => r.Name!);
}
```

**Why plain reflection instead of NetArchTest here:** these rules are about whole assemblies, and reflection checks exact assembly names. NetArchTest matches namespaces **by prefix**, so a rule against `TicketRush.Modules.Identity` would also match `TicketRush.Modules.Identity.Contracts`. Add `NetArchTest.Rules` in Phase 1, when you need type-level rules (for example "endpoints don't use `DbContext` directly" or "domain types don't depend on EF Core"). Write two lines on why when you add it.

---

## Step 12: Build, test and format locally

```powershell
dotnet build -c Release
dotnet test  -c Release --no-build
dotnet format --verify-no-changes
```

Expected:

- `Build succeeded.` with **0 warnings** (any warning would be an error).
- `Test run summary: Passed!  total: 5` (1 discovery test + 2 module tests + 2 contracts tests).
- `dotnet format` prints nothing and exits with code 0. If it lists changes, run `dotnet format` (without `--verify-no-changes`) once to fix them, then check again.

### Prove the boundary test actually catches a violation

A test you've never seen fail proves nothing. Break the rule on purpose:

1. `dotnet add src/Modules/Catalog/TicketRush.Modules.Catalog reference src/Modules/Identity/TicketRush.Modules.Identity`
2. In `CatalogModule.AddCatalogModule`, add `using TicketRush.Modules.Identity;` at the top and call `services.AddIdentityModule(configuration);`.
3. Run `dotnet test -c Release`. Expected failure:

   ```
   TicketRush.Modules.Catalog uses another module's internals: TicketRush.Modules.Identity. Reference its .Contracts project instead.
   failed: 1
   ```

4. Undo both changes (`dotnet remove src/Modules/Catalog/TicketRush.Modules.Catalog reference src/Modules/Identity/TicketRush.Modules.Identity` and revert the code), and run the tests again: all green.

That's your first **failure-journal** entry candidate: what the test caught and why the rule exists.

---

## Step 13: Run everything with one command

Make sure Docker Desktop is running, then:

```powershell
dotnet run --project src/Aspire/TicketRush.AppHost
```

The first run pulls four images (Postgres/pgvector, Redis, RabbitMQ, Seq) and takes a few minutes. After that it starts in seconds.

The console prints a **Dashboard** link with a login token, for example `https://localhost:17032/login?t=...`. Open it.

### Verify it works

In the dashboard's **Resources** page, all five resources should be **Running** / **Healthy**: `postgres` (with child `ticketrush`), `redis`, `rabbitmq`, `seq`, `api`.

Click the `api` endpoint URL in the dashboard and try these paths (the port comes from the Api's `launchSettings.json`):

| Path | Expected |
|---|---|
| `/alive` | `200 Healthy` |
| `/health` | `200 Healthy`. This includes the Postgres connection check, so it proves the connection string wiring works |
| `/api/v1/identity/ping` | `{"module":"identity"}` (Phase 1 added versioning: before that it was `/api/identity/ping`) |
| `/api/v1/catalog/ping` | `{"module":"catalog"}` |
| `/openapi/v1.json` | The OpenAPI document |
| `/scalar` | The Scalar API reference (Development only) |

Check the Postgres setup. In the dashboard, open `postgres` → **Console**, or use Docker (`docker ps` shows the exact container name, `postgres-<hash>`):

```powershell
docker exec -it <postgres-container-name> sh -c 'PGPASSWORD=$POSTGRES_PASSWORD psql -U postgres -d ticketrush'
```

```sql
SHOW shared_preload_libraries;          -- pg_stat_statements,auto_explain
SHOW auto_explain.log_min_duration;     -- 50ms
SELECT extname FROM pg_extension;       -- pg_stat_statements, pg_trgm, plpgsql, vector
```

Other UIs, all linked from the dashboard:

- **Traces / Structured logs / Metrics** tabs: call `/api/v1/catalog/ping` a few times and find the request trace.
- **Seq**: the same logs, searchable. This is where the slow-SQL warnings from Phase 1 will show up.
- **RabbitMQ management**: username `guest`; the password is shown on the `rabbitmq` resource's details in the dashboard.

Stop with `Ctrl+C`. The containers keep running (persistent lifetime), so the next start is fast. To stop them too: `docker stop` them, or stop them from Docker Desktop.

> **Where are the passwords?** Aspire generates the Postgres and RabbitMQ passwords on first run and saves them in the AppHost's **user secrets** (`dotnet user-secrets list --project src/Aspire/TicketRush.AppHost`). They're never in the repo.

---

## Step 14: Add the docs folders and the first three ADRs

The plan's interview kit needs these folders from day one.

```powershell
mkdir docs/adr, docs/architecture, docs/perf, docs/journal, load-tests, labs
New-Item docs/architecture/.gitkeep, docs/journal/.gitkeep, load-tests/.gitkeep, labs/.gitkeep -ItemType File
```

### `docs/perf/metrics.md`

```markdown
# Metrics log

One row per measured change. Each row should be a sentence you can say in an interview.

| Date | Change | Scenario | p50 | p95 | p99 | RPS | Error % | Notes |
|---|---|---|---|---|---|---|---|---|
```

### `docs/questions.md`

```markdown
# Question bank

Answer 3 out loud every week, without notes. Keep each answer to 3–5 sentences and link to the code.

## How do you prevent double booking? What if Redis is down?
_Answer after Phase 2._
```

(Copy the rest of the seed questions from the plan's "Question bank" section.)

### `docs/journal/README.md`

```markdown
# Failure journal

One file per entry: `YYYY-MM-DD-short-title.md`. Template (STAR):

- **Situation:**
- **Symptom:**
- **How I investigated** (tools, wrong guesses):
- **Root cause:**
- **Fix:**
- **How I prevent it now:**
```

### `docs/adr/0000-template.md`

```markdown
# ADR-NNNN: Title

- **Status:** Proposed | Accepted | Superseded by ADR-XXXX
- **Date:** YYYY-MM-DD

## Context
What problem are we solving, and what forces are at play?

## Options considered
1. Option A: pros / cons
2. Option B: pros / cons

## Decision
What we chose, in one or two sentences.

## Consequences
What gets easier, what gets harder, what we now have to do.

## What would make us revisit this
The concrete signal (a number, a team size, a requirement) that would change the decision.
```

### The three Phase 0 ADRs

Write these **in your own words**. Being able to explain them is the point. The prompts below say what each one must cover.

**`docs/adr/0001-modular-monolith-first.md`**
- Context: one developer, a domain whose boundaries aren't proven yet, and an end goal of 6 services.
- Options: microservices from day one / modular monolith / plain layered monolith.
- Decision: modular monolith with strict, test-enforced boundaries; extract with the strangler fig from Phase 5.
- Consequences: one deployable and one debugger session now; boundaries and RabbitMQ-only cross-module events make extraction cheap later; you get measured "what the split cost" numbers.
- Revisit when: a module needs to scale or deploy independently, or a second team owns it.

**`docs/adr/0002-vertical-slices-vs-clean-architecture.md`**
- Context: feature-heavy modules where most changes touch one use case end to end.
- Options: Clean Architecture layers (Domain/Application/Infrastructure/Api projects per module) / vertical slices inside each module.
- Decision: vertical slices (one folder per feature: endpoint + handler + validator + data access), with a rich domain model only where the rules are hard (the Booking aggregate).
- Consequences: less ceremony and fewer projects; risk of duplication between slices (accepted); no generic repository over EF Core (EF Core is already a unit of work).
- Revisit when: several slices share complex domain logic that keeps getting duplicated.

**`docs/adr/0003-dependency-licensing.md`**
- Context: MediatR, AutoMapper, MassTransit v9 and FluentAssertions v8 moved to commercial licenses.
- Decision: a hand-written command/query dispatcher instead of MediatR; manual mapping instead of AutoMapper; MassTransit **v8** pinned, or Wolverine (decide in Phase 3 with its own ADR); Shouldly or plain asserts instead of FluentAssertions.
- Consequences: a little more code you own and understand; no license risk; the dependency rule from plan rule 6.
- Revisit when: a library's license or maintenance status changes (Dependabot PRs are the trigger to check).

---

## Step 15: Add the README

Create `README.md` at the repo root:

````markdown
# TicketRush

A high-demand event ticketing platform: a .NET 10 modular monolith that becomes microservices.
See [docs/TicketRush-Project-Plan.md](docs/TicketRush-Project-Plan.md).

## Prerequisites
- .NET 10 SDK
- Docker Desktop (running)

## Run
```
dotnet run --project src/Aspire/TicketRush.AppHost
```
Open the dashboard link printed in the console.

## Build and test
```
dotnet build -c Release
dotnet test -c Release --no-build
dotnet format --verify-no-changes
```

## Docs
- Decisions: [docs/adr](docs/adr)
- Performance log: [docs/perf/metrics.md](docs/perf/metrics.md)
- Failure journal: [docs/journal](docs/journal)
- Setup guide: [docs/TicketRush-Setup-Guide.md](docs/TicketRush-Setup-Guide.md)
````

---

## Step 16: Add GitHub Actions CI

Create `.github/workflows/ci.yml`:

```yaml
name: ci

on:
  push:
    branches: [main]
  pull_request:

permissions:
  contents: read

jobs:
  build-and-test:
    runs-on: ubuntu-latest
    timeout-minutes: 15
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x

      - name: Restore (includes NuGet audit)
        run: dotnet restore

      - name: Format check
        run: dotnet format --verify-no-changes --no-restore

      - name: Build
        run: dotnet build -c Release --no-restore

      - name: Test
        run: dotnet test -c Release --no-build
```

**Why each step:**

- **`dotnet-version: 10.0.x`** installs the newest 10.0 SDK, which satisfies `global.json` (`10.0.100` + `latestFeature`).
- **Restore** is where NuGet audit runs. With `TreatWarningsAsErrors`, a vulnerable package fails here.
- **Format check before build**: the cheapest failure comes first.
- **Release build**: the same configuration you'll benchmark and ship. Never measure Debug (a trap the plan calls out in Phase 4).
- **`permissions: contents: read`**: least privilege for the workflow token, which is part of the Security playbook.

> No Docker is needed in CI yet. In Phase 1, Testcontainers-based integration tests run on `ubuntu-latest` as-is, because GitHub's Linux runners already have Docker. Dependabot (Phase 1) will keep the `actions/*` versions current.

---

## Step 17: Commit and push

```powershell
git add .
git status            # check: no bin/, obj/ or secrets
git commit -m "Phase 0: solution layout, Aspire AppHost, architecture tests, CI, ADRs 0001-0003"
```

Create the GitHub repository and push:

```powershell
# With the GitHub CLI (log in once with: gh auth login)
gh repo create ticketrush --private --source . --push
```

Or create an empty repo at github.com, then:

```powershell
git remote add origin https://github.com/<your-username>/ticketrush.git
git push -u origin main
```

Open the repo's **Actions** tab and wait for the `ci` workflow to go green.

**Recommended:** in GitHub → Settings → Branches, protect `main` so the `build-and-test` check must pass before merging. From now on, work on branches and merge through PRs. It's how teams work, and it gives you a CI history to point at.

---

## Step 18: Phase 0 checklist

Tick these against the plan's Phase 0 list:

- [ ] Repo layout: `src/Aspire`, `src/Api`, `src/BuildingBlocks`, `src/Modules/<Module>` (+ `.Contracts`), `tests`, `docs/adr`, `docs/architecture`, `docs/perf`, `docs/journal`, `load-tests`
- [ ] `global.json`, `Directory.Build.props` (nullable, warnings as errors, `AnalysisLevel` latest, code style in build), Central Package Management, `.editorconfig`
- [ ] Identity and Catalog modules with `AddXModule()` / `MapXModule()` entry points
- [ ] Aspire AppHost with Postgres 17 (pgvector image, `pg_stat_statements` + `auto_explain` preloaded), Redis, RabbitMQ (management UI), Seq
- [ ] Architecture tests: no module references another module's internals; Contracts don't depend on ASP.NET Core (and you've seen the test fail on purpose)
- [ ] GitHub Actions: restore, format check, build (Release), test
- [ ] ADR-0001, ADR-0002, ADR-0003 written

**Done when:**

- [ ] A fresh clone runs with one command. Test it for real: `git clone <your repo> C:\temp\ticketrush-check`, then `cd` into it and run `dotnet run --project src/Aspire/TicketRush.AppHost`. Everything should come up Healthy with no manual steps.
- [ ] CI is green on `main`.
- [ ] Three ADRs are written.

Then add your first row to the weekly review: update the checklist in the plan and pick 3 questions to answer out loud.

---

## Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| `Restore failed` right after `dotnet new ...` | `Directory.Packages.props` already exists, and the template's `Version=` attribute conflicts with CPM (`NU1008`) | Ignore it during Step 5; Step 6 fixes it. Or create the projects before CPM, as this guide does |
| `error NU1008: Projects that use central package version management should not define the version on the PackageReference` | A `Version=` is still on a `<PackageReference>` | Run the strip command in [Step 6.2](#62-remove-the-versions-from-the-csproj-files) |
| `error NU1010` / `NU1101` for a package | The package has no `<PackageVersion>` in `Directory.Packages.props` | Add a `<PackageVersion Include="..." Version="..." />` line |
| `error CS0618: 'AddProject<TProject>' is obsolete` | Aspire 17 adds projects by path | Use `builder.AddDotnetProject("api", "../../Api/TicketRush.Api/TicketRush.Api.csproj")` |
| `error NU1901`–`NU1904` (vulnerable package) | NuGet audit found a known vulnerability | Upgrade the package in `Directory.Packages.props`. If it's transitive, add a `<PackageVersion>` for the fixed version and a direct `<PackageReference>` to it. Write it down: it's a good story |
| `dotnet format --verify-no-changes` passes locally, fails in CI with `WHITESPACE ... '\r\n'` or `\n` | Line endings differ between Windows and Linux | Check `.gitattributes` and `end_of_line = lf` ([Step 3](#33-gitattributes-one-line-ending-style)), then `git add --renormalize .` and commit |
| `dotnet test` finds no tests, or says it can't use VSTest with this project | `global.json` is missing the test runner section | Make sure `global.json` contains `"test": { "runner": "Microsoft.Testing.Platform" }` |
| Test project fails with `NETSDK1045` or targets the wrong framework | The xUnit v3 template uses `net8.0` | Change it to `net10.0` ([Step 5](#step-5-create-the-projects)) |
| Containers stay "Starting" or the AppHost says it can't find Docker | Docker Desktop isn't running | Start Docker Desktop, wait for "Engine running", rerun |
| Port already in use | Another app (or an old run) uses the port | Stop it, or change the port in the project's `Properties/launchSettings.json` |
| `pg_stat_statements` / `vector` missing in `ticketrush` | Init scripts run **only when the data volume is first created** | Reset the database (this **deletes all local data**): stop the AppHost, `docker rm -f <postgres-container>`, `docker volume rm ticketrush-postgres-data`, run again |
| Postgres `password authentication failed` after clearing user secrets | Aspire generated a new password, but the existing volume still has the old one | Restore the old secret, or reset the volume as above |
| Browser warns about the certificate | The dev cert isn't trusted | `dotnet dev-certs https --trust` |

---

## What comes next (Phase 1)

With the skeleton in place, Phase 1 in the plan adds, in roughly this order:

1. **CI security**: `.github/dependabot.yml` (NuGet, Docker, GitHub Actions), CodeQL, gitleaks.
2. **Integration test project**: `WebApplicationFactory` + Testcontainers (one Postgres container per test run) + Respawn.
3. **Serilog + correlation IDs**: every log line carries a trace ID; a `DbCommandInterceptor` logs slow SQL to Seq.
4. **EF Core per module**: one `DbContext` and one schema per module (`identity`, `catalog`), migrations, least-privilege DB roles (`migrator` vs `app`).
5. **Identity**: ASP.NET Core Identity, JWT + rotating refresh tokens, Google OIDC, OTP.
6. **Catalog CRUD**, ProblemDetails, FluentValidation, API versioning, Scalar, the security baseline.

Each new module follows the same recipe: two projects (`X` + `X.Contracts`), an `AddXModule()` / `MapXModule()` pair, one line each in `Program.cs`. The architecture tests pick it up automatically.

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

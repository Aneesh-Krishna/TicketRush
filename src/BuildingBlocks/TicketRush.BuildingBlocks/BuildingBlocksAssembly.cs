using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("TicketRush.BuildingBlocks.Tests")]

namespace TicketRush.BuildingBlocks;

/// <summary>Cross-cutting plumbing only (results, validation, correlation, logging helpers, outbox). Never domain models.</summary>
public static class BuildingBlocksAssembly;

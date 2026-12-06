using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Catalog.Common;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Features.Venues.CreateVenue;

/// <summary>
/// The admin's input. Rows are given as a seat count, not a list of seats: "row A has 20 seats" becomes seats 1..20,
/// which keeps the body small. Only these fields are read; anything else in the JSON (an id, a status, a market) is
/// ignored, so a client can't set what it shouldn't (mass assignment).
/// </summary>
internal sealed record CreateVenueRequest(string Name, string City, string AddressLine, IReadOnlyList<SectionInput>? Sections);

internal sealed record SectionInput(string Name, IReadOnlyList<RowInput>? Rows);

internal sealed record RowInput(string Label, int Seats);

internal sealed class CreateVenueRequestValidator : AbstractValidator<CreateVenueRequest>
{
    public CreateVenueRequestValidator()
    {
        RuleFor(request => request.Name).ValidName(CatalogRules.MaxVenueNameLength);
        RuleFor(request => request.City).ValidName(CatalogRules.MaxCityLength);
        RuleFor(request => request.AddressLine).ValidName(CatalogRules.MaxAddressLength);

        // Cascade Stop: the Must checks below assume the list exists; without Stop they'd still run after NotEmpty failed.
        RuleFor(request => request.Sections)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(sections => sections!.Count <= CatalogRules.MaxSectionsPerSeatMap)
            .WithMessage($"A seat map has at most {CatalogRules.MaxSectionsPerSeatMap} sections.")
            .Must(sections => AreUnique(sections!.Select(section => section?.Name)))
            .WithMessage("Section names must be unique (ignoring case).")
            .Must(sections => TotalSeats(sections!) <= CatalogRules.MaxSeatsPerVenue)
            .WithMessage($"A venue has at most {CatalogRules.MaxSeatsPerVenue} seats.");

        RuleForEach(request => request.Sections).NotNull().SetValidator(new SectionInputValidator());
    }

    // Counted in long: 100 sections x 100 rows x int.MaxValue seats must not wrap around to a small number.
    public static long TotalSeats(IEnumerable<SectionInput?> sections) =>
        sections.Where(section => section?.Rows is not null)
            .SelectMany(section => section!.Rows!)
            .Where(row => row is not null)
            .Sum(row => (long)Math.Max(row.Seats, 0));

    public static bool AreUnique(IEnumerable<string?> names)
    {
        string[] present = names.Where(name => name is not null).Select(name => name!).ToArray();
        return present.Distinct(StringComparer.OrdinalIgnoreCase).Count() == present.Length;
    }

    private sealed class SectionInputValidator : AbstractValidator<SectionInput>
    {
        public SectionInputValidator()
        {
            RuleFor(section => section.Name).ValidName(CatalogRules.MaxSectionNameLength);
            RuleFor(section => section.Rows)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .Must(rows => rows!.Count <= CatalogRules.MaxRowsPerSection)
                .WithMessage($"A section has at most {CatalogRules.MaxRowsPerSection} rows.")
                .Must(rows => AreUnique(rows!.Select(row => row?.Label)))
                .WithMessage("Row labels must be unique within a section (ignoring case).");
            RuleForEach(section => section.Rows).NotNull().SetValidator(new RowInputValidator());
        }
    }

    private sealed class RowInputValidator : AbstractValidator<RowInput>
    {
        public RowInputValidator()
        {
            RuleFor(row => row.Label).ValidName(CatalogRules.MaxRowLabelLength);
            RuleFor(row => row.Seats).InclusiveBetween(1, CatalogRules.MaxSeatsPerRow);
        }
    }
}

/// <summary>
/// Creates a draft venue and its whole seat map (one row per seat in <c>catalog.seats</c>) in one SaveChanges, so
/// one transaction: a venue never exists with half a seat map. The market is stamped by the interceptor.
/// </summary>
internal sealed class CreateVenueHandler(CatalogDbContext db, TimeProvider time)
{
    public async Task<VenueResponse> HandleAsync(CreateVenueRequest request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        Guid venueId = Guid.CreateVersion7(now);

        // The validator guarantees the lists and their items are present.
        List<Section> sections = [.. request.Sections!.Select((section, sectionIndex) => new Section
        {
            Id = Guid.CreateVersion7(now),
            Name = section.Name,
            Position = sectionIndex,
            Rows = [.. section.Rows!.Select((row, rowIndex) => new SeatRow
            {
                Id = Guid.CreateVersion7(now),
                Label = row.Label,
                Position = rowIndex,
                Seats = [.. Enumerable.Range(1, row.Seats).Select(number => new Seat { Id = Guid.CreateVersion7(now), Number = number })],
            })],
        })];

        Venue venue = new()
        {
            Id = venueId,
            Name = request.Name,
            City = request.City,
            AddressLine = request.AddressLine,
            Status = PublicationStatus.Draft,
            CreatedAt = now,
            SeatMap = new SeatMap
            {
                Id = Guid.CreateVersion7(now),
                VenueId = venueId,
                TotalSeats = (int)CreateVenueRequestValidator.TotalSeats(request.Sections!),
                Sections = sections,
            },
        };

        db.Venues.Add(venue);
        await db.SaveChangesAsync(cancellationToken);
        return venue.ToResponse();
    }
}

internal static class CreateVenueEndpoint
{
    public static IEndpointRouteBuilder MapCreateVenue(this IEndpointRouteBuilder venues)
    {
        venues.MapPost("/", async Task<Created<VenueResponse>> (
                CreateVenueRequest request, CreateVenueHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
            {
                VenueResponse venue = await handler.HandleAsync(request, cancellationToken);
                return TypedResults.Created(HttpLocations.ChildOf(httpContext.Request, venue.Id), venue);
            })
            .WithRequestValidation<CreateVenueRequest>()
            .RequireAuthorization(AppPolicies.Admin)
            .WithName("CreateVenue")
            .WithSummary("Create a draft venue with its seat map (admins). Publish it to make it public.");

        return venues;
    }
}

using System.Security.Claims;

using FluentValidation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Markets;
using TicketRush.BuildingBlocks.Results;
using TicketRush.BuildingBlocks.Validation;
using TicketRush.Modules.Catalog.Common;
using TicketRush.Modules.Catalog.Data;
using TicketRush.Modules.Catalog.Features.Events;
using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Features.Tiers;

// Pricing tiers are part of their event (the aggregate). Every tier write:
//  - goes through OwnedEvents: owner only (404 otherwise), If-Match with the *event's* ETag (428/412);
//  - is refused once the event is published (409): pricing is frozen when it goes on sale;
//  - touches the event row, so the event gets a new ETag, and returns the whole updated event with it.
// One version for the event and its tiers means "publish" can't race with "delete the last tier".

/// <summary>The section can't change later (delete the tier and add another); the id and event come from the URL.</summary>
internal sealed record AddPricingTierRequest(Guid SectionId, string Name, decimal Price, string Currency);

internal sealed record UpdatePricingTierRequest(string Name, decimal Price, string Currency);

internal static class PriceRules
{
    /// <summary>0 (free) to 1,000,000, at most 2 decimal places, and an upper-case ISO 4217 code.</summary>
    public static void AddPriceRules<T>(this AbstractValidator<T> validator, Func<T, decimal> price, Func<T, string> currency)
    {
        validator.RuleFor(request => price(request))
            .InclusiveBetween(0m, CatalogRules.MaxPrice)
            .PrecisionScale(CatalogRules.PricePrecision, CatalogRules.PriceScale, ignoreTrailingZeros: true)
            .OverridePropertyName("Price");

        validator.RuleFor(request => currency(request))
            .NotEmpty()
            .Length(CatalogRules.CurrencyLength)
            .Must(code => code is not null && code.All(char.IsAsciiLetterUpper))
            .WithMessage("'Currency' must be a 3-letter ISO 4217 code in upper case, e.g. INR.")
            .OverridePropertyName("Currency");
    }
}

internal sealed class AddPricingTierRequestValidator : AbstractValidator<AddPricingTierRequest>
{
    public AddPricingTierRequestValidator()
    {
        RuleFor(request => request.SectionId).NotEmpty();
        RuleFor(request => request.Name).ValidName(CatalogRules.MaxTierNameLength);
        this.AddPriceRules(request => request.Price, request => request.Currency);
    }
}

internal sealed class UpdatePricingTierRequestValidator : AbstractValidator<UpdatePricingTierRequest>
{
    public UpdatePricingTierRequestValidator()
    {
        RuleFor(request => request.Name).ValidName(CatalogRules.MaxTierNameLength);
        this.AddPriceRules(request => request.Price, request => request.Currency);
    }
}

internal sealed class PricingTierHandler(
    CatalogDbContext db, OwnedEvents owned, TimeProvider time, IMarketContext market, IOptionsMonitor<MarketOptions> markets)
{
    public async Task<Result<(Guid TierId, Versioned<EventResponse> Event)>> AddAsync(
        Guid eventId, AddPricingTierRequest request, ClaimsPrincipal user, string? ifMatch, CancellationToken cancellationToken)
    {
        Result<Event> found = await FindDraftAsync(eventId, user, ifMatch, "Catalog.AddPricingTier", cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Event evt = found.Value;
        if (CheckCurrency(request.Currency) is { } currencyError)
        {
            return currencyError;
        }

        bool sectionInVenue = await db.Sections
            .TagWith("Catalog.AddPricingTier.Section")
            .AnyAsync(section => section.Id == request.SectionId && section.SeatMap!.VenueId == evt.VenueId, cancellationToken);
        if (!sectionInVenue)
        {
            return CatalogErrors.SectionNotInVenue;
        }

        if (evt.Tiers.Any(tier => tier.SectionId == request.SectionId))
        {
            return CatalogErrors.TierExists;
        }

        PricingTier added = new()
        {
            Id = Guid.CreateVersion7(time.GetUtcNow()),
            EventId = evt.Id,
            SectionId = request.SectionId,
            Name = request.Name,
            Price = request.Price,
            Currency = request.Currency,
        };
        // Added through the DbSet, not just the collection: EF Core would take an entity with its key already set,
        // discovered through a navigation, for an existing row and try to UPDATE it.
        db.PricingTiers.Add(added);
        evt.Tiers.Add(added);
        owned.Touch(evt);

        // Two requests adding a tier for the same section at once: one wins the event's xmin (the other gets 412), and
        // the unique index (event_id, section_id) backs that up.
        Result saved = await owned.SaveAsync(cancellationToken, onUniqueViolation: CatalogErrors.TierExists);
        return saved.IsSuccess ? (added.Id, evt.ToVersionedResponse()) : saved.Error;
    }

    public async Task<Result<Versioned<EventResponse>>> UpdateAsync(
        Guid eventId, Guid tierId, UpdatePricingTierRequest request, ClaimsPrincipal user, string? ifMatch, CancellationToken cancellationToken)
    {
        Result<Event> found = await FindDraftAsync(eventId, user, ifMatch, "Catalog.UpdatePricingTier", cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Event evt = found.Value;
        if (evt.Tiers.SingleOrDefault(t => t.Id == tierId) is not { } tier)
        {
            return CatalogErrors.TierNotFound;
        }

        if (CheckCurrency(request.Currency) is { } currencyError)
        {
            return currencyError;
        }

        tier.Name = request.Name;
        tier.Price = request.Price;
        tier.Currency = request.Currency;
        owned.Touch(evt);

        Result saved = await owned.SaveAsync(cancellationToken);
        return saved.IsSuccess ? evt.ToVersionedResponse() : saved.Error;
    }

    public async Task<Result<Versioned<EventResponse>>> DeleteAsync(
        Guid eventId, Guid tierId, ClaimsPrincipal user, string? ifMatch, CancellationToken cancellationToken)
    {
        Result<Event> found = await FindDraftAsync(eventId, user, ifMatch, "Catalog.DeletePricingTier", cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        Event evt = found.Value;
        if (evt.Tiers.SingleOrDefault(t => t.Id == tierId) is not { } tier)
        {
            return CatalogErrors.TierNotFound;
        }

        evt.Tiers.Remove(tier);
        db.PricingTiers.Remove(tier);
        owned.Touch(evt);

        Result saved = await owned.SaveAsync(cancellationToken);
        return saved.IsSuccess ? evt.ToVersionedResponse() : saved.Error;
    }

    private async Task<Result<Event>> FindDraftAsync(
        Guid eventId, ClaimsPrincipal user, string? ifMatch, string queryTag, CancellationToken cancellationToken)
    {
        Result<Event> found = await owned.FindForWriteAsync(eventId, user, ifMatch, queryTag, cancellationToken);
        if (found.IsSuccess && found.Value.Status == PublicationStatus.Published)
        {
            return CatalogErrors.EventPublished;
        }

        return found;
    }

    // Prices are in the market's currency. The client states it anyway, so a client that assumed another currency
    // gets told, instead of selling INR 50 tickets it meant as USD 50.
    private Error? CheckCurrency(string currency)
    {
        string marketCurrency = markets.Get(market.Current).Currency;
        return string.Equals(currency, marketCurrency, StringComparison.Ordinal) ? null : CatalogErrors.CurrencyMismatch(marketCurrency);
    }
}

internal static class PricingTierEndpoints
{
    public static IEndpointRouteBuilder MapPricingTiers(this IEndpointRouteBuilder events)
    {
        events.MapPost("/{eventId:guid}/tiers", async Task<Results<Created<EventResponse>, ProblemHttpResult>> (
                Guid eventId,
                AddPricingTierRequest request,
                [FromHeader(Name = "If-Match")] string? ifMatch,
                PricingTierHandler handler,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                Result<(Guid TierId, Versioned<EventResponse> Event)> result =
                    await handler.AddAsync(eventId, request, httpContext.User, ifMatch, cancellationToken);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                httpContext.Response.Headers.ETag = result.Value.Event.ETag;
                return TypedResults.Created(HttpLocations.ChildOf(httpContext.Request, result.Value.TierId), result.Value.Event.Body);
            })
            .WithRequestValidation<AddPricingTierRequest>()
            .RequireAuthorization(AppPolicies.Organizer)
            .WithName("AddPricingTier")
            .WithSummary("Price one section of your draft event. Needs If-Match (the event's ETag). Returns the updated event.");

        events.MapPut("/{eventId:guid}/tiers/{tierId:guid}", async Task<Results<Ok<EventResponse>, ProblemHttpResult>> (
                Guid eventId,
                Guid tierId,
                UpdatePricingTierRequest request,
                [FromHeader(Name = "If-Match")] string? ifMatch,
                PricingTierHandler handler,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
                Respond(httpContext, await handler.UpdateAsync(eventId, tierId, request, httpContext.User, ifMatch, cancellationToken)))
            .WithRequestValidation<UpdatePricingTierRequest>()
            .RequireAuthorization(AppPolicies.Organizer)
            .WithName("UpdatePricingTier")
            .WithSummary("Change a pricing tier of your draft event. Needs If-Match (the event's ETag).");

        events.MapDelete("/{eventId:guid}/tiers/{tierId:guid}", async Task<Results<Ok<EventResponse>, ProblemHttpResult>> (
                Guid eventId,
                Guid tierId,
                [FromHeader(Name = "If-Match")] string? ifMatch,
                PricingTierHandler handler,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
                Respond(httpContext, await handler.DeleteAsync(eventId, tierId, httpContext.User, ifMatch, cancellationToken)))
            .RequireAuthorization(AppPolicies.Organizer)
            .WithName("DeletePricingTier")
            .WithSummary("Remove a pricing tier from your draft event. Needs If-Match (the event's ETag).");

        return events;
    }

    private static Results<Ok<EventResponse>, ProblemHttpResult> Respond(HttpContext httpContext, Result<Versioned<EventResponse>> result)
    {
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        httpContext.Response.Headers.ETag = result.Value.ETag;
        return TypedResults.Ok(result.Value.Body);
    }
}

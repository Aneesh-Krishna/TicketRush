namespace TicketRush.Modules.Catalog;

/// <summary>
/// Every length and range Catalog accepts, in one place: the validators enforce them and the EF Core configuration
/// sizes the columns from them, so the two can't drift apart.
/// </summary>
internal static class CatalogRules
{
    public const int MaxVenueNameLength = 200;
    public const int MaxCityLength = 100;
    public const int MaxAddressLength = 300;

    public const int MaxSectionsPerSeatMap = 100;
    public const int MaxSectionNameLength = 100;
    public const int MaxRowsPerSection = 100;
    public const int MaxRowLabelLength = 10;
    public const int MaxSeatsPerRow = 200;

    /// <summary>The largest stadiums seat about 100,000.</summary>
    public const int MaxSeatsPerVenue = 100_000;

    public const int MaxEventNameLength = 200;
    public const int MaxDescriptionLength = 4_000;
    public const int MaxTimeZoneLength = 64;

    /// <summary>Events are on sale at most this far ahead.</summary>
    public static readonly TimeSpan MaxScheduleAhead = TimeSpan.FromDays(3 * 366);

    /// <summary>The longest single event (a multi-day festival).</summary>
    public static readonly TimeSpan MaxEventDuration = TimeSpan.FromDays(30);

    public const int MaxTierNameLength = 100;
    public const int PricePrecision = 12;
    public const int PriceScale = 2;
    public const decimal MaxPrice = 1_000_000m;
    public const int CurrencyLength = 3;

    public const int StatusLength = 16;

    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>
    /// Offset paging reads and throws away every row before the page, so page 10,000 costs the database like reading
    /// 10,000 pages. Capped; anything deeper needs keyset paging (Phase 3's search).
    /// </summary>
    public const int MaxPage = 500;
}

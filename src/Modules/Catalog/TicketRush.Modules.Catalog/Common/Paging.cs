using FluentValidation;

namespace TicketRush.Modules.Catalog.Common;

/// <summary>
/// <c>?page=1&amp;pageSize=20</c> on list endpoints (bound with <c>[AsParameters]</c>). Both optional. The page size
/// is capped at <see cref="CatalogRules.MaxPageSize"/>: an unbounded page lets one request read the whole table.
/// </summary>
internal sealed record PageQuery(int? Page, int? PageSize)
{
    public int PageOrDefault => Page ?? 1;

    public int PageSizeOrDefault => PageSize ?? CatalogRules.DefaultPageSize;

    public int Skip => (PageOrDefault - 1) * PageSizeOrDefault;
}

/// <summary>Out-of-range paging is a 400, not silently clamped: the client learns the limit instead of missing rows.</summary>
internal sealed class PageQueryValidator : AbstractValidator<PageQuery>
{
    public PageQueryValidator()
    {
        RuleFor(query => query.Page).InclusiveBetween(1, CatalogRules.MaxPage);
        RuleFor(query => query.PageSize).InclusiveBetween(1, CatalogRules.MaxPageSize);
    }
}

/// <summary>One page of a list, and enough to draw a pager.</summary>
internal sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

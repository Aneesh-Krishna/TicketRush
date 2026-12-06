using Microsoft.AspNetCore.Authorization;

using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog.Authorization;

/// <summary>
/// Decides <see cref="OwnerRequirement"/> for an <see cref="Event"/>: the caller's <c>sub</c> claim must equal the
/// event's <c>organizer_id</c>. Only claims are read; Catalog never looks the user up in Identity, so this works
/// unchanged once Catalog is its own service (Phase 5). No match: the requirement simply isn't met (deny by default).
/// </summary>
internal sealed class EventOwnerAuthorizationHandler : AuthorizationHandler<OwnerRequirement, Event>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, OwnerRequirement requirement, Event resource)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resource);

        if (context.User.TryGetUserId(out Guid userId) && userId == resource.OrganizerId)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

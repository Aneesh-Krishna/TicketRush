using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;

using TicketRush.Modules.Catalog.Authorization;
using TicketRush.Modules.Catalog.Data;

namespace TicketRush.Modules.Catalog.Tests;

public sealed class EventOwnerAuthorizationHandlerTests
{
    private static readonly Guid Owner = Guid.CreateVersion7();

    [Fact]
    public async Task Owner_sub_matching_organizer_id_succeeds()
    {
        (await AuthorizeAsync(Signed(("sub", Owner.ToString())))).ShouldBeTrue();
    }

    [Fact]
    public async Task Another_users_sub_fails()
    {
        (await AuthorizeAsync(Signed(("sub", Guid.CreateVersion7().ToString())))).ShouldBeFalse();
    }

    [Fact]
    public async Task Admin_role_alone_does_not_make_you_the_owner()
    {
        (await AuthorizeAsync(Signed(("sub", Guid.CreateVersion7().ToString()), ("role", "Admin")))).ShouldBeFalse();
    }

    [Fact]
    public async Task Anonymous_caller_fails()
    {
        (await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()))).ShouldBeFalse();
    }

    [Fact]
    public async Task Unauthenticated_identity_carrying_the_owners_sub_fails()
    {
        // No authentication type = nobody signed this identity in, whatever claims it carries.
        ClaimsPrincipal forged = new(new ClaimsIdentity([new Claim("sub", Owner.ToString())]));

        (await AuthorizeAsync(forged)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Malformed_or_empty_sub_fails(string sub)
    {
        Event withEmptyOwner = NewEvent(Guid.Empty);

        (await AuthorizeAsync(Signed(("sub", sub)), withEmptyOwner)).ShouldBeFalse();
    }

    [Fact]
    public async Task Missing_sub_fails()
    {
        (await AuthorizeAsync(Signed(("role", "Organizer")))).ShouldBeFalse();
    }

    private static ClaimsPrincipal Signed(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), authenticationType: "Bearer"));

    private static Event NewEvent(Guid organizerId) => new()
    {
        Id = Guid.CreateVersion7(),
        OrganizerId = organizerId,
        Name = "Concert",
        TimeZone = "Asia/Kolkata",
    };

    private static async Task<bool> AuthorizeAsync(ClaimsPrincipal user, Event? resource = null)
    {
        AuthorizationHandlerContext context = new([OwnerRequirement.Instance], user, resource ?? NewEvent(Owner));
        await new EventOwnerAuthorizationHandler().HandleAsync(context);
        return context.HasSucceeded;
    }
}

using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Parties.Application;
using ErpCore.Modules.Parties.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Parties.Endpoints;

/// <summary>
/// The counterparty tree: <c>/api/parties/groups</c>, one tree for customers and suppliers. The customer and supplier
/// lists filter by a group and its subgroups through the generic record list (<c>filter[group]=…</c>); these routes keep the tree itself.
/// </summary>
internal static class PartyGroupEndpoints
{
    public static RouteGroupBuilder MapPartyGroups(this RouteGroupBuilder group)
    {
        group.MapGet("/groups", async (IPartyGroupService groups, CancellationToken cancellationToken) =>
            {
                var result = await groups.ListAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Read)
            .WithSummary("The company's counterparty groups, flat, with each one's parentId and how many parties sit directly in it");

        group.MapPost("/groups", async (
                PartyGroupInput input,
                IPartyGroupService groups,
                CancellationToken cancellationToken) =>
            {
                var result = await groups.CreateAsync(input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/parties/groups/{result.Value.Id}", result.Value)
                    : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Creates a counterparty group, at the top or under a parent")
            .WithDescription("The body is { name, parentId }. A sixth level is 422 parties.group_too_deep; an unknown parent is 404 parties.group_not_found.");

        group.MapPut("/groups/{id:guid}", async (
                Guid id,
                PartyGroupRename input,
                IPartyGroupService groups,
                CancellationToken cancellationToken) =>
            {
                var result = await groups.RenameAsync(id, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Renames a counterparty group")
            .WithDescription("The body is { name, version }; a stale version is 409 parties.group_stale.");

        group.MapPost("/groups/{id:guid}/move", async (
                Guid id,
                PartyGroupMove input,
                IPartyGroupService groups,
                CancellationToken cancellationToken) =>
            {
                var result = await groups.MoveAsync(id, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Moves a counterparty group under another group, or to the top with a null parentId")
            .WithDescription("The body is { parentId, version }. Moving a group under itself or one of its subgroups is 422 parties.group_cycle; a move that would put any group of its subtree on a sixth level is 422 parties.group_too_deep.");

        group.MapDelete("/groups/{id:guid}", async (Guid id, IPartyGroupService groups, CancellationToken cancellationToken) =>
            {
                var result = await groups.DeleteAsync(id, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Deletes an empty counterparty group")
            .WithDescription("A group that still holds a subgroup or any party, inactive ones included, is 409 parties.group_not_empty.");

        group.MapPost("/groups/assign", async (
                PartyGroupAssignment input,
                IPartyGroupService groups,
                CancellationToken cancellationToken) =>
            {
                var result = await groups.AssignAsync(input, cancellationToken);
                return result.IsSuccess ? Results.Ok(new { moved = result.Value }) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Puts parties (customers or suppliers) into a group, or at the top with a null groupId")
            .WithDescription("The body is { partyIds, groupId }, 1 to 500 ids. An unknown party refuses the whole request (404 parties.not_found). Returns how many parties actually moved.");

        return group;
    }
}

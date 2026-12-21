using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Parties.Application;
using ErpCore.Modules.Parties.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Parties.Endpoints;

/// <summary>
/// The party endpoints: one party with its addresses and contacts, the child rows, and the role that turns a customer into a supplier.
/// Creating and editing the party itself goes through the generic record API (<c>/api/metadata/records/customer</c>), which delegates
/// to this module's record provider; these routes are what the generic form cannot express.
/// </summary>
internal static class PartyEndpoints
{
    public static RouteGroupBuilder MapParties(this RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}", async (Guid id, IPartyService parties, CancellationToken cancellationToken) =>
            {
                var result = await parties.GetAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Read)
            .WithSummary("Returns one party with its addresses and contacts");

        group.MapPost("/{id:guid}/addresses", async (
                Guid id,
                AddressInput input,
                IPartyService parties,
                CancellationToken cancellationToken) =>
            {
                var result = await parties.AddAddressAsync(id, input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/parties/{id}", result.Value)
                    : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Adds an address to a party");

        group.MapPut("/{id:guid}/addresses/{addressId:guid}", async (
                Guid id,
                Guid addressId,
                AddressInput input,
                IPartyService parties,
                CancellationToken cancellationToken) =>
            {
                var result = await parties.UpdateAddressAsync(id, addressId, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Changes an address of a party");

        group.MapDelete("/{id:guid}/addresses/{addressId:guid}", async (
                Guid id,
                Guid addressId,
                IPartyService parties,
                CancellationToken cancellationToken) =>
            {
                var result = await parties.DeleteAddressAsync(id, addressId, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Removes an address from a party");

        group.MapPost("/{id:guid}/contacts", async (
                Guid id,
                ContactInput input,
                IPartyService parties,
                CancellationToken cancellationToken) =>
            {
                var result = await parties.AddContactAsync(id, input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/parties/{id}", result.Value)
                    : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Adds a contact person to a party");

        group.MapPut("/{id:guid}/contacts/{contactId:guid}", async (
                Guid id,
                Guid contactId,
                ContactInput input,
                IPartyService parties,
                CancellationToken cancellationToken) =>
            {
                var result = await parties.UpdateContactAsync(id, contactId, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Changes a contact person of a party");

        group.MapDelete("/{id:guid}/contacts/{contactId:guid}", async (
                Guid id,
                Guid contactId,
                IPartyService parties,
                CancellationToken cancellationToken) =>
            {
                var result = await parties.DeleteContactAsync(id, contactId, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Removes a contact person from a party");

        group.MapPost("/{id:guid}/roles", async (
                Guid id,
                RoleRequest request,
                IPartyService parties,
                CancellationToken cancellationToken) =>
            {
                var result = await parties.GrantRoleAsync(id, request.Role ?? string.Empty, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PartiesProblems.Failure(result.Error!);
            })
            .RequirePermission(PartiesPermissions.Write)
            .WithSummary("Gives a party the customer or supplier role")
            .WithDescription("A role the party already has is a no-op. An unknown role is 400 parties.role_invalid.");

        return group;
    }

    /// <summary>The body of a role grant: <c>{"role":"customer"}</c> or <c>{"role":"supplier"}</c>.</summary>
    internal sealed record RoleRequest(string? Role);
}

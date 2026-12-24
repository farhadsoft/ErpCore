using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>The company's list of the states goods can be in (plan 58). A state is deactivated, never deleted: there is no DELETE.</summary>
internal static class StockStateEndpoints
{
    /// <summary>The body is a name and two flags; it is read before they can be checked.</summary>
    private const long BodyLimit = 4_096;

    public static RouteGroupBuilder MapStockStates(this RouteGroupBuilder group)
    {
        group.MapGet("/states", async (IStockStates states, CancellationToken cancellationToken) =>
            {
                var result = await states.ListAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeNotLocationData("one list of names for the whole company; it holds no stock of any place")
            .WithSummary("Lists the states goods can be in")
            .WithDescription("Answers [{ id, name, canBeSold, isActive, isNew }]: New, which is built in (isNew), then the company's own states by name, deactivated ones included.");

        group.MapPost("/states", async (StockStateInput input, IStockStates states, CancellationToken cancellationToken) =>
            {
                var result = await states.CreateAsync(input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/inventory/states/{result.Value.Id}", result.Value)
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.SettingsManage)
            .ScopeRefused()
            .WithMetadata(new RequestSizeLimitAttribute(BodyLimit))
            .WithSummary("Adds a state")
            .WithDescription("A name is 1 to 100 characters and is taken once in the company, whatever its case; New and its translations (Yeni, Новий, Nowy, Neu) are taken. A state changes no stock.");

        group.MapPut("/states/{id:guid}", async (Guid id, StockStateInput input, IStockStates states, CancellationToken cancellationToken) =>
            {
                var result = await states.UpdateAsync(id, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.SettingsManage)
            .ScopeRefused()
            .WithMetadata(new RequestSizeLimitAttribute(BodyLimit))
            .WithSummary("Changes a state")
            .WithDescription("A state is deactivated with isActive:false, never deleted. New cannot be changed (409 inventory.state_new_fixed).");

        return group;
    }
}

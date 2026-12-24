using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Identity.Endpoints;

/// <summary>The company's employees. There is no delete: an employee is deactivated.</summary>
internal static class EmployeeEndpoints
{
    public static RouteGroupBuilder MapEmployees(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/employees", ListAsync).RequirePermission(IdentityPermissions.EmployeesRead).ScopeNotLocationData("the names chosen on the documents of any shop");
        group.MapPost("/employees", CreateAsync).RequirePermission(IdentityPermissions.EmployeesManage).ScopeRefused();
        group.MapPut("/employees/{employeeId:guid}", UpdateAsync).RequirePermission(IdentityPermissions.EmployeesManage).ScopeRefused();

        // The caller's own record, once, name only: whoever may choose an employee may name themselves.
        group.MapPost("/employees/own", CreateOwnAsync).RequirePermission(IdentityPermissions.EmployeesRead).ScopeNotLocationData("the caller's own record, a name only");

        return group;
    }

    private static async Task<IResult> ListAsync([FromServices] IEmployeeAdmin employees, CancellationToken cancellationToken) =>
        Results.Ok(await employees.ListAsync(cancellationToken));

    private static async Task<IResult> CreateAsync(
        [FromBody] EmployeeBody body,
        [FromServices] IEmployeeAdmin employees,
        CancellationToken cancellationToken) =>
        Created(await employees.CreateAsync(Input(body), cancellationToken));

    private static async Task<IResult> UpdateAsync(
        Guid employeeId,
        [FromBody] EmployeeBody body,
        [FromServices] IEmployeeAdmin employees,
        CancellationToken cancellationToken)
    {
        var result = await employees.UpdateAsync(employeeId, Input(body), cancellationToken);
        return result.IsSuccess ? Results.Ok(result.Value) : Failure(result.Error!);
    }

    private static async Task<IResult> CreateOwnAsync(
        [FromBody] OwnEmployeeBody body,
        [FromServices] IEmployeeAdmin employees,
        CancellationToken cancellationToken) =>
        Created(await employees.CreateOwnAsync(body.Name, cancellationToken));

    private static EmployeeInput Input(EmployeeBody body) => new(body.Name, body.WarehouseId, body.UserId, body.IsActive);

    private static IResult Created(Result<EmployeeView> result) =>
        result.IsSuccess ? Results.Created($"/api/identity/employees/{result.Value.Id}", result.Value) : Failure(result.Error!);

    private static IResult Failure(Error error) => Results.Problem(
        statusCode: error.Code switch
        {
            EmployeeErrors.NotFoundCode => StatusCodes.Status404NotFound,
            EmployeeErrors.ExistsCode or EmployeeErrors.UserTakenCode => StatusCodes.Status409Conflict,
            EmployeeErrors.NoUserCode => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest,
        },
        title: error.Message,
        extensions: new Dictionary<string, object?> { ["code"] = error.Code });

    internal sealed record EmployeeBody(string? Name, Guid? WarehouseId, Guid? UserId, bool? IsActive);

    internal sealed record OwnEmployeeBody(string? Name);
}

using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// ASP.NET Core Identity's own rules for an account with an email address, and the worker's rules for one without (ERPCO-782): the
/// framework's require a unique address, which a worker does not have.
/// </summary>
internal sealed class AccountUserValidator(IdentityErrorDescriber errors) : UserValidator<AppUser>(errors)
{
    public override async Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(user);

        if (!user.IsWorker)
        {
            return await base.ValidateAsync(manager, user);
        }

        if (user.Email is not null
            || user.UserName is null
            || !SignInNames.TryParseWorker(user.UserName, out _, out var code)
            || code is null)
        {
            return IdentityResult.Failed(Describer.InvalidUserName(user.UserName));
        }

        var other = await manager.FindByNameAsync(user.UserName);
        return other is null || other.Id == user.Id
            ? IdentityResult.Success
            : IdentityResult.Failed(Describer.DuplicateUserName(user.UserName));
    }
}

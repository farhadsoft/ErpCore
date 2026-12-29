using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// A person who signs in. Most are named by their email address. A worker without one (ERPCO-782) is made by a company's
/// administrator, belongs to that company alone and is named <c>name@companycode</c>.
/// </summary>
internal sealed class AppUser : IdentityUser<Guid>
{
    /// <summary>The company that created the account of a worker without email; null for an account with an address.</summary>
    public TenantId? WorkerOfTenantId { get; private set; }

    /// <summary>The password is one the program made: no session is started until the worker has chosen their own.</summary>
    public bool MustChangePassword { get; private set; }

    public DateTimeOffset? PasswordGivenAt { get; private set; }

    /// <summary>The administrator who gave the last first password.</summary>
    public Guid? PasswordGivenBy { get; private set; }

    public bool IsWorker => WorkerOfTenantId is not null;

    /// <summary>An account may sign in once its address is confirmed; a worker has none to confirm.</summary>
    public bool MaySignIn => IsWorker || EmailConfirmed;

    /// <summary>The name a person signs in with and is shown by.</summary>
    public string SignInName => Email ?? UserName ?? string.Empty;

    /// <summary>A user named by their email address, with a time-ordered ID like every other entity (architecture rule 6).</summary>
    public static AppUser Create(string email) => new() { Id = Guid.CreateVersion7(), UserName = email, Email = email };

    public static AppUser CreateWorker(TenantId company, string signInName) =>
        new() { Id = Guid.CreateVersion7(), UserName = signInName, WorkerOfTenantId = company };

    /// <summary>An administrator gave a new first password; its hash is set by the caller.</summary>
    public void FirstPasswordGiven(Guid by, DateTimeOffset at)
    {
        MustChangePassword = true;
        PasswordGivenBy = by;
        PasswordGivenAt = at;
    }

    public void OwnPasswordChosen() => MustChangePassword = false;
}

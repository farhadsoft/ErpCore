using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Identity.Domain;

internal sealed class AppUser : IdentityUser<Guid>
{
    /// <summary>A user named by their email address, with a time-ordered ID like every other entity (architecture rule 6).</summary>
    public static AppUser Create(string email) => new() { Id = Guid.CreateVersion7(), UserName = email, Email = email };
}

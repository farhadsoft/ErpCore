namespace ErpCore.Modules.Identity.Contracts;

/// <summary>A right name and password.</summary>
/// <param name="UserId">The account.</param>
/// <param name="CompanyCode">A worker's company code, for the browser to remember; null for an account with an email address.</param>
/// <param name="OwnPasswordTicket">
/// Set when the worker still has the first password: no session was started, and this short-lived ticket lets the next page set their own.
/// </param>
public sealed record SignedIn(Guid UserId, string? CompanyCode, string? OwnPasswordTicket);

/// <summary>What choosing an own password came to.</summary>
/// <param name="Name">The worker's user name.</param>
/// <param name="CompanyCode">For the browser to remember.</param>
/// <param name="Faults">Everything wrong with the password; when empty it was saved and the worker is signed in.</param>
public sealed record OwnPasswordOutcome(string Name, string? CompanyCode, IReadOnlyList<PasswordFault> Faults);

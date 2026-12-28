namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// What the page behind an emailed invitation link may say before it is accepted: the company, the address the account has and the
/// stored names of the roles the invitation gives.
/// </summary>
public sealed record InvitationLinkDetails(string CompanyName, string Email, IReadOnlyList<string> Roles);

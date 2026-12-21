using ErpCore.Infrastructure.Hosting;
using Microsoft.Extensions.Configuration;

namespace ErpCore.Api.Hosting;

/// <summary>
/// Absolute links for emails, built on <c>Identity:PublicOrigin</c> and never on the request's Host header: a forged host must not
/// be able to point a confirmation link at another site.
/// </summary>
internal sealed class PublicLinks(IConfiguration configuration)
{
    public Uri For(string path) => new(PublicOrigin.Get(configuration), path);
}

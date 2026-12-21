using System.Net;
using ErpCore.Infrastructure.Auditing;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Audit.Tests;

/// <summary>
/// The network fields of a security event: the user agent is whatever the client sends, so it is cut to
/// <see cref="AuditNetwork.MaxUserAgentLength"/> characters before it reaches the trail; one request cannot write kilobytes into it.
/// </summary>
public sealed class AuditNetworkTests
{
    [Fact]
    public void A_ten_kilobyte_user_agent_is_cut_to_the_maximum()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.77");
        context.Request.Headers.UserAgent = new string('a', 10 * 1024);

        var fields = AuditNetwork.Fields(context);

        var userAgent = Assert.Single(fields, f => f.Field == "userAgent").New;
        Assert.Equal(256, userAgent!.Length);
        Assert.Equal(new string('a', 256), userAgent);
        Assert.Equal("198.51.100.77", Assert.Single(fields, f => f.Field == "ip").New);
    }

    [Fact]
    public void A_short_user_agent_is_kept_as_it_is()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.UserAgent = "Mozilla/5.0 (test)";

        Assert.Equal("Mozilla/5.0 (test)", Assert.Single(AuditNetwork.Fields(context), f => f.Field == "userAgent").New);
    }
}

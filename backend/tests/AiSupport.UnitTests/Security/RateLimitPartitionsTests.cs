using System.Net;
using System.Security.Claims;
using AiSupport.Api.Common.Security;
using Microsoft.AspNetCore.Http;

namespace AiSupport.UnitTests.Security;

public sealed class RateLimitPartitionsTests
{
    private static DefaultHttpContext Context(string ip, ClaimsIdentity? identity = null)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (identity is not null)
            context.User = new ClaimsPrincipal(identity);
        return context;
    }

    [Fact]
    public void A_signed_in_user_is_counted_by_user_id_on_any_network()
    {
        var identity = new ClaimsIdentity([new Claim("sub", "user-1")], authenticationType: "Bearer");

        Assert.Equal("user:user-1", RateLimitPartitions.UserOrIp(Context("10.0.0.1", identity)));
        Assert.Equal("user:user-1", RateLimitPartitions.UserOrIp(Context("192.168.1.9", identity)));
    }

    [Fact]
    public void Anyone_else_is_counted_by_ip_address()
    {
        // A claim without an authenticated identity (no authentication type) doesn't count as signed in.
        var unauthenticated = new ClaimsIdentity([new Claim("sub", "user-1")]);

        Assert.Equal("ip:10.0.0.1", RateLimitPartitions.UserOrIp(Context("10.0.0.1")));
        Assert.Equal("ip:10.0.0.1", RateLimitPartitions.UserOrIp(Context("10.0.0.1", unauthenticated)));
        Assert.Equal("ip:unknown", RateLimitPartitions.Ip(new DefaultHttpContext()));
    }
}

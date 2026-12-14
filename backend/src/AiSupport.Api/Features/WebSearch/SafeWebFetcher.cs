using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.Features.WebSearch;

// A page as downloaded: where it ended up (after redirects) and its HTML.
public sealed record FetchedPage(string Url, string Html);

public interface IWebPageFetcher
{
    // null = the page couldn't (or mustn't) be read: blocked address, robots.txt, not HTML, timeout, HTTP error.
    // The reason is logged; for the assistant, "couldn't read it" is all that matters.
    Task<FetchedPage?> FetchAsync(string url, CancellationToken cancellationToken);
}

// Downloads web pages for the assistant, SAFELY. A server that fetches URLs it was given is a classic attack target:
// SSRF (server-side request forgery). A search result, a redirect or a DNS answer could point at OUR network instead
// of the internet: http://localhost:5080/..., the Qdrant or PostgreSQL ports, the router at 192.168.1.1, or a cloud's
// metadata service at 169.254.169.254, which hands out credentials. Defences, in layers:
//   1. Only http/https on the standard ports (80/443).
//   2. The check happens at CONNECT time (SocketsHttpHandler.ConnectCallback): the host name is resolved and EVERY
//      address must be public. Checking the URL text alone is not enough: "evil.example" can resolve to 127.0.0.1, or
//      resolve to a public address when checked and a private one a moment later (DNS rebinding). Here, the address we
//      check is the address we connect to.
//   3. Redirects are followed by hand (at most 3), and each new URL goes through 1. and 2. again.
//   4. Limits: a timeout per page, a maximum size (the rest is never downloaded), HTML only.
// And politeness: robots.txt is respected, and the User-Agent says who we are.
public sealed class SafeWebFetcher : IWebPageFetcher, IDisposable
{
    public const int MaxRedirects = 3;

    private readonly HttpClient _http;
    private readonly WebSearchSettings _settings;
    private readonly IMemoryCache _cache;
    private readonly ILogger<SafeWebFetcher> _logger;

    public SafeWebFetcher(IOptions<WebSearchSettings> options, IMemoryCache cache, ILogger<SafeWebFetcher> logger)
    {
        _settings = options.Value;
        _cache = cache;
        _logger = logger;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,   // (3) we follow redirects ourselves
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),   // pick up DNS changes
            ConnectCallback = ConnectToPublicAddressAsync,          // (2)
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };   // per-request timeouts below
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(_settings.UserAgent);
        _http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.9,*/*;q=0.5");
        _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en;q=0.9");
    }

    public async Task<FetchedPage?> FetchAsync(string url, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_settings.PageTimeoutSeconds));
        try
        {
            var current = url;
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                if (!IsAllowedUrl(current, out var uri))
                {
                    _logger.LogInformation("Web fetch refused (not an allowed URL): {Url}", current);
                    return null;
                }
                if (_settings.RespectRobotsTxt && !await IsAllowedByRobotsAsync(uri, timeout.Token))
                {
                    _logger.LogInformation("Web fetch skipped (robots.txt): {Url}", current);
                    return null;
                }

                using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
                {
                    current = new Uri(uri, location).ToString();   // relative redirects are relative to the current URL
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Web fetch got HTTP {Status}: {Url}", (int)response.StatusCode, current);
                    return null;
                }
                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (mediaType is not ("text/html" or "application/xhtml+xml"))
                {
                    _logger.LogInformation("Web fetch skipped ({MediaType}): {Url}", mediaType, current);
                    return null;
                }
                var html = await ReadLimitedAsync(response, timeout.Token);
                return new FetchedPage(uri.ToString(), html);
            }
            _logger.LogInformation("Web fetch gave up after {Max} redirects: {Url}", MaxRedirects, url);
            return null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
            && ex is HttpRequestException or TaskCanceledException or IOException or BlockedAddressException)
        {
            _logger.LogInformation("Web fetch failed for {Url}: {Reason}", url, ex.GetBaseException().Message);
            return null;
        }
    }

    // (1) http/https, default ports only, a DNS name or a PUBLIC IP literal, no user:password@ in the URL.
    public static bool IsAllowedUrl(string url, out Uri uri)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out uri!)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo))
            return false;
        return uri.HostNameType switch
        {
            UriHostNameType.Dns => !uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                                   && !uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
                                   && uri.Host.Contains('.', StringComparison.Ordinal),
            UriHostNameType.IPv4 or UriHostNameType.IPv6 => IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out var ip) && IsPublicAddress(ip),
            _ => false,
        };
    }

    // Everything that is NOT the public internet: this machine, private networks, link-local (incl. cloud metadata at
    // 169.254.169.254), carrier-grade NAT, multicast, reserved and documentation ranges.
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)
            || address.Equals(IPAddress.Broadcast))
            return false;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 0                                   // 0.0.0.0/8 "this network"
                || b[0] == 10                                    // 10.0.0.0/8 private
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)    // 100.64.0.0/10 carrier-grade NAT
                || b[0] == 127                                   // loopback
                || (b[0] == 169 && b[1] == 254)                  // link-local, cloud metadata
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)     // 172.16.0.0/12 private
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)       // 192.0.0.0/24 protocol assignments
                || (b[0] == 192 && b[1] == 0 && b[2] == 2)       // documentation
                || (b[0] == 192 && b[1] == 168)                  // 192.168.0.0/16 private
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19))   // benchmarking
                || (b[0] == 198 && b[1] == 51 && b[2] == 100)    // documentation
                || (b[0] == 203 && b[1] == 0 && b[2] == 113)     // documentation
                || b[0] >= 224);                                 // multicast, reserved, broadcast
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast
                || (b[0] & 0xFE) == 0xFC                        // fc00::/7 unique local
                || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8)   // 2001:db8::/32 documentation
                || (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B)   // 64:ff9b::/96 NAT64 (could reach v4 private)
                || address.IsIPv6Teredo
                || (b[0] == 0x20 && b[1] == 0x02));                                  // 2002::/16 6to4 (embeds any v4)
        }
        return false;
    }

    private static async ValueTask<Stream> ConnectToPublicAddressAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, cancellationToken);
        // ALL addresses must be public: otherwise the OS could pick (or fall back to) the private one.
        if (addresses.Length == 0 || !addresses.All(IsPublicAddress))
            throw new BlockedAddressException($"'{host}' resolves to a non-public address.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private async Task<string> ReadLimitedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[_settings.MaxPageBytes];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken)) > 0)
            total += read;
        var charset = response.Content.Headers.ContentType?.CharSet?.Trim('"');
        Encoding encoding;
        try { encoding = string.IsNullOrEmpty(charset) ? Encoding.UTF8 : Encoding.GetEncoding(charset); }
        catch (ArgumentException) { encoding = Encoding.UTF8; }
        return encoding.GetString(buffer, 0, total);
    }

    // robots.txt, cached per site for an hour. Missing (4xx) = everything allowed; unreachable or 5xx = nothing allowed
    // (the site may be struggling; don't add load). Fetched through the same safe client.
    private async Task<bool> IsAllowedByRobotsAsync(Uri page, CancellationToken cancellationToken)
    {
        var site = page.GetLeftPart(UriPartial.Authority);
        var robots = await _cache.GetOrCreateAsync($"robots:{site}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            try
            {
                using var response = await _http.GetAsync(new Uri(site + "/robots.txt"), cancellationToken);
                var status = (int)response.StatusCode;
                if (status is >= 400 and < 500)
                    return RobotsTxt.AllowAll;
                if (!response.IsSuccessStatusCode && !IsRedirect(response.StatusCode))
                    return RobotsTxt.DisallowAll;
                if (IsRedirect(response.StatusCode))
                    return RobotsTxt.AllowAll;   // e.g. http → https; the page itself will be checked on the new site
                return RobotsTxt.Parse(await response.Content.ReadAsStringAsync(cancellationToken), _settings.RobotsToken);
            }
            // A blocked address is NOT swallowed here: the whole site is off limits, and FetchAsync logs why.
            catch (Exception ex) when (ex is HttpRequestException { InnerException: not BlockedAddressException } or TaskCanceledException)
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
                return RobotsTxt.DisallowAll;
            }
        });
        return robots!.IsAllowed(page.PathAndQuery);
    }

    private static bool IsRedirect(HttpStatusCode status) => (int)status is 301 or 302 or 303 or 307 or 308;

    public void Dispose() => _http.Dispose();
}

public sealed class BlockedAddressException(string message) : Exception(message);

using System.Net;
using System.Net.Http;

namespace Joruvo.Core.Updates;

/// <summary>HttpClient defaults for the small, short-lived GitHub release metadata request.</summary>
public static class UpdateHttp
{
    public static HttpClient CreateClient(JoruvoVersion version)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 4,
            DefaultProxyCredentials = CredentialCache.DefaultCredentials,
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(20),
        };

        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Joruvo/{version} (update-check)");
        return client;
    }
}

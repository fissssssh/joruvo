using System.Net;
using System.Net.Http;

namespace Joruvo.Core.Updates;

/// <summary>HttpClient defaults for the small GitHub release metadata request and the installer download.</summary>
public static class UpdateHttp
{
    public static HttpClient CreateClient(JoruvoVersion version)
    {
        return Create(version, TimeSpan.FromSeconds(20));
    }

    /// <summary>A separate client is needed because the installer can take much longer than the metadata request.</summary>
    public static HttpClient CreateDownloadClient(JoruvoVersion version)
    {
        return Create(version, TimeSpan.FromMinutes(30));
    }

    private static HttpClient Create(JoruvoVersion version, TimeSpan timeout)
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
            Timeout = timeout,
        };

        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Joruvo/{version} (update-check)");
        return client;
    }
}

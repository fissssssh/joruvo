using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Joruvo.Core.Dependencies;

namespace Joruvo.Core.Tests;

internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.OrdinalIgnoreCase);

    public List<string> RequestedUris { get; } = [];

    public StubHttpMessageHandler Add(Uri uri, byte[] content)
    {
        _routes[uri.ToString()] = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(content),
        };
        return this;
    }

    public StubHttpMessageHandler AddText(Uri uri, string content)
    {
        return Add(uri, System.Text.Encoding.UTF8.GetBytes(content));
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var uri = request.RequestUri?.ToString() ?? string.Empty;
        lock (RequestedUris)
        {
            RequestedUris.Add(uri);
        }

        if (_routes.TryGetValue(uri, out var factory))
        {
            return Task.FromResult(factory());
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

internal sealed class TempDependencyEnvironment : IDisposable
{
    private static readonly string[] Variables =
    [
        "JORUVO_DEPS",
        "JORUVO_DATA_DIR",
        "JORUVO_DEP_SOURCE",
        "JORUVO_FFMPEG",
        "JORUVO_NO_DEP_DOWNLOAD",
        "ADB",
        "ANDROID_HOME",
        "ANDROID_SDK_ROOT",
    ];

    private readonly Dictionary<string, string?> _saved;

    public TempDependencyEnvironment()
    {
        Root = Path.Combine(Path.GetTempPath(), "joruvo-deps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);

        _saved = Variables.ToDictionary(variable => variable, Environment.GetEnvironmentVariable);
        foreach (var variable in Variables)
        {
            Environment.SetEnvironmentVariable(variable, null);
        }

        Environment.SetEnvironmentVariable("JORUVO_DEPS", Root);
        Environment.SetEnvironmentVariable("JORUVO_DATA_DIR", Path.Combine(Root, "data"));
    }

    public string Root { get; }

    public void Dispose()
    {
        foreach (var (variable, value) in _saved)
        {
            Environment.SetEnvironmentVariable(variable, value);
        }

        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Temp cleanup is best effort.
        }
    }
}

internal sealed class RecordingProgress : IProgress<DependencyProgress>
{
    public System.Collections.Concurrent.ConcurrentQueue<DependencyProgress> Values { get; } = new();

    public void Report(DependencyProgress value) => Values.Enqueue(value);
}

internal static class DependencyTestData
{
    public static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Joruvo.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return AppContext.BaseDirectory;
    }

    public static byte[] CreateZip(params (string Name, byte[] Data)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
                using var target = entry.Open();
                target.Write(data);
            }
        }

        return stream.ToArray();
    }

    public static byte[] FfmpegZip()
    {
        var random = new Random(20261204);
        var entries = new List<(string Name, byte[] Data)>();
        foreach (var library in DependencySources.FfmpegRequiredLibraries)
        {
            var data = new byte[4096];
            random.NextBytes(data);
            entries.Add(($"ffmpeg-n9.1-latest-win64-lgpl-shared-9.1/bin/{library}", data));
        }

        entries.Add(("ffmpeg-n9.1-latest-win64-lgpl-shared-9.1/LICENSE.txt", "LGPL-2.1-or-later"u8.ToArray()));
        entries.Add(("ffmpeg-n9.1-latest-win64-lgpl-shared-9.1/README.txt", "not needed"u8.ToArray()));
        return CreateZip(entries.ToArray());
    }

    public static string FfmpegArchiveFileName =>
        Path.GetFileName(DependencySources.FfmpegArchiveUri.LocalPath);

    public static byte[] AdbZip(string revision)
    {
        var adb = new byte[4096];
        adb[0] = (byte)'M';
        adb[1] = (byte)'Z';
        new Random(42).NextBytes(adb.AsSpan(2));

        return CreateZip(
            ("platform-tools/adb.exe", adb),
            ("platform-tools/AdbWinApi.dll", "api"u8.ToArray()),
            ("platform-tools/AdbWinUsbApi.dll", "usb"u8.ToArray()),
            ("platform-tools/source.properties", System.Text.Encoding.UTF8.GetBytes($"Pkg.Revision={revision}\n")));
    }

    public static string AdbRepositoryXml(string sha1, long size, string revision, string url)
    {
        var parts = revision.Split('.');
        return $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <sdk:sdk-repository xmlns:sdk="http://schemas.android.com/sdk/1.0">
              <remotePackage path="platform-tools">
                <revision>
                  <major>{parts[0]}</major>
                  <minor>{parts[1]}</minor>
                  <micro>{parts[2]}</micro>
                </revision>
                <archives>
                  <archive>
                    <complete>
                      <size>{size}</size>
                      <checksum>{sha1}</checksum>
                      <url>{url}</url>
                    </complete>
                    <host-os>windows</host-os>
                  </archive>
                  <archive>
                    <complete>
                      <size>1</size>
                      <checksum>0000000000000000000000000000000000000000</checksum>
                      <url>platform-tools_r00-linux.zip</url>
                    </complete>
                    <host-os>linux</host-os>
                  </archive>
                </archives>
              </remotePackage>
            </sdk:sdk-repository>
            """;
    }

    public static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string Sha1Hex(byte[] data) => Convert.ToHexString(SHA1.HashData(data)).ToLowerInvariant();
}

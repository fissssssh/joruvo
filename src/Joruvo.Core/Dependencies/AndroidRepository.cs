using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Joruvo.Core.Dependencies;

/// <summary>One platform-tools archive entry from Google's SDK repository index.</summary>
public sealed record AndroidArchive(Uri Uri, string? Sha1, long? Size, string? Version);

/// <summary>
/// Parses Google's <c>repository2-1.xml</c> to find the current Windows platform-tools archive and
/// its published SHA-1. The index is the authoritative source of both the URL and the checksum, so
/// there is no hard-coded platform-tools version to rot.
/// </summary>
public static class AndroidRepository
{
    public static AndroidArchive? ParsePlatformToolsWindows(string xml, Uri baseUri)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(baseUri);

        XDocument document;
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
        {
            document = XDocument.Load(stream, LoadOptions.None);
        }

        var root = document.Root;
        if (root is null)
        {
            return null;
        }

        // The real index uses a prefixed root (<sdk:sdk-repository>) with unprefixed child
        // elements, so match on local names instead of a single namespace.
        var package = root
            .Descendants()
            .FirstOrDefault(element =>
                element.Name.LocalName == "remotePackage" &&
                string.Equals(
                    (string?)element.Attribute("path"),
                    DependencySources.AndroidPlatformToolsPackage,
                    StringComparison.Ordinal) &&
                !string.Equals(
                    (string?)element.Attribute("obsolete"),
                    "true",
                    StringComparison.OrdinalIgnoreCase));

        if (package is null)
        {
            return null;
        }

        var version = ReadRevision(Child(package, "revision"));
        foreach (var archive in package.Descendants().Where(element => element.Name.LocalName == "archive"))
        {
            if (!string.Equals(
                    (string?)Child(archive, "host-os"),
                    DependencySources.WindowsHostOs,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var complete = Child(archive, "complete");
            var url = ((string?)Child(complete, "url"))?.Trim();
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(baseUri, url, out var uri))
            {
                continue;
            }

            var checksum = ((string?)Child(complete, "checksum"))?.Trim();
            var sizeText = ((string?)Child(complete, "size"))?.Trim();
            long? size = long.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;

            return new AndroidArchive(
                uri,
                string.IsNullOrEmpty(checksum) ? null : checksum.ToLowerInvariant(),
                size,
                version);
        }

        return null;
    }

    private static XElement? Child(XElement? parent, string localName)
    {
        return parent?
            .Elements()
            .FirstOrDefault(element => element.Name.LocalName == localName);
    }

    private static string? ReadRevision(XElement? revision)
    {
        if (revision is null)
        {
            return null;
        }

        var parts = new List<string>(3);
        foreach (var name in new[] { "major", "minor", "micro" })
        {
            var value = ((string?)Child(revision, name))?.Trim();
            if (!string.IsNullOrEmpty(value))
            {
                parts.Add(value);
            }
        }

        return parts.Count == 0 ? null : string.Join('.', parts);
    }
}

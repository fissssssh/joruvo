namespace Joruvo.Core.Updates;

/// <summary>A downloadable release asset. <see cref="Sha256"/> is the lowercase hex digest published
/// by GitHub for the asset and is verified after download.</summary>
public sealed record UpdateAsset(string Name, Uri DownloadUrl, long Size, string Sha256);

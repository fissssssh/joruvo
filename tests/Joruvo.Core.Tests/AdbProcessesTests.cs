using Joruvo.Core.Adb;

namespace Joruvo.Core.Tests;

public sealed class AdbProcessesTests
{
    [Theory]
    [InlineData(@"C:\Apps\Joruvo", @"C:\Apps\Joruvo\tools\adb\adb.exe", true)]
    [InlineData(@"C:\Apps\Joruvo\", @"C:\apps\joruvo\tools\adb\adb.exe", true)]
    [InlineData(@"C:\Apps\Joruvo", @"C:\Apps\Joruvo2\tools\adb\adb.exe", false)]
    [InlineData(@"C:\Apps\Joruvo", @"C:\Android\platform-tools\adb.exe", false)]
    [InlineData("", @"C:\Apps\Joruvo\tools\adb\adb.exe", false)]
    [InlineData(@"C:\Apps\Joruvo", null, false)]
    public void IsUnder_MatchesOnlyPathsInsideDirectory(string directory, string? executablePath, bool expected)
    {
        Assert.Equal(expected, AdbProcesses.IsUnder(directory, executablePath));
    }

    [Fact]
    public void KillFrom_ReturnsZeroForDirectoryWithoutProcesses()
    {
        var missing = Path.Combine(Path.GetTempPath(), "joruvo-missing-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(0, AdbProcesses.KillFrom(missing));
    }
}

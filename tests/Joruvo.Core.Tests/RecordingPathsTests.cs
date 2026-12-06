using Joruvo.Core.Media;

namespace Joruvo.Core.Tests;

public sealed class RecordingPathsTests
{
    [Fact]
    public void FirstSession_UsesRequestedPath()
    {
        Assert.Equal(
            Path.Combine("clips", "capture.joruvo"),
            RecordingPaths.ForSession(Path.Combine("clips", "capture.joruvo"), 0));
    }

    [Fact]
    public void LaterSessions_GetNumberedNames()
    {
        var basePath = Path.Combine("clips", "capture.joruvo");

        Assert.Equal(Path.Combine("clips", "capture.1.joruvo"), RecordingPaths.ForSession(basePath, 1));
        Assert.Equal(Path.Combine("clips", "capture.2.joruvo"), RecordingPaths.ForSession(basePath, 2));
    }

    [Fact]
    public void ExtensionlessPath_AppendsNumberOnly()
    {
        Assert.Equal("capture.1", RecordingPaths.ForSession("capture", 1));
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentException>(() => RecordingPaths.ForSession(" ", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordingPaths.ForSession("x.joruvo", -1));
    }
}

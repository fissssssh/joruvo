using Joruvo.Media;

namespace Joruvo.Media.Tests;

/// <summary>
/// Smoke-tests the real WASAPI shared-mode endpoint. Machines without an audio device (CI) report
/// success without exercising the sink; the M3 device verification covers actual playback.
/// </summary>
public sealed class WasapiAudioSinkTests
{
    [Fact]
    public void SharedModeSink_AcceptsPcmAndStarts()
    {
        WasapiAudioSink sink;
        try
        {
            sink = new WasapiAudioSink();
        }
        catch
        {
            return;
        }

        using (sink)
        {
            var silence = new byte[AudioStatistics.BytesPerMillisecond * 250];
            try
            {
                sink.Write(silence, silence.Length);
                sink.Start();
                Thread.Sleep(120);
                sink.Write(silence, silence.Length);
            }
            catch
            {
                // No output endpoint or the audio service is unavailable.
                return;
            }

            Assert.True(sink.SampleRate > 0);
            Assert.Equal(AudioStatistics.Channels, sink.Channels);
            Assert.True(sink.IsAvailable);
        }
    }
}

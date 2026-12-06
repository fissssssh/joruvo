using System.IO;
using Joruvo.Core.Media;
using Joruvo.Media;
using FFmpeg.AutoGen;

namespace Joruvo.Media.Tests;

/// <summary>
/// End-to-end decode tests against the recorded fixture. They need FFmpeg shared libraries and
/// (for the hardware test) a D3D11 device; when either is unavailable the test reports success
/// without exercising native code, so CI machines without a GPU still pass.
/// </summary>
public sealed class VideoDecodeTests
{
    [Fact]
    public unsafe void HardwareDecode_RecordedFixture_RendersFrames()
    {
        var ffmpegPath = TestEnvironment.FfmpegPath();
        var fixture = TestEnvironment.RecordingFixture();
        if (ffmpegPath is null || fixture is null)
        {
            return;
        }

        FfmpegRuntime.Initialize(ffmpegPath);
        GraphicsDevice graphics;
        try
        {
            graphics = GraphicsDevice.Create();
        }
        catch
        {
            return;
        }

        using (graphics)
        {
            var source = RecordingVideoSource.OpenAsync(fixture, paceRealtime: false)
                .GetAwaiter().GetResult();
            FfmpegVideoDecoder? decoder = null;
            VideoProcessorConverter? converter = null;
            var frames = 0;
            var hardwareFrames = 0;
            try
            {
                while (true)
                {
                    var packet = source.ReadPacketAsync().AsTask().GetAwaiter().GetResult();
                    if (packet is null)
                    {
                        break;
                    }

                    try
                    {
                        if (packet.IsConfig)
                        {
                            decoder?.Dispose();
                            decoder = new FfmpegVideoDecoder(
                                source.Codec,
                                new VideoDecodeOptions { PreferHardware = true },
                                graphics);
                            decoder.Open(packet.Data.Span);
                            continue;
                        }

                        Assert.NotNull(decoder);
                        decoder!.Decode(packet.Data.Span, packet.Pts, (frame, isHardware) =>
                        {
                            if (isHardware)
                            {
                                converter ??= new VideoProcessorConverter(graphics, frame->width, frame->height);
                                converter.Render(frame);
                                hardwareFrames++;
                            }

                            frames++;
                        });
                    }
                    finally
                    {
                        packet.Dispose();
                    }
                }

                Assert.Equal(60, frames);

                // A machine without a hardware decoder still passes the decode part above; the
                // GPU conversion/read-back assertions only make sense for D3D11VA frames.
                if (hardwareFrames == 0)
                {
                    return;
                }

                Assert.Equal(frames, hardwareFrames);
                Assert.NotNull(converter);
                Assert.Equal(320, converter!.Width);
                Assert.Equal(180, converter.Height);

                var bmp = Path.Combine(Path.GetTempPath(), $"joruvo-media-{Guid.NewGuid():N}.bmp");
                try
                {
                    converter.SaveBmp(bmp);
                    Assert.True(new FileInfo(bmp).Length > 320 * 180 * 4);
                }
                finally
                {
                    File.Delete(bmp);
                }
            }
            finally
            {
                converter?.Dispose();
                decoder?.Dispose();
                source.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
    }

    [Fact]
    public unsafe void SoftwareDecode_RecordedFixture_ProducesFrames()
    {
        var ffmpegPath = TestEnvironment.FfmpegPath();
        var fixture = TestEnvironment.RecordingFixture();
        if (ffmpegPath is null || fixture is null)
        {
            return;
        }

        FfmpegRuntime.Initialize(ffmpegPath);
        var source = RecordingVideoSource.OpenAsync(fixture, paceRealtime: false).GetAwaiter().GetResult();
        FfmpegVideoDecoder? decoder = null;
        var frames = 0;
        var hardwareFrames = 0;
        try
        {
            while (true)
            {
                var packet = source.ReadPacketAsync().AsTask().GetAwaiter().GetResult();
                if (packet is null)
                {
                    break;
                }

                try
                {
                    if (packet.IsConfig)
                    {
                        decoder?.Dispose();
                        decoder = new FfmpegVideoDecoder(
                            source.Codec,
                            new VideoDecodeOptions { PreferHardware = false },
                            null);
                        decoder.Open(packet.Data.Span);
                        continue;
                    }

                    decoder!.Decode(packet.Data.Span, packet.Pts, (frame, isHardware) =>
                    {
                        frames++;
                        if (isHardware)
                        {
                            hardwareFrames++;
                        }

                        Assert.Equal(320, frame->width);
                        Assert.Equal(180, frame->height);
                    });
                }
                finally
                {
                    packet.Dispose();
                }
            }

            Assert.Equal(60, frames);
            Assert.Equal(0, hardwareFrames);
            Assert.False(decoder!.IsHardware);
        }
        finally
        {
            decoder?.Dispose();
            source.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}

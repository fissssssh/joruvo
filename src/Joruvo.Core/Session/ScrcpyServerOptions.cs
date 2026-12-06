using System.Globalization;
using Joruvo.Core.Protocol;

namespace Joruvo.Core.Session;

/// <summary>Options forwarded to the scrcpy server, plus local connection settings.</summary>
public sealed class ScrcpyServerOptions
{
    public string? AdbPath { get; set; }

    public int? AdbServerPort { get; set; }

    public string? ServerJarPath { get; set; }

    public string DeviceServerPath { get; set; } = ScrcpyProtocol.DeviceServerPath;

    public string ServerVersion { get; set; } = ScrcpyProtocol.ServerVersion;

    public bool Video { get; set; } = true;

    public bool Audio { get; set; } = true;

    public bool Control { get; set; } = true;

    /// <summary>false = reverse tunnel (default), true = adb forward.</summary>
    public bool TunnelForward { get; set; }

    public int MaxSize { get; set; } = 1920;

    public int VideoBitRate { get; set; } = 8_000_000;

    public double MaxFps { get; set; } = 60;

    public string VideoCodec { get; set; } = "h264";

    public string AudioCodec { get; set; } = "opus";

    /// <summary>Audio capture source: <c>output</c> (device playback) or <c>mic</c>.</summary>
    public string AudioSource { get; set; } = "output";

    /// <summary>Audio bit rate in bits/s (scrcpy default is 128 kbps).</summary>
    public int AudioBitRate { get; set; } = 128_000;

    public string LogLevel { get; set; } = "info";

    public bool StayAwake { get; set; } = true;

    public bool PowerOn { get; set; } = true;

    public bool ClipboardAutosync { get; set; } = true;

    public bool ShowTouches { get; set; }

    public int Port { get; set; } = ScrcpyProtocol.DefaultPort;

    /// <summary>31-bit session id, used to build the device socket name.</summary>
    public int Scid { get; set; } = Random.Shared.Next(1, int.MaxValue);

    public string SocketName => ScrcpyProtocol.SocketName(Scid);

    public IReadOnlyList<string> BuildServerArguments(bool? tunnelForward = null)
    {
        var forward = tunnelForward ?? TunnelForward;
        var arguments = new List<string>
        {
            $"CLASSPATH={DeviceServerPath}",
            "app_process",
            "/",
            "com.genymobile.scrcpy.Server",
            ServerVersion,
            $"scid={Scid:x8}",
            $"log_level={LogLevel}",
        };

        if (!Video)
        {
            arguments.Add("video=false");
        }

        if (!Audio)
        {
            arguments.Add("audio=false");
        }

        if (!Control)
        {
            arguments.Add("control=false");
        }

        if (Video)
        {
            arguments.Add($"max_size={MaxSize}");
            arguments.Add($"video_bit_rate={VideoBitRate}");
            if (MaxFps > 0)
            {
                arguments.Add($"max_fps={MaxFps.ToString("0.###", CultureInfo.InvariantCulture)}");
            }
            if (!string.Equals(VideoCodec, "h264", StringComparison.OrdinalIgnoreCase))
            {
                arguments.Add($"video_codec={VideoCodec}");
            }
        }

        if (Audio)
        {
            if (!string.IsNullOrWhiteSpace(AudioCodec) &&
                !string.Equals(AudioCodec, "opus", StringComparison.OrdinalIgnoreCase))
            {
                arguments.Add($"audio_codec={AudioCodec}");
            }

            if (!string.IsNullOrWhiteSpace(AudioSource) &&
                !string.Equals(AudioSource, "output", StringComparison.OrdinalIgnoreCase))
            {
                arguments.Add($"audio_source={AudioSource}");
            }

            if (AudioBitRate != 128_000)
            {
                arguments.Add($"audio_bit_rate={AudioBitRate}");
            }
        }

        if (forward)
        {
            arguments.Add("tunnel_forward=true");
        }

        if (StayAwake)
        {
            arguments.Add("stay_awake=true");
        }

        if (!PowerOn)
        {
            arguments.Add("power_on=false");
        }

        if (!ClipboardAutosync)
        {
            arguments.Add("clipboard_autosync=false");
        }

        if (ShowTouches)
        {
            arguments.Add("show_touches=true");
        }

        return arguments;
    }
}

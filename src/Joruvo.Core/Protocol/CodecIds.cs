namespace Joruvo.Core.Protocol;

/// <summary>Video codecs accepted by the scrcpy server.</summary>
public enum VideoCodec
{
    Unknown = 0,
    H264,
    H265,
    Av1,
    Vp8,
    Vp9,
}

/// <summary>Audio codecs accepted by the scrcpy server.</summary>
public enum AudioCodec
{
    Unknown = 0,
    Opus,
    Aac,
    Flac,
    Raw,
}

public static class CodecIds
{
    public static bool TryParseVideo(uint id, out VideoCodec codec)
    {
        codec = id switch
        {
            0x68323634 => VideoCodec.H264, // "h264"
            0x68323635 => VideoCodec.H265, // "h265"
            0x00617631 => VideoCodec.Av1,  // "av1"
            0x00767038 => VideoCodec.Vp8,  // "vp8"
            0x00767039 => VideoCodec.Vp9,  // "vp9"
            _ => VideoCodec.Unknown,
        };
        return codec != VideoCodec.Unknown;
    }

    public static uint ToId(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => 0x68323634,
        VideoCodec.H265 => 0x68323635,
        VideoCodec.Av1 => 0x00617631,
        VideoCodec.Vp8 => 0x00767038,
        VideoCodec.Vp9 => 0x00767039,
        _ => 0,
    };

    public static bool TryParseAudio(uint id, out AudioCodec codec)
    {
        codec = id switch
        {
            0x6F707573 => AudioCodec.Opus, // "opus"
            0x00616163 => AudioCodec.Aac,  // "aac"
            0x666C6163 => AudioCodec.Flac, // "flac"
            0x00726177 => AudioCodec.Raw,  // "raw"
            _ => AudioCodec.Unknown,
        };
        return codec != AudioCodec.Unknown;
    }

    public static string Name(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => "h264",
        VideoCodec.H265 => "h265",
        VideoCodec.Av1 => "av1",
        VideoCodec.Vp8 => "vp8",
        VideoCodec.Vp9 => "vp9",
        _ => "unknown",
    };

    public static string Name(AudioCodec codec) => codec switch
    {
        AudioCodec.Opus => "opus",
        AudioCodec.Aac => "aac",
        AudioCodec.Flac => "flac",
        AudioCodec.Raw => "raw",
        _ => "unknown",
    };
}

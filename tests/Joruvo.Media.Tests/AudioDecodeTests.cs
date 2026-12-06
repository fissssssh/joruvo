using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Joruvo.Core.Protocol;
using Joruvo.Media;
using FFmpeg.AutoGen;

namespace Joruvo.Media.Tests;

public sealed class AudioDecodeTests
{
    [Fact]
    public void NormalizeExtradata_StripsScrcpyOpusHeader()
    {
        var opusHead = BuildOpusHead(2);
        var config = new byte[16 + opusHead.Length];
        "AOPUSHDR"u8.CopyTo(config);
        BinaryPrimitives.WriteInt64LittleEndian(config.AsSpan(8), opusHead.Length);
        opusHead.CopyTo(config, 16);

        var normalized = FfmpegAudioDecoder.NormalizeExtradata(AudioCodec.Opus, config);

        Assert.Equal(opusHead, normalized.ToArray());
    }

    [Fact]
    public void NormalizeExtradata_LeavesOtherCodecsAlone()
    {
        var asc = new byte[] { 0x11, 0x90 };
        Assert.Equal(asc, FfmpegAudioDecoder.NormalizeExtradata(AudioCodec.Aac, asc).ToArray());
    }

    [Fact]
    public unsafe void Decode_EncodedOpus_ProducesPcm()
    {
        var ffmpegPath = TestEnvironment.FfmpegPath();
        if (ffmpegPath is null)
        {
            return;
        }

        FfmpegRuntime.Initialize(ffmpegPath);
        var packets = EncodeOpus();
        if (packets.Count == 0)
        {
            // The bundled LGPL build may omit the Opus encoder; decoding is still covered by the
            // real-device M3 verification and the raw-playback player tests.
            return;
        }

        using var decoder = new FfmpegAudioDecoder(AudioCodec.Opus);
        decoder.Open(BuildOpusHead(2));

        long pcmBytes = 0;
        long pcmSamples = 0;
        foreach (var packet in packets)
        {
            decoder.Decode(packet, 0, (buffer, count) =>
            {
                pcmBytes += count;
                pcmSamples += count / sizeof(short);
            });
        }

        Assert.True(decoder.IsOpen);
        Assert.Equal(packets.Count, decoder.DecodedFrames);
        Assert.Equal(0, decoder.DecodeErrors);
        Assert.True(pcmBytes > 0);
        Assert.True(pcmSamples >= 40_000, $"expected about one second of PCM, got {pcmSamples} samples");
    }

    [Fact]
    public unsafe void Decode_OpusWithScrcpyHeader_PassesConfigThrough()
    {
        var ffmpegPath = TestEnvironment.FfmpegPath();
        if (ffmpegPath is null)
        {
            return;
        }

        FfmpegRuntime.Initialize(ffmpegPath);
        var packets = EncodeOpus();
        if (packets.Count == 0)
        {
            return;
        }

        var opusHead = BuildOpusHead(2);
        var config = new byte[16 + opusHead.Length];
        "AOPUSHDR"u8.CopyTo(config);
        BinaryPrimitives.WriteInt64LittleEndian(config.AsSpan(8), opusHead.Length);
        opusHead.CopyTo(config, 16);

        using var decoder = new FfmpegAudioDecoder(AudioCodec.Opus);
        decoder.Open(config);
        decoder.Decode(packets[0], 0, (_, _) => { });

        Assert.True(decoder.IsOpen);
        Assert.Equal(1, decoder.DecodedFrames);
    }

    private static byte[] BuildOpusHead(int channels)
    {
        var head = new byte[19];
        "OpusHead"u8.CopyTo(head);
        head[8] = 1; // version
        head[9] = (byte)channels;
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(10), 312); // pre-skip
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), 48_000);
        BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(16), 0); // output gain
        head[18] = 0; // channel mapping family 0
        return head;
    }

    /// <summary>Encodes one second of a 440 Hz tone with FFmpeg's Opus encoder (when available).</summary>
    private static unsafe List<byte[]> EncodeOpus()
    {
        var packets = new List<byte[]>();
        var codec = ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_OPUS);
        if (codec is null)
        {
            return packets;
        }

        var context = ffmpeg.avcodec_alloc_context3(codec);
        if (context is null)
        {
            return packets;
        }

        AVFrame* frame = null;
        AVPacket* packet = null;
        try
        {
            context->sample_rate = 48_000;
            context->bit_rate = 128_000;
            context->time_base = new AVRational { num = 1, den = 48_000 };
            ffmpeg.av_channel_layout_default(&context->ch_layout, 2);

            // FFmpeg's Opus encoder accepts interleaved s16 or float; try s16 first.
            context->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_S16;
            if (ffmpeg.avcodec_open2(context, codec, null) < 0)
            {
                context->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLT;
                if (ffmpeg.avcodec_open2(context, codec, null) < 0)
                {
                    return packets;
                }
            }

            var sampleFormat = (AVSampleFormat)context->sample_fmt;

            frame = ffmpeg.av_frame_alloc();
            packet = ffmpeg.av_packet_alloc();
            if (frame is null || packet is null)
            {
                return packets;
            }

            frame->nb_samples = context->frame_size > 0 ? context->frame_size : 960;
            frame->format = (int)sampleFormat;
            frame->sample_rate = 48_000;
            frame->ch_layout = context->ch_layout;
            if (ffmpeg.av_frame_get_buffer(frame, 0) < 0)
            {
                return packets;
            }

            const int frameCount = 50; // 50 × 20 ms = 1 s
            for (var index = 0; index < frameCount; index++)
            {
                if (ffmpeg.av_frame_make_writable(frame) < 0)
                {
                    break;
                }

                FillTone(frame, index * frame->nb_samples);
                frame->pts = index * frame->nb_samples;
                if (ffmpeg.avcodec_send_frame(context, frame) < 0)
                {
                    break;
                }

                DrainPackets(context, packet, packets);
            }

            ffmpeg.avcodec_send_frame(context, null);
            DrainPackets(context, packet, packets);
        }
        finally
        {
            if (packet is not null)
            {
                ffmpeg.av_packet_free(&packet);
            }

            if (frame is not null)
            {
                ffmpeg.av_frame_free(&frame);
            }

            ffmpeg.avcodec_free_context(&context);
        }

        return packets;
    }

    private static unsafe void DrainPackets(AVCodecContext* context, AVPacket* packet, List<byte[]> packets)
    {
        while (true)
        {
            var result = ffmpeg.avcodec_receive_packet(context, packet);
            if (result < 0)
            {
                return;
            }

            var data = new byte[packet->size];
            Marshal.Copy((IntPtr)packet->data, data, 0, packet->size);
            packets.Add(data);
            ffmpeg.av_packet_unref(packet);
        }
    }

    private static unsafe void FillTone(AVFrame* frame, int sampleOffset)
    {
        var format = (AVSampleFormat)frame->format;
        var channels = frame->ch_layout.nb_channels;
        for (var i = 0; i < frame->nb_samples; i++)
        {
            var value = (float)(Math.Sin(2 * Math.PI * 440 * (sampleOffset + i) / 48_000.0) * 0.25);
            for (var channel = 0; channel < channels; channel++)
            {
                switch (format)
                {
                    case AVSampleFormat.AV_SAMPLE_FMT_S16:
                        ((short*)frame->data[0])[(long)i * channels + channel] = (short)(value * short.MaxValue);
                        break;
                    case AVSampleFormat.AV_SAMPLE_FMT_FLT:
                        ((float*)frame->data[0])[(long)i * channels + channel] = value;
                        break;
                    case AVSampleFormat.AV_SAMPLE_FMT_FLTP:
                        ((float*)frame->extended_data[channel])[i] = value;
                        break;
                    case AVSampleFormat.AV_SAMPLE_FMT_S16P:
                        ((short*)frame->extended_data[channel])[i] = (short)(value * short.MaxValue);
                        break;
                }
            }
        }
    }
}

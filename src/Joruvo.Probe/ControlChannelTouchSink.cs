using Joruvo.Core.Session;
using Joruvo.Input;

namespace Joruvo.Probe;

/// <summary>Adapts <see cref="ControlChannel"/> touch helpers to the input layer's sink.</summary>
internal sealed class ControlChannelTouchSink : ITouchSink
{
    private readonly ControlChannel _channel;

    public ControlChannelTouchSink(ControlChannel channel)
    {
        _channel = channel;
    }

    public void TouchDown(int pointerId, int x, int y, int screenWidth, int screenHeight)
    {
        _channel.TouchDown(pointerId, x, y, screenWidth, screenHeight);
    }

    public void TouchMove(int pointerId, int x, int y, int screenWidth, int screenHeight)
    {
        _channel.TouchMove(pointerId, x, y, screenWidth, screenHeight);
    }

    public void TouchUp(int pointerId, int x, int y, int screenWidth, int screenHeight)
    {
        _channel.TouchUp(pointerId, x, y, screenWidth, screenHeight);
    }
}

namespace Joruvo.Input;

/// <summary>Minimal touch sink so the look controller can be unit-tested without a device.</summary>
public interface ITouchSink
{
    void TouchDown(int pointerId, int x, int y, int screenWidth, int screenHeight);

    void TouchMove(int pointerId, int x, int y, int screenWidth, int screenHeight);

    void TouchUp(int pointerId, int x, int y, int screenWidth, int screenHeight);
}

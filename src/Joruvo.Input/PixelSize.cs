namespace Joruvo.Input;

/// <summary>Video frame size in pixels (the coordinate space sent to the server).</summary>
public readonly record struct PixelSize(int Width, int Height)
{
    public bool IsValid => Width > 0 && Height > 0;
}

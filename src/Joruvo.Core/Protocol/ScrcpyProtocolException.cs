namespace Joruvo.Core.Protocol;

/// <summary>Base class for protocol failures.</summary>
public class ScrcpyProtocolException : Exception
{
    public ScrcpyProtocolException(string message) : base(message)
    {
    }

    public ScrcpyProtocolException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>
/// The server explicitly disabled a stream: code 0 means "disabled, continue other streams",
/// code 1 means "configuration error, abort".
/// </summary>
public sealed class ScrcpyStreamDisabledException : ScrcpyProtocolException
{
    public ScrcpyStreamDisabledException(int code)
        : base(code == 0
            ? "The device disabled this stream (usually audio capture failed)."
            : "The server reported a configuration error.")
    {
        Code = code;
    }

    public int Code { get; }
}

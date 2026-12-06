namespace Joruvo.Core.Adb;

public readonly record struct AdbResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Success => ExitCode == 0;

    public string CombinedOutput =>
        string.IsNullOrWhiteSpace(StdErr) ? StdOut : $"{StdOut}{Environment.NewLine}{StdErr}";
}

/// <summary>Raised when an adb command fails.</summary>
public sealed class AdbException : Exception
{
    public AdbException(string message, AdbResult result) : base(message)
    {
        Result = result;
    }

    public AdbResult Result { get; }
}

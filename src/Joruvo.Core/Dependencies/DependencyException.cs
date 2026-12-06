namespace Joruvo.Core.Dependencies;

/// <summary>Raised when a dependency cannot be downloaded, verified or installed.</summary>
public sealed class DependencyException : Exception
{
    public DependencyException(string message)
        : base(message)
    {
    }

    public DependencyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

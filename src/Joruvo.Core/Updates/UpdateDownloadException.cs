namespace Joruvo.Core.Updates;

public sealed class UpdateDownloadException(string message, Exception? innerException = null)
    : Exception(message, innerException);

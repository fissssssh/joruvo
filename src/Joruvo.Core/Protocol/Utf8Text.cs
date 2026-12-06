using System.Text;

namespace Joruvo.Core.Protocol;

/// <summary>UTF-8 helpers shared by the control-message writers and the input layer.</summary>
public static class Utf8Text
{
    /// <summary>Encodes <paramref name="text"/> as UTF-8, truncated to at most <paramref name="maxBytes"/>.</summary>
    public static byte[] TruncateBytes(string? text, int maxBytes)
    {
        if (string.IsNullOrEmpty(text) || maxBytes <= 0)
        {
            return [];
        }

        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length <= maxBytes)
        {
            return bytes;
        }

        // Do not split a UTF-8 sequence.
        var length = maxBytes;
        while (length > 0 && (bytes[length] & 0xC0) == 0x80)
        {
            length--;
        }

        var result = new byte[length];
        Array.Copy(bytes, result, length);
        return result;
    }

    /// <summary>Returns <paramref name="text"/> truncated to at most <paramref name="maxBytes"/> UTF-8 bytes.</summary>
    public static string TruncateString(string? text, int maxBytes)
    {
        if (string.IsNullOrEmpty(text) || Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text ?? string.Empty;
        }

        return Encoding.UTF8.GetString(TruncateBytes(text, maxBytes));
    }
}

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Larmcentralen.Domain.Entities;

/// <summary>
/// A picture in the instruktioner. The text shows it with ![Bildtext](bilder/name). The name comes from the content, so the
/// same picture is kept once, a name never gets another content, and every copy of it (apps, SharePoint) stays right.
/// </summary>
public sealed partial class Picture
{
    /// <summary>The app shrinks every picture well below this.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxPerSolution = 20;
    /// <summary>How long a picture no text uses is kept.</summary>
    public const int RetentionDays = 30;
    public const string Folder = "bilder";

    /// <summary>The key: 32 hex digits and .jpg or .png.</summary>
    public string Name { get; set; } = "";
    public byte[] Content { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>When the clean-up first found that no text uses it. Null while it is in use, or not looked at yet.</summary>
    public DateTime? UnusedSince { get; set; }

    public static string ContentTypeOf(string name) => name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg";

    /// <summary>The name for this content, or null when it isn't a JPG or PNG.</summary>
    public static string? NameOf(ReadOnlySpan<byte> content)
    {
        if (SizeOf(content) is null) return null;
        var extension = content[0] == 0x89 ? "png" : "jpg";
        return $"{Convert.ToHexStringLower(SHA256.HashData(content))[..32]}.{extension}";
    }

    public static bool IsName(string? name) => name is not null && NamePattern().IsMatch(name);

    /// <summary>The name in an address in the text ("bilder/…"), or null when it isn't one of our pictures.</summary>
    public static string? NameInUrl(string? url)
        => url is not null && url.StartsWith(Folder + "/", StringComparison.Ordinal) && IsName(url[(Folder.Length + 1)..])
            ? url[(Folder.Length + 1)..]
            : null;

    /// <summary>The pictures a text uses, each once.</summary>
    public static HashSet<string> NamesIn(string? markdown)
        => string.IsNullOrEmpty(markdown) ? [] : InText().Matches(markdown).Select(m => m.Groups[1].Value).ToHashSet();

    /// <summary>Width and height in pixels from the file's header, or null when it isn't a JPG or PNG.</summary>
    public static (int Width, int Height)? SizeOf(ReadOnlySpan<byte> content)
    {
        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (content.StartsWith(png))
            return content.Length < 24 ? null
                : Valid(BinaryPrimitives.ReadInt32BigEndian(content[16..]), BinaryPrimitives.ReadInt32BigEndian(content[20..]));

        if (content.Length < 4 || content[0] != 0xFF || content[1] != 0xD8) return null;
        var at = 2;
        while (at + 9 <= content.Length && content[at] == 0xFF)
        {
            var marker = content[at + 1];
            if (marker == 0xFF) { at++; continue; } // padding
            // The frame headers (SOF0 to SOF15), without DHT, JPG and DAC that lie among them.
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                return Valid(BinaryPrimitives.ReadUInt16BigEndian(content[(at + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(content[(at + 5)..]));
            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(content[(at + 2)..]);
        }
        return null;

        static (int, int)? Valid(int width, int height) => width > 0 && height > 0 ? (width, height) : null;
    }

    [GeneratedRegex(@"\A[0-9a-f]{32}\.(?:jpg|png)\z")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"\bbilder/([0-9a-f]{32}\.(?:jpg|png))\b")]
    private static partial Regex InText();
}

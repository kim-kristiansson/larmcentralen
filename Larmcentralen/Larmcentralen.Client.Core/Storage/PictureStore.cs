using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Larmcentralen.Client.Core.Storage;

/// <summary>
/// This device's copy of the pictures in the instruktioner: one file each, in a folder beside the local database. The text
/// shows them with ![Bildtext](bilder/name). A name is made from the content (the server makes the same one), so a file is
/// never out of date.
/// </summary>
public sealed partial class PictureStore(string folder)
{
    public const string UrlPrefix = "bilder/";

    /// <summary>The server refuses larger ones. The editor shrinks pictures to well below it.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxPerSolution = 20;

    /// <summary>How long a picture no text uses is kept. A text being written may still need it.</summary>
    private static readonly TimeSpan KeepUnused = TimeSpan.FromDays(30);

    public static bool IsName(string? name) => name is not null && NamePattern().IsMatch(name);

    /// <summary>The name in an address ("bilder/…"), or null when it isn't one of our pictures.</summary>
    public static string? NameInUrl(string? url)
        => url is not null && url.StartsWith(UrlPrefix, StringComparison.Ordinal) && IsName(url[UrlPrefix.Length..]) ? url[UrlPrefix.Length..] : null;

    /// <summary>The pictures a text uses, each once.</summary>
    public static HashSet<string> NamesIn(string? markdown)
        => string.IsNullOrEmpty(markdown) ? [] : InText().Matches(markdown).Select(m => m.Groups[1].Value).ToHashSet();

    public static string ContentTypeOf(string name) => name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg";

    /// <summary>The name for this content, or null when it is neither a JPG nor a PNG.</summary>
    public static string? NameOf(ReadOnlySpan<byte> content)
    {
        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4E, 0x47], jpg = [0xFF, 0xD8, 0xFF];
        var extension = content.StartsWith(png) ? "png" : content.StartsWith(jpg) ? "jpg" : null;
        return extension is null ? null : $"{Convert.ToHexStringLower(SHA256.HashData(content))[..32]}.{extension}";
    }

    public bool Has(string name) => IsName(name) && File.Exists(PathOf(name));

    /// <summary>The picture, or null when this device doesn't have it.</summary>
    public async Task<byte[]?> ReadAsync(string name, CancellationToken ct = default)
    {
        if (!IsName(name)) return null;
        try
        {
            return await File.ReadAllBytesAsync(PathOf(name), ct);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Keeps the picture and returns its name.</summary>
    public async Task<string> SaveAsync(byte[] content, CancellationToken ct = default)
    {
        var name = NameOf(content) ?? throw new ArgumentException("Neither a JPG nor a PNG.", nameof(content));
        if (Has(name)) return name;
        Directory.CreateDirectory(folder);
        // Written beside and then renamed, so a half-written file never has a picture's name.
        var temporary = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, content, ct);
            File.Move(temporary, PathOf(name), overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        return name;
    }

    /// <summary>Removes files no text has used for a while.</summary>
    public void RemoveUnused(IReadOnlySet<string> used, DateTime utcNow)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (used.Contains(file.Name) || file.LastWriteTimeUtc > utcNow - KeepUnused) continue;
            try
            {
                file.Delete();
            }
            catch (IOException)
            {
                // In use right now; next time.
            }
        }
    }

    private string PathOf(string name) => Path.Combine(folder, name);

    [GeneratedRegex(@"\A[0-9a-f]{32}\.(?:jpg|png)\z")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"\bbilder/([0-9a-f]{32}\.(?:jpg|png))\b")]
    private static partial Regex InText();
}

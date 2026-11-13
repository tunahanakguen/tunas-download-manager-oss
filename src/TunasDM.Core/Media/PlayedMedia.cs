using TunasDM.Core.Browser;

namespace TunasDM.Core.Media;

/// <summary>
/// Dateien, die der Player im Browser direkt abgespielt hat (MP4, WebM …). Kennt yt-dlp eine Seite nicht oder
/// lehnt sie ab, lädt TUNAS diese Datei als gewöhnlichen Download – mit Cookies und Referer des Tabs.
/// </summary>
public static class PlayedMedia
{
    public const string CodePrefix = "file:";

    private static readonly Dictionary<string, string> MimeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["video/mp4"] = ".mp4", ["video/webm"] = ".webm", ["video/x-matroska"] = ".mkv", ["video/quicktime"] = ".mov",
        ["video/x-flv"] = ".flv", ["video/ogg"] = ".ogv", ["video/mp2t"] = ".ts", ["video/3gpp"] = ".3gp",
        ["audio/mpeg"] = ".mp3", ["audio/mp4"] = ".m4a", ["audio/aac"] = ".aac", ["audio/ogg"] = ".ogg",
        ["audio/webm"] = ".weba", ["audio/wav"] = ".wav", ["audio/flac"] = ".flac",
    };

    /// <summary>Nur http/https, jede Adresse einmal, größte zuerst (Vorschau-Clips sind meist klein).</summary>
    public static IReadOnlyList<PlayedFile> Usable(IEnumerable<PlayedFile>? files) =>
        (files ?? [])
            .Where(f => Uri.TryCreate(f.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            .DistinctBy(f => f.Url)
            .OrderByDescending(f => f.Size ?? 0)
            .ToList();

    /// <summary>Endung aus der Adresse, sonst aus dem Content-Type.</summary>
    public static string Extension(PlayedFile file)
    {
        string fromUrl = Uri.TryCreate(file.Url, UriKind.Absolute, out var uri) ? Path.GetExtension(uri.AbsolutePath) : "";
        if (fromUrl.Length is > 1 and <= 5 && MimeExtensions.ContainsValue(fromUrl.ToLowerInvariant()))
            return fromUrl.ToLowerInvariant();
        return file.Mime is { } mime && MimeExtensions.TryGetValue(mime, out var ext) ? ext
            : IsAudio(file) ? ".mp3" : ".mp4";
    }

    public static bool IsAudio(PlayedFile file) => file.Mime?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true;

    public static IReadOnlyList<MediaOption> Options(IReadOnlyList<PlayedFile> files)
    {
        string label = L.T("Datei aus dem Browser");
        return files.Select((f, i) => new MediaOption(CodePrefix + i,
            files.Count == 1 ? label : label + " " + (i + 1),
            Extension(f).TrimStart('.').ToUpperInvariant(),
            f.Size is > 0 ? f.Size : null,
            IsAudio(f))).ToList();
    }

    /// <summary>Gewählte Datei zu einem Options-Code („file:0“) oder null.</summary>
    public static PlayedFile? FromCode(IReadOnlyList<PlayedFile> files, string code) =>
        code.StartsWith(CodePrefix, StringComparison.Ordinal) && int.TryParse(code.AsSpan(CodePrefix.Length), out int i)
            && i >= 0 && i < files.Count ? files[i] : null;
}

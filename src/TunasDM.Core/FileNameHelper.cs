namespace TunasDM.Core;

public static class FileNameHelper
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Name aus Content-Disposition, sonst aus der (weitergeleiteten) URL.</summary>
    public static string FromResponse(HttpResponseMessage response, Uri requestUri)
    {
        var disposition = response.Content.Headers.ContentDisposition;
        string? name = disposition?.FileNameStar ?? disposition?.FileName;
        name = name?.Trim().Trim('"');

        if (string.IsNullOrWhiteSpace(name))
        {
            var uri = response.RequestMessage?.RequestUri ?? requestUri;
            name = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
        }

        return Sanitize(string.IsNullOrWhiteSpace(name) ? "download" : name);
    }

    /// <summary>
    /// Vorschlag für einen neuen Ordner: Titel der Seite, sonst ihr Server bzw. der Name der importierten Liste,
    /// sonst der Server des ersten Links.
    /// </summary>
    public static string SuggestFolder(string? title, string? source, Uri? firstLink)
    {
        string? name = title;
        if (string.IsNullOrWhiteSpace(name) && Uri.TryCreate(source, UriKind.Absolute, out var uri))
            name = uri.IsFile ? Path.GetFileNameWithoutExtension(uri.LocalPath) : Host(uri);
        if (string.IsNullOrWhiteSpace(name) && firstLink is not null)
            name = Host(firstLink);
        name = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        // Kurz halten: darin liegen noch Dateien mit eigenen langen Namen.
        return Sanitize(name.Length > 80 ? name[..80] : name);

        static string Host(Uri uri) => uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
    }

    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        string cleaned = new string(chars).Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0)
            cleaned = "download";

        string stem = Path.GetFileNameWithoutExtension(cleaned);
        string extension = Path.GetExtension(cleaned);
        if (ReservedNames.Contains(stem))
            stem += "_";
        if (stem.Length + extension.Length > 200)
            stem = stem[..Math.Max(1, 200 - extension.Length)];
        return stem + extension;
    }

    /// <summary>„name (1).ext“, wenn der Name schon belegt ist – auch durch einen laufenden Download.</summary>
    public static string MakeUnique(string directory, string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        string extension = Path.GetExtension(name);
        string candidate = name;
        for (int i = 1; IsTaken(Path.Combine(directory, candidate)); i++)
            candidate = $"{stem} ({i}){extension}";
        return candidate;
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Wie <see cref="MakeUnique"/>, belegt den Pfad aber sofort: starten zwei Downloads mit gleichem Namen zugleich,
    /// gibt es von beiden noch keine Datei. Mit <see cref="Release"/> wieder freigeben.
    /// </summary>
    public static string ReserveUnique(string directory, string name)
    {
        lock (Reserved)
        {
            string path = Path.Combine(directory, MakeUnique(directory, name));
            Reserved.Add(path);
            return path;
        }
    }

    public static void Release(string path)
    {
        lock (Reserved)
            Reserved.Remove(path);
    }

    private static bool IsReserved(string path)
    {
        lock (Reserved)
            return Reserved.Contains(path);
    }

    private static bool IsTaken(string path) =>
        IsReserved(path)
        || File.Exists(path)
        || File.Exists(DownloadStateStore.TempPathOf(path))
        || File.Exists(DownloadStateStore.StatePathOf(path));
}

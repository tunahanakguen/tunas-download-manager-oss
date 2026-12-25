using System.Text.Json;

namespace TunasDM.Core;

/// <summary>Teil-Datei <c>name.ext.tunasdm</c> und Stand <c>name.ext.tunasdm.json</c> liegen neben dem Ziel.</summary>
public static class DownloadStateStore
{
    public const string TempExtension = ".tunasdm";
    public const string StateExtension = ".tunasdm.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Ein neuer Download liest auf der Suche nach seinem Stand auch die der anderen im Ordner (<see cref="FindByUrl"/>).
    /// Lesen, Ersetzen und Löschen dürfen sich dabei nicht überschneiden: Windows verweigert sonst das Ersetzen/Löschen.
    /// </summary>
    private static readonly object FileLock = new();

    public static string TempPathOf(string filePath) => filePath + TempExtension;

    public static string StatePathOf(string filePath) => filePath + StateExtension;

    /// <summary>Atomar und bis auf die Platte geschrieben, damit auch ein Stromausfall nichts zerstört.</summary>
    public static void Save(string statePath, DownloadState state)
    {
        string temp = statePath + ".tmp";
        // Cookies stehen neben dem Download im Ordner: nur verschlüsselt ablegen.
        // Über eine Kopie, weil laufende Verbindungen state.Cookies gleichzeitig lesen.
        var node = JsonSerializer.SerializeToNode(state, Json)!;
        node[nameof(DownloadState.Cookies)] = Secrets.Protect(state.Cookies);
        node[nameof(DownloadState.Url)] = Secrets.ProtectUrl(state.Url); // FTP-Passwort in der Adresse
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                node.WriteTo(writer);
            stream.Flush(flushToDisk: true);
        }
        Retry(() => File.Move(temp, statePath, overwrite: true));
    }

    /// <summary>
    /// Stand eines fertigen Downloads entfernen. Hält ihn ein anderes Programm fest (Virenscanner), bleibt er liegen:
    /// die Datei selbst ist vollständig, das darf kein Fehler sein.
    /// </summary>
    public static void Delete(string statePath)
    {
        try
        {
            Retry(() => File.Delete(statePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Kurze Sperren anderer Programme (Virenscanner, Suchindex) abwarten.</summary>
    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                lock (FileLock)
                    action();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(20 * attempt);
            }
        }
    }

    public static DownloadState Load(string statePath)
    {
        byte[] json;
        lock (FileLock)
            json = File.ReadAllBytes(statePath);
        var state = JsonSerializer.Deserialize<DownloadState>(json, Json)
            ?? throw new DownloadException(L.F("Stand-Datei ist leer: {0}", statePath));
        state.Cookies = Secrets.Unprotect(state.Cookies);
        state.Url = Secrets.UnprotectUrl(state.Url);
        return state;
    }

    /// <summary>Sucht einen angefangenen Download derselben URL im Ordner.</summary>
    public static string? FindByUrl(string directory, Uri url)
    {
        if (!Directory.Exists(directory))
            return null;

        foreach (var file in Directory.EnumerateFiles(directory, "*" + StateExtension))
        {
            try
            {
                if (Load(file).Url == url.ToString())
                    return file;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DownloadException)
            {
                // Beschädigte oder fremde Datei: überspringen.
            }
        }
        return null;
    }
}

using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using TunasDM.Core.Management;
using Wpf.Ui.Controls;

namespace TunasDM.App.ViewModels;

/// <summary>
/// Eintrag der Seitenleiste: Zustände („Alle“, „Läuft“ …), darunter die Kategorien mit ihrer Farbe
/// und die Warteschlangen, jeweils unter einer Abschnittsüberschrift.
/// </summary>
public sealed partial class FilterViewModel : ObservableObject
{
    public FilterViewModel(string name, SymbolRegular symbol, Func<DownloadItem, bool> match)
    {
        Name = name;
        Symbol = symbol;
        Match = match;
    }

    public string Name { get; }
    public SymbolRegular Symbol { get; }
    public Func<DownloadItem, bool> Match { get; }

    /// <summary>Eindeutiger Pfad, z. B. „Kategorie/Video“, um die Auswahl nach Änderungen wiederzufinden.</summary>
    public string Path { get; init; } = "";

    /// <summary>Überschrift des Abschnitts in der Seitenleiste; leer = oberster Block ohne Überschrift.</summary>
    public string Section { get; init; } = "";

    /// <summary>Farbpunkt statt Symbol (Kategorien).</summary>
    public Brush? Dot { get; init; }

    public bool HasDot => Dot is not null;

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private bool _isSelected;

    public static SymbolRegular SymbolFor(string category) => category switch
    {
        "Video" => SymbolRegular.Video24,
        "Musik" => SymbolRegular.MusicNote224,
        "Dokumente" => SymbolRegular.Document24,
        "Programme" => SymbolRegular.Apps24,
        "Archive" => SymbolRegular.Archive24,
        "Bilder" => SymbolRegular.Image24,
        _ => SymbolRegular.Folder24,
    };
}

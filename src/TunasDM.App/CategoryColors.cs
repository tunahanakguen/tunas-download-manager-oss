using System.Windows.Media;

namespace TunasDM.App;

/// <summary>
/// Erkennungsfarbe je Kategorie (Kachel in der Liste, Punkt in der Seitenleiste), damit die Liste nicht
/// grau in grau ist. Fläche halbtransparent, Symbol im dunklen Design aufgehellt, im hellen abgedunkelt.
/// </summary>
public static class CategoryColors
{
    private static readonly Dictionary<string, Color> Base = new()
    {
        ["Video"] = Color.FromRgb(0x7F, 0x77, 0xDD),
        ["Musik"] = Color.FromRgb(0xD4, 0x53, 0x7E),
        ["Dokumente"] = Color.FromRgb(0x37, 0x8A, 0xDD),
        ["Programme"] = Color.FromRgb(0x1D, 0x9E, 0x75),
        ["Archive"] = Color.FromRgb(0xBA, 0x75, 0x17),
        ["Bilder"] = Color.FromRgb(0xD8, 0x5A, 0x30),
    };

    private static readonly Color Neutral = Color.FromRgb(0x88, 0x87, 0x80);
    private static readonly Dictionary<string, (Brush Tile, Brush Symbol, Brush Dot)> Cache = new();

    public static Color For(string category) => Base.GetValueOrDefault(category, Neutral);

    /// <summary>Fläche der Kachel.</summary>
    public static Brush Tile(string category) => Get(category).Tile;

    /// <summary>Symbol auf der Kachel.</summary>
    public static Brush Symbol(string category) => Get(category).Symbol;

    /// <summary>Kräftiger Punkt in der Seitenleiste.</summary>
    public static Brush Dot(string category) => Get(category).Dot;

    private static (Brush Tile, Brush Symbol, Brush Dot) Get(string category)
    {
        // Eigene Kategorien ohne Farbe bleiben neutral; das Design steht ab dem Start fest.
        if (Cache.TryGetValue(category, out var brushes))
            return brushes;
        var c = For(category);
        brushes = (
            Frozen(Color.FromArgb(Theme.IsLight ? (byte)0x24 : (byte)0x38, c.R, c.G, c.B)),
            Frozen(Theme.IsLight ? Mix(c, Colors.Black, 0.35) : Mix(c, Colors.White, 0.45)),
            Frozen(c));
        Cache[category] = brushes;
        return brushes;
    }

    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * amount), (byte)(a.G + (b.G - a.G) * amount), (byte)(a.B + (b.B - a.B) * amount));

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

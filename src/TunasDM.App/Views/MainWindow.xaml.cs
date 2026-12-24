using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using TunasDM.App.ViewModels;
using Wpf.Ui.Controls;

namespace TunasDM.App.Views;

public partial class MainWindow : FluentWindow
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext;

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnNavSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is FilterViewModel filter && filter != ViewModel.SelectedFilter)
            ViewModel.SelectFilter(filter);
    }

    /// <summary>Enter im Suchfeld: steht dort ein Link, wird er geladen (wie „Neu“).</summary>
    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel.SearchIsLink)
        {
            ViewModel.AddUrlCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ViewModel.SearchText = "";
            e.Handled = true;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SetSelection(List.SelectedItems.Cast<DownloadItemViewModel>().ToList());

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindParent<System.Windows.Controls.ListViewItem>()?.DataContext is DownloadItemViewModel row)
            ViewModel.Activate(row);
    }

    /// <summary>„…“ an der Zeile: Zeile auswählen und das Kontextmenü am Knopf öffnen.</summary>
    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DownloadItemViewModel row } button)
        {
            List.SelectedItem = row;
            RowMenu.PlacementTarget = button;
            RowMenu.Placement = PlacementMode.Bottom;
            RowMenu.IsOpen = true;
        }
    }

    /// <summary>„Liste“: Menü mit Importieren/Exportieren unter dem Knopf aufklappen.</summary>
    private void OnListMenu(object sender, RoutedEventArgs e)
    {
        var button = (FrameworkElement)sender;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        button.ContextMenu.DataContext = DataContext;
        button.ContextMenu.IsOpen = true;
    }

    /// <summary>Besen: Menü mit allem, was sich entfernen lässt.</summary>
    private void OnCleanUpMenu(object sender, RoutedEventArgs e) =>
        ShowChoices(ViewModel.CleanUpChoices(), (UIElement)sender, PlacementMode.Bottom);

    /// <summary>Rechtsklick in der Seitenleiste: diesen Eintrag leeren, eigene Warteschlangen auch löschen.</summary>
    private void OnNavMenu(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindParent<ListBoxItem>() is { DataContext: FilterViewModel filter } entry)
        {
            ShowChoices(ViewModel.CleanUpChoices(filter), entry, PlacementMode.MousePoint);
            e.Handled = true;
        }
    }

    private static void ShowChoices(IEnumerable<CleanUpChoice?> choices, UIElement target, PlacementMode placement)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = placement };
        foreach (var choice in choices)
            menu.Items.Add(choice is null ? new Separator() : MenuItemFor(choice, menu));
        menu.IsOpen = true;
    }

    private static System.Windows.Controls.MenuItem MenuItemFor(CleanUpChoice choice, ContextMenu menu)
    {
        var item = new System.Windows.Controls.MenuItem
        {
            // Als TextBlock, damit ein „_“ im Namen einer Warteschlange nicht als Tastenkürzel verschwindet.
            Header = new System.Windows.Controls.TextBlock { Text = choice.Count is { } count ? $"{choice.Title} ({count})" : choice.Title },
            Icon = new SymbolIcon { Symbol = choice.Symbol },
            IsEnabled = choice.Run is not null || choice.Children.Count > 0,
        };
        foreach (var child in choice.Children)
            item.Items.Add(MenuItemFor(child, menu));
        if (choice.Run is { } run)
        {
            item.Click += async (_, _) =>
            {
                menu.IsOpen = false; // sonst läge das Menü über der Rückfrage
                await run();
            };
        }
        return item;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedUrl(e.Data) is not null || DroppedList(e.Data) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Link aus dem Browser hierher ziehen = Download hinzufügen; eine Link-Liste (.txt, .ef2, .html) = importieren.</summary>
    private void OnDrop(object sender, DragEventArgs e)
    {
        if (DroppedList(e.Data) is { } list)
            ViewModel.ImportFromDrop(list);
        else if (DroppedUrl(e.Data) is { } url)
            ViewModel.AddUrlFromDrop(url);
    }

    private static string? DroppedList(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files
        && Path.GetExtension(files[0]).ToLowerInvariant() is ".txt" or ".ef2" or ".htm" or ".html"
            ? files[0]
            : null;

    private static string? DroppedUrl(IDataObject data)
    {
        string? text = data.GetDataPresent("UniformResourceLocatorW") ? ReadUrlFormat(data, "UniformResourceLocatorW", System.Text.Encoding.Unicode)
            : data.GetDataPresent(DataFormats.UnicodeText) ? data.GetData(DataFormats.UnicodeText) as string
            : null;
        text = text?.Trim().Split('\n')[0].Trim();
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && TunasDM.Core.DownloadSchemes.IsSupported(uri) ? uri.ToString() : null;
    }

    private static string? ReadUrlFormat(IDataObject data, string format, System.Text.Encoding encoding) =>
        data.GetData(format) is MemoryStream stream ? encoding.GetString(stream.ToArray()).TrimEnd('\0') : null;
}

internal static class VisualTreeExtensions
{
    public static T? FindParent<T>(this DependencyObject child) where T : DependencyObject
    {
        for (var current = child; current is not null; current = System.Windows.Media.VisualTreeHelper.GetParent(current))
        {
            if (current is T match)
                return match;
            if (current is not System.Windows.Media.Visual)
                return null;
        }
        return null;
    }
}

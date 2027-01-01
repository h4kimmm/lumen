using Lumen.App.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace Lumen.App;

/// <summary>Il campo di ricerca nella barra del titolo.</summary>
public sealed partial class MainWindow
{
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(180);
    private int _typed;

    private void PrepareSearch()
    {
        AutomationProperties.SetName(SearchBox, Texts.Get("SearchName"));
        ToolTipService.SetToolTip(SearchBox, Texts.Get("SearchHint"));
        // La barra del titolo serve a spostare la finestra e si prende i clic: il campo va escluso.
        SearchBox.SizeChanged += (_, _) => LetClicksThrough();
        Root.SizeChanged += (_, _) => LetClicksThrough();
        Root.Loaded += (_, _) => { LetClicksThrough(); Root.XamlRoot.Changed += (_, _) => LetClicksThrough(); };

        var shortcut = new KeyboardAccelerator { Key = VirtualKey.K, Modifiers = VirtualKeyModifiers.Control };
        shortcut.Invoked += (_, e) => { e.Handled = true; SearchBox.Focus(FocusState.Keyboard); };
        Root.KeyboardAccelerators.Add(shortcut);
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        SearchBox.GotFocus += (_, _) => _library?.Analysis.GetReady();
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || SearchBox.Text.Length == 0) return;
            e.Handled = true;
            SearchBox.Text = "";
        };
    }

    private void LetClicksThrough()
    {
        // Chiudendo la finestra con una foto aperta, l'ultimo avviso arriva quando la barra del titolo non c'è più.
        if (_closed || Root.XamlRoot is not { } root) return;
        var scale = root.RasterizationScale;
        var elements = Editor.IsOpen ? Editor.TitleBarButtons : Compare.IsOpen ? Compare.TitleBarButtons : Viewer.IsOpen ? Viewer.TitleBarButtons : new FrameworkElement[] { SearchBox };
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, elements.Where(e => e.ActualWidth > 0).Select(e =>
        {
            var box = e.TransformToVisual(null).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            return new RectInt32((int)(box.X * scale), (int)(box.Y * scale), (int)(box.Width * scale), (int)(box.Height * scale));
        }).ToArray());
    }

    private async void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // Si cerca quando chi scrive fa una pausa, non a ogni lettera.
        var mine = ++_typed;
        await Task.Delay(TypingPause);
        var text = SearchBox.Text.Trim();
        if (mine != _typed || text == _search) return;
        _search = text;
        Sidebar.SetActive(text.Length > 0 ? null : _destination);
        Gallery.ScrollTo(0);
        Refresh(photosOnly: true);
    }
}

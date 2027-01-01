using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Vision;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Lumen.App;

/// <summary>Griglia o elenco, filtri e ordine.</summary>
public sealed partial class MainWindow
{
    private IReadOnlyList<AlbumRule> _also = Array.Empty<AlbumRule>();

    private bool ByDate => _settings.Sort is PhotoSort.Newest or PhotoSort.Oldest;

    /// <summary>I giorni non hanno senso quando le foto sono in ordine di somiglianza.</summary>
    private bool InDays => ByDate && _found is not { IsRanked: true };

    private bool _showingView;

    private void OnViewChecked(object sender, RoutedEventArgs e)
    {
        if (_showingView) return;
        _settings.List = ReferenceEquals(sender, ListButton);
        _settings.Save();
        ShowView();
    }

    // Un clic sulla vista già in uso la lascia com'è.
    private void OnViewUnchecked(object sender, RoutedEventArgs e) { if (!_showingView) ShowView(); }

    private void ShowView()
    {
        _showingView = true;
        GridButton.IsChecked = !_settings.List;
        ListButton.IsChecked = _settings.List;
        _showingView = false;
        SizeChoice.Visibility = _settings.List ? Visibility.Collapsed : Visibility.Visible;
        Gallery.SetList(_settings.List);
    }

    private void OnSort(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var sort in Enum.GetValues<PhotoSort>())
            menu.Items.Add(Option("Sort" + sort, "sort", _settings.Sort == sort, () =>
            {
                _settings.Sort = sort;
                _settings.Save();
                ShowFilterAndSort();
                Gallery.ScrollTo(0);
                Refresh();
            }));
        menu.ShowAt(SortButton);
    }

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (_library is null) return;
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var favorite = new ToggleMenuFlyoutItem { Text = Texts.Get("OnlyFavorites"), IsChecked = Value(RuleKind.Favorite) is not null };
        favorite.Click += (_, _) => Choose(RuleKind.Favorite, favorite.IsChecked ? "" : null);
        menu.Items.Add(favorite);
        AddGroup(RuleKind.Shape, new[] { (Texts.Get("Landscape"), "landscape"), (Texts.Get("Portrait"), "portrait"), (Texts.Get("Square"), "square") });
        AddGroup(RuleKind.Format, new[] { ("JPEG", "jpeg"), ("PNG", "png"), ("WebP", "webp"), ("HEIC", "heic"), ("RAW", "raw"), (Texts.Get("Video"), "video") });
        AddGroup(RuleKind.Tag, _library.Data.Tags().Select(t => (t.Name, t.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray());
        if (_library.Analysis.IsAvailable) AddGroup(RuleKind.Color, Enum.GetNames<NamedColor>().Select(c => (Texts.Get("Color" + c), c)).ToArray());
        menu.Items.Add(new MenuFlyoutSeparator());
        var clear = new MenuFlyoutItem { Text = Texts.Get("ClearFilters"), IsEnabled = _also.Count > 0 };
        clear.Click += (_, _) => { SetFilter(Array.Empty<AlbumRule>()); Refresh(); };
        menu.Items.Add(clear);
        menu.ShowAt(FilterButton);

        string? Value(RuleKind kind) => _also.FirstOrDefault(r => r.Kind == kind)?.Value;

        void AddGroup(RuleKind kind, (string Text, string Value)[] choices)
        {
            if (choices.Length == 0) return;
            var group = new MenuFlyoutSubItem { Text = Texts.Get("Rule" + kind) };
            var current = Value(kind);
            group.Items.Add(Option("AnyValue", kind.ToString(), current is null, () => Choose(kind, null)));
            foreach (var (text, value) in choices)
            {
                var item = Option(null, kind.ToString(), current == value, () => Choose(kind, value));
                item.Text = text;
                if (kind == RuleKind.Color) item.Icon = Swatch(Enum.Parse<NamedColor>(value));
                group.Items.Add(item);
            }
            menu.Items.Add(group);
        }

        void Choose(RuleKind kind, string? value)
        {
            var rules = _also.Where(r => r.Kind != kind).ToList();
            if (value is not null) rules.Add(new AlbumRule(kind, value));
            SetFilter(rules);
            Gallery.ScrollTo(0);
            Refresh();
        }
    }

    private static RadioMenuFlyoutItem Option(string? text, string group, bool chosen, Action action)
    {
        var item = new RadioMenuFlyoutItem { GroupName = group, IsChecked = chosen };
        if (text is not null) item.Text = Texts.Get(text);
        item.Click += (_, _) => action();
        return item;
    }

    private void SetFilter(IReadOnlyList<AlbumRule> rules)
    {
        _also = rules;
        ShowFilterAndSort();
    }

    private void ShowFilterAndSort()
    {
        FilterIcon.Style = (Style)Application.Current.Resources[_also.Count > 0 ? "ActiveSidebarIcon" : "SidebarIcon"];
        Name(FilterButton, _also.Count > 0 ? Texts.Get("FilterOn") : Texts.Get("Filter"));
        Name(SortButton, Texts.Format("SortBy", Texts.Get("Sort" + _settings.Sort)));

        static void Name(Button button, string text)
        {
            AutomationProperties.SetName(button, text);
            ToolTipService.SetToolTip(button, text);
        }
    }
}

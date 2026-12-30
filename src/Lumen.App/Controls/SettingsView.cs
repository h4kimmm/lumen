using System.Reflection;
using Lumen.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>Le impostazioni: aspetto, dati e informazioni su LUMEN.</summary>
public sealed partial class SettingsView : UserControl
{
    private static readonly ElementTheme[] Themes = [ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark];
    private readonly StackPanel _page = new() { MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left, Spacing = 32, Padding = new Thickness(0, 6, 0, 32) };
    private readonly RadioButtons _theme = new();
    private Settings? _settings;

    public event Action? ThemeChanged;

    public SettingsView()
    {
        IsTabStop = false;
        Content = new ScrollViewer { Content = _page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(this, Texts.Get("Settings"));

        foreach (var text in new[] { "ThemeSystem", "ThemeLight", "ThemeDark" }) _theme.Items.Add(Texts.Get(text));
        AutomationProperties.SetName(_theme, Texts.Get("Theme"));
        _theme.SelectionChanged += (_, _) =>
        {
            if (_settings is null || _theme.SelectedIndex < 0 || _settings.Theme == Themes[_theme.SelectedIndex]) return;
            _settings.Theme = Themes[_theme.SelectedIndex];
            _settings.Save();
            ThemeChanged?.Invoke();
        };
        Section("Theme", _theme);

        var open = new Button { Content = Texts.Get("OpenDataFolder") };
        open.Click += (_, _) => Explorer.Open(AppPaths.Root);
        Section("Data", Text("DataBody"), open);

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        Section("About", new TextBlock { Text = Texts.Format("Version", version), Style = Styled("BodyText"), IsTextSelectionEnabled = true }, Text("AboutBody"),
            new HyperlinkButton { Content = Texts.Get("SourceCode"), NavigateUri = new Uri("https://github.com/h4kimmm/lumen"), Padding = new Thickness(0, 4, 0, 4) });
    }

    public void Show(Settings settings)
    {
        _settings = settings;
        _theme.SelectedIndex = Array.IndexOf(Themes, settings.Theme);
    }

    private void Section(string title, params UIElement[] content)
    {
        var section = new StackPanel { Spacing = 10 };
        var heading = new TextBlock { Text = Texts.Get(title), Style = Styled("DayText"), FontSize = 16 };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        section.Children.Add(heading);
        foreach (var element in content) section.Children.Add(element);
        _page.Children.Add(section);
    }

    private static TextBlock Text(string key) => new() { Text = Texts.Get(key), Style = Styled("QuietText"), FontSize = 14, TextWrapping = TextWrapping.Wrap };
    private static Style Styled(string key) => (Style)Application.Current.Resources[key];
}

using Lumen.App.Services;
using Lumen.Core.Exporting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>Formato, qualità, dimensione e cartella per una o più foto. Alla fine dice dove sono.</summary>
public sealed class ExportDialog
{
    private static readonly int?[] Sizes = [null, 3840, 2560, 1920, 1280];

    private readonly ContentDialog _dialog;
    private readonly IReadOnlyList<ExportItem> _items;
    private readonly Settings _settings;
    private readonly TextBox _name;
    private readonly RadioButton[] _formats;
    private readonly Slider _quality = new() { Minimum = 40, Maximum = 100, StepFrequency = 5, SmallChange = 5, IsThumbToolTipEnabled = false };
    private readonly TextBlock _qualityValue = new() { Style = Styled("QuietText"), HorizontalAlignment = HorizontalAlignment.Right };
    private readonly StackPanel _qualityRow, _choices = new() { Spacing = 18, Width = 420 };
    private readonly ComboBox _size = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _details = new() { Content = Texts.Get("ExportDetails") };
    private readonly Button _folder = new() { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
    private readonly ProgressBar _bar = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { Style = Styled("QuietText"), TextWrapping = TextWrapping.Wrap, MinHeight = 18 };
    private CancellationTokenSource? _running;
    private ExportOutcome? _outcome;

    private static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "LUMEN");

    public ExportDialog(XamlRoot root, Settings settings, IReadOnlyList<ExportItem> items, Func<Task<string?>> pickFolder)
    {
        (_items, _settings) = (items, settings);
        if (settings.ExportFolder is not { Length: > 0 } || !Directory.Exists(settings.ExportFolder)) settings.ExportFolder = DefaultFolder;
        _dialog = new ContentDialog
        {
            XamlRoot = root, CloseButtonText = Texts.Get("Cancel"), DefaultButton = ContentDialogButton.Primary,
            Title = items.Count == 1 ? Texts.Get("ExportOne") : Texts.Format("ExportMany", Texts.Number(items.Count)), PrimaryButtonText = Texts.Get("Export"),
        };
        _dialog.PrimaryButtonClick += (_, e) =>
        {
            if (_outcome is null) { e.Cancel = true; Export(); }
            else if (_outcome.Created.Count > 0) Explorer.Select(_outcome.Created[0]);
        };
        // Annullare ferma dopo la foto in corso: la finestra si chiude quando è davvero ferma.
        _dialog.CloseButtonClick += (_, e) => { if (_running is { } running) { e.Cancel = true; running.Cancel(); } };
        _dialog.Closing += (_, e) => { if (_running is not null) e.Cancel = true; };

        _name = new TextBox { Text = items[0].Name, MaxLength = 150, Header = Texts.Get("InfoName") };
        _name.TextChanged += (_, _) => Check();
        if (items.Count == 1) _choices.Children.Add(_name);

        var formats = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(), new(), new(), new() } };
        _formats = Enum.GetValues<ExportFormat>().Select((format, i) =>
        {
            var button = new RadioButton { Style = Styled("ChoiceButton"), GroupName = "formato", Content = format is ExportFormat.WebP ? "WebP" : format.ToString().ToUpperInvariant() };
            button.Checked += (_, _) => ShowFormat(format);
            Grid.SetColumn(button, i);
            formats.Children.Add(button);
            return button;
        }).ToArray();
        _choices.Children.Add(Labelled("InfoFormat", formats));

        AutomationProperties.SetName(_quality, Texts.Get("Quality"));
        _quality.ValueChanged += (_, e) => _qualityValue.Text = Texts.Number((int)e.NewValue);
        _quality.Value = Math.Clamp(settings.ExportQuality, 40, 100);
        _qualityValue.Text = Texts.Number((int)_quality.Value);
        _qualityRow = new StackPanel { Children = { new Grid { Children = { new TextBlock { Text = Texts.Get("Quality") }, _qualityValue } }, _quality } };
        _choices.Children.Add(_qualityRow);

        foreach (var size in Sizes) _size.Items.Add(size is { } side ? Texts.Format("LongSide", Texts.Number(side)) : Texts.Get("OriginalSize"));
        _size.SelectedIndex = Math.Max(0, Array.IndexOf(Sizes, settings.ExportSize));
        AutomationProperties.SetName(_size, Texts.Get("InfoSize"));
        _choices.Children.Add(Labelled("InfoSize", _size));
        _details.IsChecked = settings.ExportDetails;
        _choices.Children.Add(_details);

        ShowFolder();
        _folder.Click += async (_, _) =>
        {
            try
            {
                if (await pickFolder() is not { } picked) return;
                settings.ExportFolder = picked;
                ShowFolder();
            }
            catch (Exception e) { Log.Write(e); }
        };
        _choices.Children.Add(Labelled("InFolder", _folder));

        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _dialog.Content = new ScrollViewer { Content = new StackPanel { Spacing = 12, Children = { _choices, _bar, _status } } };
        _formats[(int)settings.ExportFormat].IsChecked = true;
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    private static StackPanel Labelled(string key, UIElement control) => new() { Spacing = 6, Children = { new TextBlock { Text = Texts.Get(key) }, control } };

    public async Task ShowAsync() => await _dialog.ShowAsync();

    private ExportFormat Format => (ExportFormat)Array.FindIndex(_formats, f => f.IsChecked == true);

    private void ShowFormat(ExportFormat format) => _qualityRow.Visibility = PhotoExporter.HasQuality(format) ? Visibility.Visible : Visibility.Collapsed;

    private void ShowFolder()
    {
        _folder.Content = new TextBlock { Text = _settings.ExportFolder, TextTrimming = TextTrimming.CharacterEllipsis };
        AutomationProperties.SetName(_folder, Texts.Format("ExportTarget", _settings.ExportFolder!));
        ToolTipService.SetToolTip(_folder, _settings.ExportFolder);
    }

    private void Check() => _dialog.IsPrimaryButtonEnabled = _running is null && (_items.Count > 1 || PhotoExporter.SafeName(_name.Text) is not null);

    private async void Export()
    {
        var items = _items.Count == 1 ? new[] { _items[0] with { Name = PhotoExporter.SafeName(_name.Text)! } } : _items;
        var options = new ExportOptions(Format, (int)_quality.Value, Sizes[_size.SelectedIndex], _details.IsChecked == true, _settings.ExportFolder!);
        (_settings.ExportFormat, _settings.ExportQuality, _settings.ExportSize, _settings.ExportDetails) = (options.Format, options.Quality, options.MaxSide, options.Details);
        _settings.Save();
        _running = new();
        foreach (var control in _choices.Children) if (control is Control c) c.IsEnabled = false;
        _choices.IsHitTestVisible = false;
        _choices.Opacity = 0.5;
        Check();
        _bar.Maximum = items.Count;
        _bar.IsIndeterminate = items.Count == 1;
        _bar.Visibility = Visibility.Visible;
        _status.Text = Texts.Format("ExportProgress", Texts.Number(0), Texts.Number(items.Count));
        var progress = new Progress<int>(done =>
        {
            if (_running is null) return;
            _bar.Value = done;
            _status.Text = Texts.Format("ExportProgress", Texts.Number(done), Texts.Number(items.Count));
        });
        try { _outcome = await Task.Run(() => PhotoExport.RunAsync(items, options, progress, _running.Token)); }
        catch (Exception e)
        {
            Log.Write(e);
            _outcome = new(Array.Empty<string>(), items.Select(i => i.Name).ToList());
        }
        _running = null;
        ShowOutcome(options.Folder);
    }

    private void ShowOutcome(string folder)
    {
        var (created, failed) = (_outcome!.Created, _outcome.Failed);
        _choices.Visibility = _bar.Visibility = Visibility.Collapsed;
        _dialog.Title = created.Count == 0 ? Texts.Get("NotExported") : created.Count == 1 ? Texts.Get("ExportedOne") : Texts.Format("ExportedMany", Texts.Number(created.Count));
        var lines = new List<string>();
        if (created.Count > 0) lines.Add(created.Count == 1 ? created[0] : folder);
        if (failed.Count > 0) lines.Add(Texts.Format("ExportFailed", string.Join(", ", failed.Take(5)) + (failed.Count > 5 ? "…" : "")));
        _status.Text = string.Join("\n\n", lines);
        _status.IsTextSelectionEnabled = true;
        _status.Width = 420;
        _dialog.PrimaryButtonText = created.Count > 0 ? Texts.Get("ShowInExplorer") : "";
        _dialog.IsPrimaryButtonEnabled = true;
        _dialog.CloseButtonText = Texts.Get("Close");
        _dialog.DefaultButton = ContentDialogButton.Close;
    }
}

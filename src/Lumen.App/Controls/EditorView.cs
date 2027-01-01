using System.Globalization;
using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Editing;
using Lumen.Core.Exporting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace Lumen.App.Controls;

/// <summary>Ritocca una foto. L'originale resta com'è: si salva solo l'elenco delle regolazioni.</summary>
public sealed partial class EditorView : UserControl
{
    private const double CaptionButtons = 150, PanelWidth = 300, Around = 24;
    private enum Tab { Adjust, Filters, Crop }
    private sealed record Step(Slider Slider, TextBlock Value, Func<PhotoEdit, double> Get);

    private readonly Grid _bar = new() { Height = 56, Padding = new Thickness(10, 0, CaptionButtons, 0), ColumnDefinitions = { new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } } };
    private readonly Canvas _stage = new() { Margin = new Thickness(Around) };
    private readonly Grid _box = new();
    private readonly Image _image = new() { Stretch = Stretch.Fill, RenderTransformOrigin = new(0.5, 0.5) };
    private readonly CompositeTransform _tilt = new();
    private readonly CropFrame _frame = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _name = new() { Style = Styled("QuietText"), FontSize = 12, MaxWidth = 180 };
    private readonly TextBlock _message = new() { Style = Styled("QuietText"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressRing _ring = new() { Width = 24, Height = 24, IsActive = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back, _undo, _redo, _reset, _export, _save;
    private readonly ToggleButton _original = new() { Content = Texts.Get("Original"), Style = Styled("QuietToggle") };
    private readonly RadioButton[] _tabs;
    private readonly StackPanel[] _pages;
    private readonly List<Step> _steps = [];
    private readonly RadioButton[] _looks, _ratios;
    private readonly Slider _strength;

    private PhotoItem? _photo;
    private PhotoPixels.Loaded? _loaded;
    private EditHistory _history = new(new(PhotoEdit.None, 0));
    private double? _ratio;
    private Tab _tab;
    private bool _syncing, _dirty, _drawing;
    private WriteableBitmap? _bitmap;
    private CancellationTokenSource _loading = new();
    // Ciò che è a schermo ora: cambia solo quando arrivano i pixel nuovi.
    private bool _showsCrop;
    private double _barWidth;

    public event Action? CloseRequested, SaveRequested, ExportRequested, TitleBarChanged;

    public bool IsOpen => Visibility == Visibility.Visible;
    public bool IsChanged => _history.IsChanged;
    public PhotoItem? Photo => _photo;
    public EditState State => _history.Now;
    /// <summary>Le misure della foto prima dei ritocchi, o null se non è ancora stata letta.</summary>
    public (int Width, int Height)? FullSize => _loaded is { } l ? (l.Width, l.Height) : null;
    public IEnumerable<FrameworkElement> TitleBarButtons => new FrameworkElement[] { _back, _undo, _redo, _original, _reset, _export, _save };

    public EditorView()
    {
        Visibility = Visibility.Collapsed;
        RequestedTheme = ElementTheme.Dark;
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        TabFocusNavigation = KeyboardNavigationMode.Cycle;
        AutomationProperties.SetName(this, Texts.Get("Editor"));

        _back = Tool("\uE72B", "BackToPhoto", () => CloseRequested?.Invoke());
        _undo = Tool("\uE7A7", "Undo", () => { _history.Undo(); FreeRatio(); Changed(); });
        _redo = Tool("\uE7A6", "Redo", () => { _history.Redo(); FreeRatio(); Changed(); });
        _reset = new Button { Content = Texts.Get("Reset"), Style = Styled("QuietButton") };
        _reset.Click += (_, _) => { FreeRatio(); Apply(new(PhotoEdit.None, 0)); };
        _original.Click += (_, _) => Draw();
        _export = new Button { Content = Texts.Get("Export"), Height = 40, Padding = new Thickness(16, 0, 16, 0), CornerRadius = new CornerRadius(9) };
        _export.Click += (_, _) => ExportRequested?.Invoke();
        _save = new Button { Content = Texts.Get("Save"), Height = 40, Padding = new Thickness(20, 0, 20, 0), CornerRadius = new CornerRadius(9), Style = Styled("AccentButtonStyle"), Margin = new Thickness(6, 0, 12, 0) };
        _save.Click += (_, _) => SaveRequested?.Invoke();
        ToolTipService.SetToolTip(_save, Texts.Get("SaveHint"));

        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 14, 0) };
        title.Children.Add(new TextBlock { Text = Texts.Get("Edit"), Style = Styled("DayText"), FontSize = 14 });
        if (!TextScale.IsLarge) title.Children.Add(_name);
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var element in new UIElement[] { _undo, _redo, _original, _reset }) left.Children.Add(element);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_export); right.Children.Add(_save);
        Grid.SetColumn(title, 1); Grid.SetColumn(left, 2); Grid.SetColumn(right, 4);
        foreach (var element in new FrameworkElement[] { _back, title, left, right }) _bar.Children.Add(element);

        _image.RenderTransform = _tilt;
        // Il ritaglio della foto sta qui, quello della maniglia no: gli angoli del riquadro sporgono di poco.
        var clipped = new Grid { Children = { _image } };
        clipped.SizeChanged += (_, e) => clipped.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        _box.Children.Add(clipped);
        _box.Children.Add(_frame);
        _stage.Children.Add(_box);
        _stage.SizeChanged += (_, _) => Arrange();
        AutomationProperties.SetName(_image, Texts.Get("EditedPhoto"));

        _frame.Changed += crop => Apply(_history.Now with { Edit = _history.Now.Edit with { Crop = crop.Turn(-_history.Now.Rotation) } }, "crop");
        _frame.Settled += () => _history.Pause();

        var light = Section("Light", Row("Brightness", e => e.Brightness, (e, v) => e with { Brightness = (int)v }), Row("ExposureSetting", e => e.Exposure, (e, v) => e with { Exposure = (int)v }),
            Row("Contrast", e => e.Contrast, (e, v) => e with { Contrast = (int)v }), Row("Shadows", e => e.Shadows, (e, v) => e with { Shadows = (int)v }), Row("Highlights", e => e.Highlights, (e, v) => e with { Highlights = (int)v }));
        var color = Section("Color", Row("Saturation", e => e.Saturation, (e, v) => e with { Saturation = (int)v }), Row("Temperature", e => e.Temperature, (e, v) => e with { Temperature = (int)v }), Row("Tint", e => e.Tint, (e, v) => e with { Tint = (int)v }));

        var looks = new Grid { ColumnSpacing = 12, RowSpacing = 14, ColumnDefinitions = { new(), new() } };
        _looks = Enum.GetValues<PhotoFilterLook>().Select((look, i) =>
        {
            var tile = new RadioButton { Style = Styled("LookTile"), GroupName = "filtro", Content = Texts.Get("Look" + look), Tag = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            tile.Checked += (_, _) => { if (!_syncing) Apply(_history.Now with { Edit = _history.Now.Edit with { Filter = look } }); };
            if (i % 2 == 0) looks.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetColumn(tile, i % 2); Grid.SetRow(tile, i / 2);
            looks.Children.Add(tile);
            return tile;
        }).ToArray();
        var strength = Row("Strength", e => e.Strength, (e, v) => e with { Strength = (int)v }, 0, 100, resetTo: 100);
        _strength = _steps[^1].Slider;

        var ratios = new Grid { ColumnSpacing = 8, RowSpacing = 8, ColumnDefinitions = { new(), new(), new() }, RowDefinitions = { new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto } } };
        _ratios = new (string Name, double Value)[] { (Texts.Get("FreeRatio"), 0), (Texts.Get("Original"), -1), ("1:1", 1), ("4:3", 4 / 3.0), ("3:2", 1.5), ("16:9", 16 / 9.0) }.Select((ratio, i) =>
        {
            var button = new RadioButton { Style = Styled("ChoiceButton"), GroupName = "proporzioni", Content = ratio.Name };
            button.Checked += (_, _) => { if (!_syncing) ChooseRatio(ratio.Value); };
            Grid.SetColumn(button, i % 3); Grid.SetRow(button, i / 3);
            ratios.Children.Add(button);
            return button;
        }).ToArray();
        var turn = new Button { Style = Styled("FilledButton"), HorizontalAlignment = HorizontalAlignment.Stretch, Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = "\uE7AD", FontSize = 15 }, new TextBlock { Text = Texts.Get("Rotate") } } } };
        AutomationProperties.SetName(turn, Texts.Get("Rotate"));
        turn.Click += (_, _) =>
        {
            if (_ratio is { } r) _ratio = 1 / r;
            Apply(_history.Now with { Rotation = (_history.Now.Rotation + 90) % 360 });
        };

        _pages = [Page(light, color), Page(looks, strength), Page(Section("Proportions", ratios), Section("Orientation", turn, Row("Straighten", e => e.Straighten, (e, v) => e with { Straighten = Math.Round(v * 2) / 2 }, -PhotoEdit.MaxStraighten, PhotoEdit.MaxStraighten, 0.5)))];
        var tabs = new Grid { ColumnDefinitions = { new(), new(), new() } };
        _tabs = new[] { "TabAdjust", "TabFilters", "TabCrop" }.Select((key, i) =>
        {
            var tab = new RadioButton { Style = Styled("SegmentButton"), GroupName = "scheda", Content = Texts.Get(key) };
            tab.Checked += (_, _) => Show((Tab)i);
            Grid.SetColumn(tab, i);
            tabs.Children.Add(tab);
            return tab;
        }).ToArray();

        var tools = new StackPanel { Spacing = 24, Padding = new Thickness(20) };
        tools.Children.Add(new Border { Style = Styled("SegmentTrack"), Child = tabs });
        foreach (var page in _pages) tools.Children.Add(page);
        var panel = new Border { Style = Styled("InspectorPanel"), Width = PanelWidth, Child = new ScrollViewer { Content = tools, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        AutomationProperties.SetName(panel, Texts.Get("Tools"));
        var body = new Grid { Children = { _stage, _ring, _message } };
        Grid.SetRow(body, 1); Grid.SetRow(panel, 1); Grid.SetColumn(panel, 1); Grid.SetColumnSpan(_bar, 2);
        Content = new Grid
        {
            Style = Styled("ViewerSurface"),
            RowDefinitions = { new() { Height = GridLength.Auto }, new() },
            ColumnDefinitions = { new(), new() { Width = GridLength.Auto } },
            Children = { body, panel, _bar },
        };
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: false);
        _bar.LayoutUpdated += (_, _) => { if (IsOpen && _bar.ActualWidth != _barWidth) { _barWidth = _bar.ActualWidth; TitleBarChanged?.Invoke(); } };
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];

    private static Button Tool(string glyph, string key, Action action)
    {
        var button = new Button { Style = Styled("SidebarButton"), VerticalAlignment = VerticalAlignment.Center, Width = 44, Height = 44, Content = new FontIcon { Glyph = glyph, FontSize = 16 } };
        AutomationProperties.SetName(button, Texts.Get(key));
        ToolTipService.SetToolTip(button, Texts.Get(key));
        button.Click += (_, _) => action();
        return button;
    }

    private static StackPanel Page(params UIElement[] parts)
    {
        var page = new StackPanel { Spacing = 24, Visibility = Visibility.Collapsed };
        foreach (var part in parts) page.Children.Add(part);
        return page;
    }

    private static StackPanel Section(string title, params UIElement[] rows)
    {
        var heading = new TextBlock { Text = Texts.Get(title), Style = Styled("DayText"), FontSize = 14 };
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        var section = new StackPanel { Spacing = 8, Children = { heading } };
        foreach (var row in rows) section.Children.Add(row);
        return section;
    }

    /// <summary>Un cursore con nome e valore. Un doppio clic sul nome lo riporta al punto di partenza.</summary>
    private StackPanel Row(string key, Func<PhotoEdit, double> get, Func<PhotoEdit, double, PhotoEdit> set, double min = -100, double max = 100, double step = 1, double resetTo = 0)
    {
        var value = new TextBlock { Style = Styled("QuietText"), HorizontalAlignment = HorizontalAlignment.Right };
        var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = step, SmallChange = step, LargeChange = step * 10, IsThumbToolTipEnabled = false };
        AutomationProperties.SetName(slider, Texts.Get(key));
        // Da -100 a 100 il punto di partenza è al centro: un tratto blu fin lì sembrerebbe un valore già scelto.
        if (min < 0) foreach (var state in new[] { "", "PointerOver", "Pressed" }) slider.Resources["SliderTrackValueFill" + state] = Application.Current.Resources["TickBrushDark"];
        slider.ValueChanged += (_, e) => { if (!_syncing) Apply(_history.Now with { Edit = set(_history.Now.Edit, e.NewValue) }, key); };
        // Ogni trascinamento è un passo; con la tastiera lo è tutto il tempo passato sullo stesso cursore.
        slider.PointerCaptureLost += (_, _) => _history.Pause();
        slider.LostFocus += (_, _) => _history.Pause();
        var line = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { new TextBlock { Text = Texts.Get(key), Style = Styled("BodyText"), FontSize = 13 }, value } };
        line.DoubleTapped += (_, _) => { _history.Pause(); slider.Value = resetTo; _history.Pause(); };
        ToolTipService.SetToolTip(line, Texts.Get("SliderHint"));
        _steps.Add(new(slider, value, get));
        return new StackPanel { Children = { line, slider } };
    }

    public async void Open(PhotoItem photo, string path)
    {
        _loading.Cancel();
        _loading = new();
        var ct = _loading.Token;
        (_photo, _loaded, _bitmap) = (photo, null, null);
        _history = new(new(photo.Edit ?? PhotoEdit.None, photo.Rotation));
        _name.Text = Path.GetFileName(photo.RelativePath);
        _message.Text = "";
        _image.Source = null;
        _frame.Visibility = Visibility.Collapsed;
        _original.IsChecked = false;
        foreach (var look in _looks) ((Image)look.Tag).Source = null;
        FreeRatio();
        Visibility = Visibility.Visible;
        _tabs[0].IsChecked = true;
        Changed();
        UpdateLayout();
        Focus(FocusState.Programmatic);
        _ring.IsActive = true;
        try
        {
            // Pixel abbastanza per lo schermo, non di più: ogni cursore li deve ricalcolare tutti.
            var side = Math.Clamp(Math.Max(_stage.ActualWidth, _stage.ActualHeight) * (XamlRoot?.RasterizationScale ?? 1), 1200, 2560);
            var loaded = await Task.Run(() => PhotoPixels.ReadAsync(path, (w, h) => side / Math.Max(w, h), ct), ct);
            if (ct.IsCancellationRequested) return;
            _loaded = loaded;
            Changed();
            Draw();
            if (_tab == Tab.Filters) DrawLooks();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (e is not (IOException or UnauthorizedAccessException)) Log.Write(e);
            if (!ct.IsCancellationRequested) _message.Text = Texts.Get("PhotoUnreadable");
        }
        finally { if (!ct.IsCancellationRequested) _ring.IsActive = false; }
    }

    public void Close()
    {
        _loading.Cancel();
        Visibility = Visibility.Collapsed;
        (_photo, _loaded, _bitmap, _turned, _framed, _buffer) = (null, null, null, null, null, null);
        _image.Source = null;
        _barWidth = 0;
    }

    private void Show(Tab tab)
    {
        _tab = tab;
        for (var i = 0; i < _pages.Length; i++) _pages[i].Visibility = i == (int)tab ? Visibility.Visible : Visibility.Collapsed;
        _history.Pause();
        Draw();
        if (tab == Tab.Filters) DrawLooks();
    }

    /// <summary>Esegue un ritocco. Se nella scheda Ritaglia cambia solo il riquadro o l'inclinazione, i pixel sono già quelli giusti.</summary>
    private void Apply(EditState state, string? what = null)
    {
        var before = _history.Now;
        _history.Set(state, what);
        _original.IsChecked = false;
        Changed(before);
    }

    private void Changed(EditState? before = null)
    {
        var (edit, rotation) = (_history.Now.Edit, _history.Now.Rotation);
        _syncing = true;
        foreach (var step in _steps)
        {
            step.Slider.Value = step.Get(edit);
            step.Value.Text = step.Get(edit).ToString("0.#", CultureInfo.GetCultureInfo("it-IT"));
        }
        _looks[(int)edit.Filter].IsChecked = true;
        _syncing = false;
        var ready = _loaded is not null;
        _strength.IsEnabled = edit.Filter != PhotoFilterLook.None;
        _undo.IsEnabled = _history.CanUndo;
        _redo.IsEnabled = _history.CanRedo;
        _reset.IsEnabled = !edit.IsNone || rotation != 0;
        _save.IsEnabled = ready && _history.IsChanged;
        _export.IsEnabled = _original.IsEnabled = ready;
        foreach (var page in _pages) page.IsHitTestVisible = ready;
        _frame.Crop = edit.Frame.Turn(rotation);
        _frame.Part = _ratio is { } r && Canvas() is { } size ? r * size.Height / size.Width : null;
        if (before is { } old && _showsCrop && old.Rotation == rotation && old.Edit with { Crop = null, Straighten = 0 } == edit with { Crop = null, Straighten = 0 }) Arrange();
        else Draw();
    }

    private void FreeRatio()
    {
        _ratio = null;
        _syncing = true;
        _ratios[0].IsChecked = true;
        _syncing = false;
    }

    /// <summary>La foto intera come si vede ora, dopo i quarti di giro.</summary>
    private (double Width, double Height)? Canvas() =>
        _loaded is not { } l ? null : _history.Now.Rotation % 180 == 0 ? (l.Width, l.Height) : (l.Height, l.Width);

    /// <param name="ratio">0 per un riquadro libero, -1 per le proporzioni della foto.</param>
    private void ChooseRatio(double ratio)
    {
        if (Canvas() is not { } size) return;
        var whole = size.Width / size.Height;
        // 4:3 su una foto verticale vuol dire 3:4.
        _ratio = ratio == 0 ? null : ratio < 0 ? whole : whole < 1 ? 1 / ratio : ratio;
        if (_ratio is not { } wanted) { Changed(_history.Now); return; }
        var now = _history.Now;
        Apply(now with { Edit = now.Edit with { Crop = CropMath.Fit(now.Edit.Frame.Turn(now.Rotation), wanted, whole).Turn(-now.Rotation) } });
    }

    // I passaggi intermedi si tengono: muovere un cursore del colore non deve raddrizzare di nuovo la foto.
    private (Pixels Pixels, int Rotation)? _turned;
    private (Pixels Pixels, int Rotation, double Straighten, CropRect Crop)? _framed;
    private Pixels? _buffer;

    /// <summary>Ridisegna con i valori di adesso. Se ne arrivano altri durante il calcolo, riparte con gli ultimi.</summary>
    private async void Draw()
    {
        _dirty = true;
        if (_drawing) return;
        _drawing = true;
        try
        {
            while (_dirty && IsOpen && _loaded is { } loaded)
            {
                _dirty = false;
                var original = _original.IsChecked == true;
                var crop = _tab == Tab.Crop && !original;
                var (edit, rotation) = original ? (PhotoEdit.None, _history.Now.Rotation) : (_history.Now.Edit, _history.Now.Rotation);
                var pixels = await Task.Run(() => Compute(loaded.Pixels, edit, rotation, crop));
                if (!IsOpen || !ReferenceEquals(loaded, _loaded)) { _dirty = IsOpen; continue; }
                _bitmap = PhotoPixels.Show(pixels, _bitmap);
                if (!ReferenceEquals(_image.Source, _bitmap)) _image.Source = _bitmap;
                (_showsCrop, _shown) = (crop, (edit, rotation));
                Arrange();
            }
        }
        catch (Exception e) { Log.Write(e); }
        finally { _drawing = false; }
    }

    private (PhotoEdit Edit, int Rotation) _shown = (PhotoEdit.None, 0);

    private Pixels Compute(Pixels source, PhotoEdit edit, int rotation, bool whole)
    {
        if (_turned is not { } turned || turned.Rotation != rotation) _turned = turned = (Renderer.Turn(source, rotation), rotation);
        var photo = turned.Pixels;
        if (!whole && edit.ChangesFrame)
        {
            var crop = edit.Frame.Turn(rotation);
            if (_framed is not { } framed || framed.Rotation != rotation || framed.Straighten != edit.Straighten || framed.Crop != crop)
                _framed = framed = (Renderer.Frame(photo, edit.Straighten, crop), rotation, edit.Straighten, crop);
            photo = framed.Pixels;
        }
        if (ColorLook.For(edit) is not { } look) return PhotoPixels.ForScreen(photo);
        if (_buffer is null || _buffer.Width != photo.Width || _buffer.Height != photo.Height) _buffer = new(photo.Width, photo.Height);
        return PhotoPixels.ForScreen(Renderer.Recolor(photo, look, _buffer));
    }

    /// <summary>La foto al centro, grande quanto ci sta ma mai più dei suoi pixel.</summary>
    private void Arrange()
    {
        if (_loaded is not { } loaded || _bitmap is null) return;
        var rotated = _shown.Rotation % 180 != 0;
        var (w, h) = _showsCrop ? (loaded.Width, loaded.Height) : _shown.Edit.OutputSize(loaded.Width, loaded.Height);
        var (width, height) = rotated ? (h, w) : (w, h);
        var fit = Math.Min(1 / (XamlRoot?.RasterizationScale ?? 1), Math.Min(_stage.ActualWidth / width, _stage.ActualHeight / height));
        if (fit <= 0) return;
        (_box.Width, _box.Height) = (width * fit, height * fit);
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(_box, (_stage.ActualWidth - _box.Width) / 2);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(_box, (_stage.ActualHeight - _box.Height) / 2);
        var edit = _history.Now.Edit;
        _tilt.Rotation = _showsCrop ? edit.Straighten : 0;
        _tilt.ScaleX = _tilt.ScaleY = _showsCrop ? edit.Zoom(width, height) : 1;
        _frame.Visibility = _showsCrop ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Ogni filtro si prova sulla foto stessa, con le regolazioni già fatte.</summary>
    private async void DrawLooks()
    {
        if (_loaded is not { } loaded) return;
        var (edit, rotation) = (_history.Now.Edit, _history.Now.Rotation);
        try
        {
            var small = await Task.Run(() =>
            {
                var photo = Renderer.Render(Renderer.Shrink(loaded.Pixels, 360), new PhotoEdit(Straighten: edit.Straighten, Crop: edit.Crop), rotation);
                return Enum.GetValues<PhotoFilterLook>().Select(look => PhotoPixels.ForScreen(Renderer.Recolor(photo, ColorLook.For(edit with { Filter = look, Strength = 100 })))).ToList();
            });
            if (!ReferenceEquals(loaded, _loaded)) return;
            for (var i = 0; i < small.Count; i++) ((Image)_looks[i].Tag).Source = PhotoPixels.Show(small[i]);
        }
        catch (Exception e) { Log.Write(e); }
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var control = IsDown(VirtualKey.Control);
        var command = e.Key switch
        {
            VirtualKey.Escape => _back,
            VirtualKey.Z when control && IsDown(VirtualKey.Shift) => _redo,
            VirtualKey.Z when control => _undo,
            VirtualKey.Y when control => _redo,
            VirtualKey.S when control => _save,
            VirtualKey.E when control => _export,
            _ => null,
        };
        if (command is null) return;
        e.Handled = true;
        if (command.IsEnabled) ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(command)).Invoke();
    }
}

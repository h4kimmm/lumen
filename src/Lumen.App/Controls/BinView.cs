using Lumen.App.Services;
using Lumen.Core.Thumbnails;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lumen.App.Controls;

/// <summary>Le foto eliminate da LUMEN che sono ancora nel Cestino di Windows. Un clic le sceglie, un altro le lascia.</summary>
public sealed partial class BinView : UserControl
{
    private const double CardWidth = 220, CardHeight = 190, Air = 10;
    private readonly GridView _grid = new() { SelectionMode = ListViewSelectionMode.Multiple, IsMultiSelectCheckBoxEnabled = true, Padding = new Thickness(0, 4, 0, 20) };
    private readonly TextBlock _status = new() { Style = Styled("QuietText"), VerticalAlignment = VerticalAlignment.Center };
    private IReadOnlyList<BinItem> _items = [];

    public event Action? SelectionChanged;

    public BinView()
    {
        IsTabStop = false;
        var foot = new Border { Style = Styled("FootLine"), Height = 40, Child = _status };
        Grid.SetRow(foot, 1);
        Content = new Grid { RowDefinitions = { new(), new() { Height = GridLength.Auto } }, Children = { _grid, foot } };
        AutomationProperties.SetName(_grid, Texts.Get("Bin"));
        _grid.SelectionChanged += (_, _) => { Count(); SelectionChanged?.Invoke(); };
    }

    public IReadOnlyList<BinItem> Chosen => _grid.SelectedItems.OfType<FrameworkElement>().Select(e => e.Tag).OfType<BinItem>().ToList();

    public void Show(IReadOnlyList<BinItem> items, ThumbnailStore thumbnails)
    {
        if (!_items.SequenceEqual(items))
        {
            _items = items;
            _grid.Items.Clear();
            foreach (var item in items) _grid.Items.Add(Card(item, thumbnails));
        }
        Count();
    }

    private void Count()
    {
        var text = Texts.Format("InBin", Texts.Photos(_items.Count));
        _status.Text = _grid.SelectedItems.Count == 0 ? text : $"{text}, {Texts.Format("Chosen", Texts.Number(_grid.SelectedItems.Count))}";
    }

    private static StackPanel Card(BinItem item, ThumbnailStore thumbnails)
    {
        var frame = new Grid { Width = CardWidth, Height = CardHeight, CornerRadius = new CornerRadius(8) };
        frame.Children.Add(new Border { Style = Styled("PhotoPlaceholder") });
        if (item.File.Fingerprint is { } fingerprint && thumbnails.PathFor(fingerprint) is var path && File.Exists(path))
        {
            var ratio = item.File is { Width: > 0, Height: > 0 } f ? (double)f.Width / f.Height : 1;
            var width = Math.Min(CardWidth - 2 * Air, (CardHeight - 2 * Air) * ratio);
            var image = new TurnedImage { Turn = item.File.Rotation, Width = width, Height = width / ratio, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            image.Image.Source = new BitmapImage(new Uri(path)) { DecodePixelType = DecodePixelType.Logical, DecodePixelHeight = (int)CardHeight };
            frame.Children.Add(image);
        }
        var name = Path.GetFileName(item.File.FullPath);
        var when = Texts.Deleted(item.Place.DeletedAt.ToLocalTime());
        var card = new StackPanel { Tag = item, Width = CardWidth, Margin = new Thickness(0, 0, 12, 14) };
        card.Children.Add(frame);
        card.Children.Add(new TextBlock { Text = name, Style = Styled("DayText"), FontSize = 13, Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        card.Children.Add(new TextBlock { Text = when, Style = Styled("QuietText") });
        AutomationProperties.SetName(card, $"{name}, {when}");
        ToolTipService.SetToolTip(card, item.File.FullPath);
        return card;
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];
}

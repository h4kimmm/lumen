using Lumen.App.Services;
using Lumen.Core.Data;
using Lumen.Core.Thumbnails;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lumen.App.Controls;

/// <summary>Tutti gli album con la loro copertina.</summary>
public sealed partial class AlbumsView : UserControl
{
    private const double Cover = 190;
    private readonly GridView _grid = new() { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, Padding = new Thickness(0, 4, 0, 24) };
    private IReadOnlyList<Album> _albums = [];

    public event Action<Album>? Open, Rename, Delete;

    public AlbumsView()
    {
        IsTabStop = false;
        Content = _grid;
        AutomationProperties.SetName(_grid, Texts.Get("AllAlbums"));
        _grid.ItemClick += (_, e) => { if ((e.ClickedItem as FrameworkElement)?.Tag is Album album) Open?.Invoke(album); };
    }

    public void Show(IReadOnlyList<Album> albums, ThumbnailStore thumbnails)
    {
        if (_albums.SequenceEqual(albums)) return;
        _albums = albums;
        _grid.Items.Clear();
        foreach (var album in albums) _grid.Items.Add(Card(album, thumbnails));
    }

    private StackPanel Card(Album album, ThumbnailStore thumbnails)
    {
        var picture = new Grid { Width = Cover, Height = Cover, CornerRadius = new CornerRadius(8) };
        picture.Children.Add(new Border { Style = Styled("PhotoPlaceholder") });
        if (album.Cover is { } cover && thumbnails.PathFor(cover) is var path && File.Exists(path))
        {
            var image = new TurnedImage { Turn = album.CoverRotation };
            image.Image.Source = new BitmapImage(new Uri(path)) { DecodePixelType = DecodePixelType.Logical, DecodePixelHeight = (int)Cover };
            picture.Children.Add(image);
        }
        else picture.Children.Add(new FontIcon { Glyph = "\uE93C", FontSize = 28, Style = Styled("SidebarIcon") });

        var card = new StackPanel { Tag = album, Margin = new Thickness(0, 0, 14, 18), Width = Cover };
        card.Children.Add(picture);
        card.Children.Add(new TextBlock { Text = album.Name, Style = Styled("DayText"), Margin = new Thickness(0, 10, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        card.Children.Add(new TextBlock { Text = Texts.Photos(album.Count), Style = Styled("QuietText") });
        AutomationProperties.SetName(card, $"{album.Name}, {Texts.Photos(album.Count)}");
        var menu = new MenuFlyout();
        Add(album.Rules is null ? "Rename" : "EditAlbumMenu", () => Rename?.Invoke(album));
        Add("DeleteAlbum", () => Delete?.Invoke(album));
        card.ContextFlyout = menu;
        return card;

        void Add(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = Texts.Get(text) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];
}

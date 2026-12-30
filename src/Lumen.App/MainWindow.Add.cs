using Lumen.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;

namespace Lumen.App;

/// <summary>Il pulsante "Aggiungi foto" e il suo menu.</summary>
public sealed partial class MainWindow
{
    private static readonly string[] PhotoTypes = { ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif" };

    private void PrepareAddMenu()
    {
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        var items = new StackPanel { Width = 336, Margin = new Thickness(-10), XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };
        items.Children.Add(Choice("AddFolder", "\uE8B7", AddFolderAsync));
        items.Children.Add(Choice("AddSingle", "\uE8B9", AddSinglePhotosAsync));
        flyout.Content = items;
        AddButton.Flyout = flyout;
        AutomationProperties.SetName(AddButton, Texts.Get("AddPhotosName"));

        Button Choice(string text, string glyph, Func<Task> action)
        {
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = Texts.Get(text + "Title"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            words.Children.Add(new TextBlock { Text = Texts.Get(text + "Note"), Style = (Style)Application.Current.Resources["QuietText"], TextWrapping = TextWrapping.Wrap });
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 18, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(words, 1);
            row.Children.Add(words);
            var button = new Button
            {
                Content = row, Style = (Style)Application.Current.Resources["SidebarButton"], Height = double.NaN, Padding = new Thickness(12, 10, 12, 10),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(button, Texts.Get(text + "Title"));
            AutomationProperties.SetHelpText(button, Texts.Get(text + "Note"));
            button.Click += (_, _) =>
            {
                flyout.Hide();
                Run(action);
            };
            return button;
        }
    }

    private async Task AddSinglePhotosAsync()
    {
        var picker = new FileOpenPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
        foreach (var type in PhotoTypes) picker.FileTypeFilter.Add(type);
        var picked = await picker.PickMultipleFilesAsync();
        if (picked.Count == 0) return;
        if (_library!.AddPhotos(picked.Select(p => p.Path)) == 0) await TellAsync(Texts.Get("PhotosAlreadyIncluded"));
    }
}

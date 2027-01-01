using Lumen.App.Services;
using Lumen.Core.Scanning;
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
        items.Children.Add(Choice("Import", "\uE7F1", ImportAsync));
        flyout.Content = items;
        AddButton.Flyout = flyout;
        AutomationProperties.SetName(AddButton, Texts.Get("AddPhotosName"));

        Button Choice(string text, string glyph, Func<Task> action)
        {
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = Texts.Get(text + "Choice"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            words.Children.Add(new TextBlock { Text = Texts.Get(text + "ChoiceNote"), Style = (Style)Application.Current.Resources["QuietText"], TextWrapping = TextWrapping.Wrap });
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
            AutomationProperties.SetName(button, Texts.Get(text + "Choice"));
            AutomationProperties.SetHelpText(button, Texts.Get(text + "ChoiceNote"));
            button.Click += (_, _) =>
            {
                flyout.Hide();
                Run(action);
            };
            return button;
        }
    }

    private async Task ImportAsync()
    {
        var sources = await ImportSource.FindAsync();
        var dialog = new Controls.ImportDialog(Root.XamlRoot, _library!, async () => (await new FolderPicker(AppWindow.Id).PickSingleFolderAsync())?.Path);
        await dialog.ShowAsync(sources);
        if (dialog.Outcome is not { } outcome) return;
        if (outcome.Imported > 0) foreach (var directory in dialog.Followed) _library!.AddFolder(directory);
        // Se è andato tutto come chiesto, le foto nella griglia bastano come risposta.
        var problems = new List<string>();
        if (outcome.Failed > 0) problems.Add(Texts.Format("ImportFailed", Texts.Photos(outcome.Failed)));
        if (outcome.Kept > 0) problems.Add(Texts.Format("ImportKept", Texts.Photos(outcome.Kept)));
        if (problems.Count > 0) await TellAsync(Texts.Format("ImportDone", Texts.Photos(outcome.Imported)), string.Join("\n\n", problems));
    }

    private async Task AddSinglePhotosAsync()
    {
        var picker = new FileOpenPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
        foreach (var type in PhotoTypes.Concat(PhotoFormats.Raw).Concat(PhotoFormats.Video)) picker.FileTypeFilter.Add(type);
        var picked = await picker.PickMultipleFilesAsync();
        if (picked.Count == 0) return;
        if (_library!.AddPhotos(picked.Select(p => p.Path).Where(PhotoFormats.IsSupported)) == 0) await TellAsync(Texts.Get("PhotosAlreadyIncluded"));
    }
}

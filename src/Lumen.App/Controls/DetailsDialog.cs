using Lumen.App.Services;
using Lumen.Core.Exporting;
using Lumen.Core.Writing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>Cambia data, luogo, descrizione e autore di una foto, solo in LUMEN.</summary>
public sealed class DetailsDialog
{
    private readonly ContentDialog _dialog;
    private readonly CalendarDatePicker _date = new() { Header = Texts.Get("DateLabel"), HorizontalAlignment = HorizontalAlignment.Stretch, DateFormat = "{day.integer(2)}/{month.integer(2)}/{year.full}", Language = "it-IT", FirstDayOfWeek = Windows.Globalization.DayOfWeek.Monday };
    private readonly TimePicker _time = new() { Header = Texts.Get("TimeLabel"), ClockIdentifier = "24HourClock" };
    private readonly TextBox _place = new() { Header = Texts.Get("PlaceLabel"), PlaceholderText = "45.4642, 9.1900", MaxLength = 80 };
    private readonly TextBlock _placeNote = new() { Text = Texts.Get("PlaceNote"), Style = (Style)Application.Current.Resources["QuietText"], TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _description = new() { Header = Texts.Get("DescriptionLabel"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 180, MaxLength = 2000 };
    private readonly TextBox _author = new() { Header = Texts.Get("AuthorLabel"), MaxLength = 200 };
    private readonly PhotoDetails _shown;
    private readonly FileDetails _changed;

    /// <param name="shown">I dati come si vedono ora.</param>
    /// <param name="changed">Quelli già cambiati in LUMEN.</param>
    public DetailsDialog(XamlRoot root, PhotoDetails shown, FileDetails changed)
    {
        (_shown, _changed) = (shown, changed);
        _dialog = new ContentDialog
        {
            XamlRoot = root, Title = Texts.Get("DetailsTitle"), PrimaryButtonText = Texts.Get("Save"), CloseButtonText = Texts.Get("Cancel"), DefaultButton = ContentDialogButton.Primary,
            SecondaryButtonText = changed.IsEmpty ? "" : Texts.Get("DetailsFromFile"),
        };
        var taken = shown.TakenAt ?? DateTime.Now;
        _date.MinDate = new DateTimeOffset(new DateTime(1826, 1, 1));
        _date.MaxDate = DateTimeOffset.Now.AddDays(1);
        _date.Date = new DateTimeOffset(taken.Date);
        _time.Time = taken.TimeOfDay;
        if (shown is { Latitude: { } latitude, Longitude: { } longitude }) _place.Text = Coordinates.Format(latitude, longitude);
        _description.Text = shown.Description ?? "";
        _author.Text = shown.Author ?? "";
        _place.TextChanged += (_, _) => Check();
        _date.DateChanged += (_, _) => Check();

        var when = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(), new() { Width = GridLength.Auto } }, Children = { _date, _time } };
        Grid.SetColumn(_time, 1);
        _dialog.Content = new ScrollViewer { Content = new StackPanel { Width = 440, Spacing = 16, Children = { when, new StackPanel { Spacing = 4, Children = { _place, _placeNote } }, _description, _author } } };
    }

    private bool PlaceIsValid => _place.Text.Trim().Length == 0 ? _shown.Latitude is null : Coordinates.Parse(_place.Text) is not null;

    private void Check()
    {
        _dialog.IsPrimaryButtonEnabled = PlaceIsValid && _date.Date is not null;
        _placeNote.Text = Texts.Get(PlaceIsValid ? "PlaceNote" : _place.Text.Trim().Length == 0 ? "PlaceEmpty" : "PlaceWrong");
    }

    /// <returns>I dati da tenere in LUMEN, null se si annulla. Ciò che non è stato toccato resta come nel file.</returns>
    public async Task<FileDetails?> AskAsync()
    {
        var answer = await _dialog.ShowAsync();
        if (answer == ContentDialogResult.Secondary) return new FileDetails();
        if (answer != ContentDialogResult.Primary) return null;

        var result = _changed;
        var taken = _date.Date!.Value.Date + _time.Time;
        // La finestra non mostra i secondi: se il resto è uguale, la data non è cambiata.
        if (_shown.TakenAt is not { } old || old.Date != taken.Date || old.Hour != taken.Hour || old.Minute != taken.Minute) result = result with { TakenAt = taken };
        if (Coordinates.Parse(_place.Text) is { } place && _place.Text.Trim() != (_shown is { Latitude: { } a, Longitude: { } b } ? Coordinates.Format(a, b) : ""))
            result = result with { Latitude = place.Latitude, Longitude = place.Longitude };
        // La casella usa solo il ritorno a capo; negli altri programmi serve quello di Windows.
        var description = _description.Text.Trim().Replace("\r\n", "\n").Replace('\r', '\n');
        if (description != (_shown.Description ?? "").Replace("\r\n", "\n")) result = result with { Description = description };
        if (_author.Text.Trim() != (_shown.Author ?? "")) result = result with { Author = _author.Text.Trim() };
        return result;
    }
}

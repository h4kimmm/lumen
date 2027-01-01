using Lumen.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace Lumen.App.Controls;

/// <summary>I comandi di un video: riproduci, posizione e volume. Il video stesso sta in <see cref="Surface"/>, dove il visualizzatore mette le foto.</summary>
public sealed partial class VideoPlayer : UserControl
{
    public static readonly TimeSpan Jump = TimeSpan.FromSeconds(10);
    private const string PlayGlyph = "\uE768", PauseGlyph = "\uE769", SoundGlyph = "\uE767", MutedGlyph = "\uE74F";

    private readonly Button _play, _mute;
    private readonly TextBlock _time = new() { Style = Styled("QuietText"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _position = Track(Texts.Get("VideoPosition")), _volume = Track(Texts.Get("Volume"));
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private MediaPlayer? _player;
    private MediaSource? _source;
    private MediaPlaybackItem? _item;
    private TimeSpan _length;
    private bool _syncing, _ready, _playWhenReady;
    private int _opened;

    public MediaPlayerElement Surface { get; } = new() { AreTransportControlsEnabled = false, Stretch = Stretch.Fill, IsTabStop = false, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    public bool IsPlaying { get; private set; }

    public event Action? PlayingChanged;
    /// <summary>Il primo fotogramma è pronto.</summary>
    public event Action? Ready;
    /// <summary>Windows non riesce a riprodurre il video.</summary>
    public event Action? Failed;

    public VideoPlayer()
    {
        IsTabStop = false;
        _play = Tool(PlayGlyph, "Play", Toggle);
        _mute = Tool(SoundGlyph, "Mute", ToggleSound);
        _volume.Width = 90;
        _volume.Maximum = 100;
        _volume.Value = 100;
        _position.ValueChanged += (_, e) => { if (!_syncing) Seek(TimeSpan.FromSeconds(e.NewValue)); };
        _volume.ValueChanged += (_, e) =>
        {
            if (_syncing || _player is null) return;
            _player.Volume = e.NewValue / 100;
            _player.IsMuted = e.NewValue == 0;
            ShowSound();
        };
        _clock.Tick += (_, _) => ShowTime();
        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto } } };
        var parts = new FrameworkElement[] { _play, _time, _position, _mute, _volume };
        for (var i = 0; i < parts.Length; i++) { Grid.SetColumn(parts[i], i); row.Children.Add(parts[i]); }
        Content = row;
        ShowTime();
    }

    /// <param name="length">La durata già nota, per mostrarla prima che il video sia pronto.</param>
    public async void Open(string path, TimeSpan? length, bool play)
    {
        Stop();
        var mine = _opened;
        (_length, _playWhenReady) = (length ?? TimeSpan.Zero, play);
        ShowTime();
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            if (mine != _opened) return;
            var player = Player();
            _source = MediaSource.CreateFromStorageFile(file);
            _item = new MediaPlaybackItem(_source);
            player.Source = _item;
            Surface.Opacity = 0;
            Surface.Visibility = Visibility.Visible;
        }
        catch (Exception e)
        {
            // Le edizioni di Windows senza componenti multimediali non hanno un lettore.
            Log.Write(e);
            if (mine == _opened) Failed?.Invoke();
        }
    }

    /// <summary>Ferma il video e lascia libero il suo file.</summary>
    public void Stop()
    {
        _opened++;
        _ready = _playWhenReady = false;
        SetPlaying(false);
        if (_player is not null) { _player.Pause(); _player.Source = null; }
        _source?.Dispose();
        (_source, _item) = (null, null);
        Surface.Visibility = Visibility.Collapsed;
        _length = TimeSpan.Zero;
    }

    public void Toggle()
    {
        if (_player is null || !_ready) { _playWhenReady = !_playWhenReady; return; }
        if (IsPlaying) _player.Pause();
        else
        {
            if (_length > TimeSpan.Zero && _player.PlaybackSession.Position >= _length - TimeSpan.FromMilliseconds(200)) _player.PlaybackSession.Position = TimeSpan.Zero;
            _player.Play();
        }
        SetPlaying(!IsPlaying);
    }

    public void ToggleSound()
    {
        if (_player is null) return;
        _player.IsMuted = !_player.IsMuted;
        // Togliere il muto con il volume a zero non farebbe sentire nulla.
        if (!_player.IsMuted && _player.Volume == 0) _player.Volume = 0.5;
        ShowSound();
    }

    /// <summary>Avanti o indietro rispetto a dove si è.</summary>
    public void Move(TimeSpan by) { if (_ready) { Seek(_player!.PlaybackSession.Position + by); ShowTime(); } }

    private void Seek(TimeSpan to)
    {
        if (!_ready) return;
        _player!.PlaybackSession.Position = to < TimeSpan.Zero ? TimeSpan.Zero : to > _length ? _length : to;
        ShowTime(to);
    }

    private MediaPlayer Player()
    {
        if (_player is not null) return _player;
        var player = new MediaPlayer { AutoPlay = false };
        // I tasti multimediali restano al programma che sta già suonando.
        player.CommandManager.IsEnabled = false;
        // Gli eventi arrivano da un altro thread, anche quando nel frattempo si è passati a un altro video.
        player.MediaOpened += (_, _) => OnWindow(Opened);
        player.MediaEnded += (_, _) => OnWindow(() => { SetPlaying(false); ShowTime(); });
        player.MediaFailed += (_, e) =>
        {
            // Un formato che Windows non conosce riguarda solo questo video: la finestra lo dice.
            if (e.Error is not (MediaPlayerError.SourceNotSupported or MediaPlayerError.DecodingError)) Log.Write(new IOException($"Video interrotto: {e.Error}, 0x{e.ExtendedErrorCode?.HResult:X8}."));
            OnWindow(() => { if (_item is not null) { Stop(); Failed?.Invoke(); } });
        };
        Surface.SetMediaPlayer(player);
        return _player = player;

        void OnWindow(Action action)
        {
            var mine = _opened;
            DispatcherQueue.TryEnqueue(() => { if (mine == _opened) action(); });
        }
    }

    private void Opened()
    {
        if (_item is null || _player is null || _source is not { IsOpen: true }) return;
        // Senza il codec Windows riproduce solo l'audio, su uno schermo nero.
        if (_item.VideoTracks.Count > 0 && _item.VideoTracks.All(t => t.SupportInfo.DecoderStatus is MediaDecoderStatus.UnsupportedSubtype or MediaDecoderStatus.UnsupportedEncoderProperties))
        {
            Stop();
            Failed?.Invoke();
            return;
        }
        if (_player.PlaybackSession.NaturalDuration is { Ticks: > 0 } length) _length = length;
        _ready = true;
        Surface.Opacity = 1;
        ShowTime();
        ShowSound();
        Ready?.Invoke();
        if (!_playWhenReady) return;
        _player.Play();
        SetPlaying(true);
    }

    private void SetPlaying(bool playing)
    {
        if (playing) _clock.Start(); else _clock.Stop();
        if (playing == IsPlaying) return;
        IsPlaying = playing;
        ((FontIcon)_play.Content).Glyph = playing ? PauseGlyph : PlayGlyph;
        Named(_play, Texts.Get(playing ? "Pause" : "Play"));
        PlayingChanged?.Invoke();
    }

    private void ShowSound()
    {
        var silent = _player!.IsMuted;
        ((FontIcon)_mute.Content).Glyph = silent ? MutedGlyph : SoundGlyph;
        Named(_mute, Texts.Get(silent ? "Unmute" : "Mute"));
        _syncing = true;
        _volume.Value = silent ? 0 : _player.Volume * 100;
        _syncing = false;
    }

    private void ShowTime(TimeSpan? at = null)
    {
        var now = at ?? (_ready ? _player!.PlaybackSession.Position : TimeSpan.Zero);
        _syncing = true;
        _position.Maximum = Math.Max(0.1, _length.TotalSeconds);
        _position.Value = now.TotalSeconds;
        _syncing = false;
        _time.Text = $"{Texts.Length(now)} / {Texts.Length(_length)}";
    }

    private static Slider Track(string name)
    {
        var slider = new Slider { Minimum = 0, StepFrequency = 0.1, SmallChange = 5, LargeChange = 10, IsThumbToolTipEnabled = false, AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, name);
        return slider;
    }

    private static Button Tool(string glyph, string name, Action action)
    {
        var button = new Button { Style = Styled("SidebarButton"), AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center, Content = new FontIcon { Glyph = glyph, FontSize = 16 }, Width = 44, Height = 44 };
        Named(button, Texts.Get(name));
        button.Click += (_, _) => action();
        return button;
    }

    private static void Named(Button button, string name)
    {
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
    }

    private static Style Styled(string key) => (Style)Application.Current.Resources[key];
}

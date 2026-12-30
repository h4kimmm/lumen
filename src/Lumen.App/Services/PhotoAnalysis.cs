using System.Collections.Concurrent;
using Lumen.Core.Data;
using Lumen.Core.Editing;
using Lumen.Core.Exporting;
using Lumen.Core.Search;
using Lumen.Core.Thumbnails;
using Lumen.Core.Vision;
using Microsoft.ML.OnnxRuntime;
using Microsoft.UI.Dispatching;

namespace Lumen.App.Services;

/// <summary>
/// Guarda le foto in sottofondo, sul PC, per trovarle da una descrizione, da un colore o da una foto simile.
/// Ogni risultato è salvato subito: dopo una pausa o un riavvio si riprende da dove si era. Gli eventi arrivano sul thread della finestra.
/// </summary>
public sealed class PhotoAnalysis : IDisposable
{
    private const int Batch = 48, Side = 640;
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(4), Report = TimeSpan.FromSeconds(1);

    private readonly LibraryDatabase _db;
    private readonly ThumbnailStore _thumbnails;
    private readonly Func<IReadOnlySet<long>> _offline;
    private readonly DispatcherQueue _ui;
    private readonly VisualModel _model = new(Path.Combine(AppContext.BaseDirectory, "Modello"));
    private readonly VisualIndex _index = new();
    private readonly PhotoSearch _search;
    private readonly AutoResetEvent _wake = new(false);
    private readonly ManualResetEventSlim _going = new();
    // Il modello non si libera mentre una foto richiesta a mano lo sta usando.
    private readonly Lock _alone = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly Thread? _thread;
    // File occupati o irraggiungibili: si riprovano dopo il prossimo cambiamento della libreria.
    private readonly ConcurrentDictionary<long, byte> _later = new();
    private (string Phrase, float[] Vector)? _last;
    private long _lastReport;

    /// <summary>Un passo avanti, o la fine.</summary>
    public event Action? Progressed;
    /// <summary>L'analisi ha finito: i risultati di una ricerca possono essere cambiati.</summary>
    public event Action? Finished;

    /// <summary>Falso se mancano i file del modello o il motore non parte: allora la ricerca resta quella per parole.</summary>
    public bool IsAvailable { get; private set; }
    public AnalysisProgress Progress { get; private set; } = new(0, 0);

    public PhotoAnalysis(LibraryDatabase db, ThumbnailStore thumbnails, Func<IReadOnlySet<long>> offline, DispatcherQueue ui, bool paused)
    {
        (_db, _thumbnails, _offline, _ui) = (db, thumbnails, offline, ui);
        _search = new(db, _index, Understand);
        IsAvailable = _model.IsPresent;
        if (!IsAvailable) return;
        IsPaused = paused;
        _thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Analisi delle foto" };
        _thread.Start();
    }

    public bool IsPaused
    {
        get => !_going.IsSet;
        set { if (value) _going.Reset(); else _going.Set(); }
    }

    /// <summary>La libreria è cambiata: forse ci sono foto nuove.</summary>
    public void Wake() => _wake.Set();

    public PhotoList Find(PhotoFilter filter) => _search.Find(filter);

    /// <summary>Le foto simili. Se la foto non è ancora stata analizzata passa davanti a tutte.</summary>
    /// <returns>Null se la foto non si può leggere.</returns>
    public PhotoList? Alike(long photo, PhotoFilter filter)
    {
        lock (_alone)
            foreach (var pending in _db.Pending(VisualModel.Version, 1, _offline(), new HashSet<long>(), photo)) Look(pending, _closing.Token);
        return _search.Alike(photo, filter);
    }

    /// <summary>Carica la parte che legge le frasi mentre si comincia a scrivere: la prima ricerca non deve aspettarla.</summary>
    public void GetReady() { if (IsAvailable) Task.Run(() => Understand("foto")); }

    private float[]? Understand(string phrase)
    {
        if (!IsAvailable) return null;
        if (_last is { } last && last.Phrase == phrase) return last.Vector;
        try
        {
            var vector = _model.Phrase(phrase);
            _last = (phrase, vector);
            return vector;
        }
        catch (ObjectDisposedException) { return null; }
        catch (Exception e) { GiveUp(e); return null; }
    }

    private void Loop()
    {
        var stop = _closing.Token;
        try
        {
            // Un file che non si leggeva può essere stato riparato, o Windows può aver ricevuto le estensioni HEIC.
            _db.ForgetUnreadable();
            foreach (var (photo, vector) in _db.Vectors(VisualModel.Version)) _index.Set(photo, vector);
            Tell();
            // Prima viene chi apre LUMEN per guardare le foto.
            if (stop.WaitHandle.WaitOne(Settle)) return;
            var worked = false;
            while (!stop.IsCancellationRequested && IsAvailable)
            {
                _going.Wait(stop);
                var batch = _db.Pending(VisualModel.Version, Batch, _offline(), _later.Keys.ToHashSet());
                if (batch.Count > 0)
                {
                    worked = true;
                    Work(batch, stop);
                    continue;
                }
                Tell();
                if (worked) { lock (_alone) _model.CloseImages(); _ui.TryEnqueue(() => Finished?.Invoke()); }
                worked = false;
                WaitHandle.WaitAny([_wake, stop.WaitHandle]);
                _later.Clear();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!stop.IsCancellationRequested) GiveUp(e); }
    }

    private void Work(IReadOnlyList<PendingPhoto> batch, CancellationToken stop)
    {
        var queue = new ConcurrentQueue<PendingPhoto>(batch);
        // Un quarto del processore, a bassa priorità: si continua a usare il PC senza accorgersene.
        var threads = Enumerable.Range(0, Math.Clamp(Environment.ProcessorCount / 4, 1, 3)).Select(_ =>
        {
            var thread = new Thread(() =>
            {
                while (!stop.IsCancellationRequested && !IsPaused && IsAvailable && queue.TryDequeue(out var photo)) Look(photo, stop);
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Analisi di una foto" };
            thread.Start();
            return thread;
        }).ToList();
        foreach (var thread in threads) thread.Join();
    }

    private void Look(PendingPhoto photo, CancellationToken stop)
    {
        try
        {
            Pixels? pixels;
            try { pixels = Read(photo, stop); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OutOfMemoryException) { _later[photo.Id] = 0; return; }
            catch (Exception e) when (e is not OperationCanceledException) { pixels = null; }

            var vector = pixels is null ? null : VisualIndex.Pack(_model.Image(pixels));
            _db.SetInsight(photo, VisualModel.Version, vector, pixels is null ? 0 : Palette.Of(pixels));
            if (vector is not null) _index.Set(photo.Id, vector);
            var now = Environment.TickCount64;
            var before = Interlocked.Read(ref _lastReport);
            if (now - before > Report.TotalMilliseconds && Interlocked.CompareExchange(ref _lastReport, now, before) == before) Tell();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!stop.IsCancellationRequested) GiveUp(e); }
    }

    /// <summary>La foto come si vede in LUMEN. L'anteprima già pronta basta ed è molto più veloce da leggere.</summary>
    private Pixels Read(PendingPhoto photo, CancellationToken stop)
    {
        var ready = _thumbnails.PathFor(photo.Picture);
        Pixels? pixels = null;
        if (File.Exists(ready))
            try { pixels = PhotoPixels.ReadAsync(ready, (_, _) => 1, stop).GetAwaiter().GetResult().Pixels; }
            catch (Exception e) when (e is not OperationCanceledException) { }
        pixels ??= Renderer.Render(PhotoPixels.ReadAsync(photo.FullPath, (w, h) => PhotoExporter.ScaleFor(w, h, photo.Edit, Side), stop).GetAwaiter().GetResult().Pixels, photo.Edit);
        return Renderer.Turn(pixels, photo.Rotation);
    }

    private void Tell()
    {
        var progress = _db.Progress(VisualModel.Version);
        _ui.TryEnqueue(() => { Progress = progress; Progressed?.Invoke(); });
    }

    private void GiveUp(Exception reason)
    {
        Log.Write(reason);
        IsAvailable = false;
        _ui.TryEnqueue(() => Progressed?.Invoke());
    }

    public void Dispose()
    {
        _closing.Cancel();
        // Una foto si guarda in pochi decimi di secondo: si aspetta che finisca, poi si può chiudere il database.
        if (_thread?.Join(TimeSpan.FromSeconds(3)) != false) lock (_alone) _model.Dispose();
    }
}

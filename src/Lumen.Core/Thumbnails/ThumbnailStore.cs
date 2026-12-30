namespace Lumen.Core.Thumbnails;

public interface IImageDecoder
{
    /// <summary>Crea in <paramref name="target"/> un JPEG con il lato lungo al massimo di <paramref name="maxSide"/> pixel.</summary>
    Task WriteThumbnailAsync(string source, string target, int maxSide, CancellationToken ct);
}

/// <summary>Anteprime su disco, indicizzate per impronta: una foto spostata non va rielaborata.</summary>
public sealed class ThumbnailStore(string directory, IImageDecoder decoder, int parallelism = 4, int maxSide = 640)
{
    private sealed class Job
    {
        public required CancellationTokenSource Cancel { get; init; }
        public required Task<string?> Task { get; set; }
        public int Waiting;
    }

    private readonly Dictionary<string, Job> _jobs = [];
    private readonly HashSet<string> _failed = [];
    private readonly SemaphoreSlim _slots = new(parallelism);

    public string PathFor(string fingerprint) => Path.Combine(directory, fingerprint[..2], fingerprint + ".jpg");

    /// <summary>
    /// Restituisce il percorso dell'anteprima, creandola se serve, o null se il file non si può leggere.
    /// Il lavoro si interrompe solo quando nessuno lo aspetta più, così lo scorrimento veloce non crea code.
    /// </summary>
    public async Task<string?> GetAsync(string fingerprint, string source, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var target = PathFor(fingerprint);
        if (File.Exists(target)) return target;

        Job job;
        lock (_jobs)
        {
            if (_failed.Contains(fingerprint)) return null;
            if (!_jobs.TryGetValue(fingerprint, out job!))
            {
                var cancel = new CancellationTokenSource();
                job = new Job { Cancel = cancel, Task = Task.FromResult<string?>(null) };
                _jobs[fingerprint] = job;
                var created = job;
                job.Task = Task.Run(() => CreateAsync(fingerprint, source, target, created));
            }
            job.Waiting++;
        }
        try
        {
            return await job.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            lock (_jobs)
            {
                if (--job.Waiting == 0 && !job.Task.IsCompleted)
                {
                    job.Cancel.Cancel();
                    if (_jobs.GetValueOrDefault(fingerprint) == job) _jobs.Remove(fingerprint);
                }
            }
        }
    }

    /// <summary>Dimentica i tentativi falliti, per esempio dopo l'installazione delle estensioni HEIC.</summary>
    public void RetryFailed()
    {
        lock (_jobs) _failed.Clear();
    }

    private async Task<string?> CreateAsync(string fingerprint, string source, string target, Job job)
    {
        var ct = job.Cancel.Token;
        var temp = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            await _slots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await decoder.WriteThumbnailAsync(source, temp, maxSide, ct).ConfigureAwait(false);
                File.Move(temp, target, overwrite: true);
                return target;
            }
            finally
            {
                _slots.Release();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // File occupato o disco scollegato: alla prossima richiesta si riprova.
            return null;
        }
        catch (Exception)
        {
            // Qualsiasi errore del decodificatore riguarda solo questa foto: la griglia mostra un segnaposto.
            lock (_jobs) _failed.Add(fingerprint);
            return null;
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            lock (_jobs)
                if (_jobs.GetValueOrDefault(fingerprint) == job) _jobs.Remove(fingerprint);
        }
    }
}

using System.Diagnostics;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Services;

/// <summary>I tempi che contano per chi usa LUMEN, scritti in un file solo quando le prove lo chiedono con LUMEN_MISURE.</summary>
public static class Measures
{
    private static readonly string? Target = Environment.GetEnvironmentVariable("LUMEN_MISURE");
    private static readonly List<double> Frames = [];
    private static long _lastFrame, _lastScroll;
    private static bool _started;

    public static bool On => Target is not null;

    /// <summary>Dall'avvio del programma alle prime foto sullo schermo.</summary>
    public static void Started()
    {
        if (!On || _started) return;
        _started = true;
        AtNextFrame(() => Write("avvio", (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds));
        CompositionTarget.Rendering += (_, _) => OnFrame();
    }

    /// <summary>Da adesso fino a quando si vede il risultato.</summary>
    public static Action Start(string name)
    {
        if (!On) return static () => { };
        var from = Stopwatch.GetTimestamp();
        return () => AtNextFrame(() => Write(name, Stopwatch.GetElapsedTime(from).TotalMilliseconds));
    }

    /// <summary>Un lavoro in sottofondo già finito.</summary>
    public static void Took(string name, long from) { if (On) Write(name, Stopwatch.GetElapsedTime(from).TotalMilliseconds); }

    public static void Scrolled() => _lastScroll = Stopwatch.GetTimestamp();

    private static void OnFrame()
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastScroll != 0 && Stopwatch.GetElapsedTime(_lastScroll, now).TotalMilliseconds < 250)
        {
            if (_lastFrame != 0) Frames.Add(Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds);
            _lastFrame = now;
            return;
        }
        _lastFrame = 0;
        if (Frames.Count < 30) { Frames.Clear(); return; }
        Frames.Sort();
        Write("scorrimento, fotogramma medio", Frames.Average());
        Write("scorrimento, 95 su 100 entro", Frames[(int)(Frames.Count * 0.95)]);
        Write("scorrimento, il più lento", Frames[^1]);
        Frames.Clear();
    }

    private static void AtNextFrame(Action action)
    {
        // Il primo fotogramma prepara il disegno, al secondo è sullo schermo.
        var left = 2;
        CompositionTarget.Rendering += Next;
        void Next(object? sender, object e)
        {
            if (--left > 0) return;
            CompositionTarget.Rendering -= Next;
            action();
        }
    }

    private static void Write(string name, double milliseconds)
    {
        try { File.AppendAllText(Target!, FormattableString.Invariant($"{name}: {milliseconds:0} ms\n")); } catch (IOException) { }
    }
}

using System.Numerics;
using System.Runtime.InteropServices;

namespace Lumen.Core.Vision;

/// <summary>I vettori delle foto in memoria, 768 byte ciascuno. I metodi sono sicuri tra thread diversi.</summary>
public sealed class VisualIndex
{
    public const int Size = 768;
    // Misurate su 2.000 foto con etichette: docs/prova-ai.md.
    private const float LeastMatch = 0.07f, LeastSpread = 2.5f, LeastAlike = 0.7f;

    private static readonly sbyte[] Reference = LoadReference();
    private readonly Lock _gate = new();
    private readonly Dictionary<long, int> _places = [];
    private sbyte[] _values = [];
    private float[] _norms = [];

    public int Count { get { lock (_gate) return _places.Count; } }

    /// <summary>Un vettore in 768 byte. Conta solo la direzione, quindi la lunghezza si perde.</summary>
    public static byte[] Pack(ReadOnlySpan<float> vector)
    {
        var largest = 0f;
        foreach (var v in vector) largest = Math.Max(largest, Math.Abs(v));
        var packed = new byte[vector.Length];
        if (largest > 0)
            for (var i = 0; i < packed.Length; i++) packed[i] = (byte)(sbyte)Math.Round(vector[i] / largest * 127);
        return packed;
    }

    public void Set(long photo, ReadOnlySpan<byte> packed)
    {
        if (packed.Length != Size) return;
        var vector = MemoryMarshal.Cast<byte, sbyte>(packed);
        lock (_gate)
        {
            if (!_places.TryGetValue(photo, out var place))
            {
                place = _places.Count;
                if (place == _norms.Length)
                {
                    var room = Math.Max(256, place * 2);
                    Array.Resize(ref _norms, room);
                    Array.Resize(ref _values, room * Size);
                }
                _places[photo] = place;
            }
            vector.CopyTo(_values.AsSpan(place * Size));
            _norms[place] = Norm(vector);
        }
    }

    /// <summary>Le foto che c'entrano con una frase, dalla più vicina.</summary>
    public IReadOnlyList<long> Matching(ReadOnlySpan<float> phrase) => Best(phrase, null, Cutoff(phrase));

    /// <summary>Tutte queste foto, dalla più vicina alla frase. Quelle non analizzate vanno in fondo.</summary>
    public IReadOnlyList<long> Sorted(ReadOnlySpan<float> phrase, IEnumerable<long> among) => Best(phrase, among, float.NegativeInfinity);

    /// <summary>Le foto simili a questa, dalla più vicina e senza di lei. Null se non è ancora stata analizzata.</summary>
    public IReadOnlyList<long>? Alike(long photo)
    {
        float[] vector;
        lock (_gate)
        {
            if (!_places.TryGetValue(photo, out var place)) return null;
            vector = [.. _values.AsSpan(place * Size, Size).ToArray().Select(v => (float)v)];
        }
        var found = Best(vector, null, LeastAlike);
        found.Remove(photo);
        return found;
    }

    private List<long> Best(ReadOnlySpan<float> vector, IEnumerable<long>? among, float cutoff)
    {
        var target = MemoryMarshal.Cast<byte, sbyte>(Pack(vector));
        var norm = Norm(target);
        var found = new List<(long Id, float Score)>();
        lock (_gate)
            foreach (var id in among ?? _places.Keys)
            {
                var score = _places.TryGetValue(id, out var place) ? Dot(target, _values.AsSpan(place * Size, Size)) * norm * _norms[place] : float.NegativeInfinity;
                if (score >= cutoff) found.Add((id, score));
            }
        return [.. found.OrderByDescending(f => f.Score).Select(f => f.Id)];
    }

    /// <summary>
    /// Alcune parole, come un nome di file, somigliano un po' a qualsiasi foto. Il confronto con foto di riferimento,
    /// uguali per tutti, alza la soglia solo per quelle, qualunque cosa ci sia nella libreria.
    /// </summary>
    internal static float Cutoff(ReadOnlySpan<float> phrase)
    {
        var target = MemoryMarshal.Cast<byte, sbyte>(Pack(phrase));
        var norm = Norm(target);
        var scores = new double[Reference.Length / Size];
        for (var i = 0; i < scores.Length; i++)
        {
            var one = Reference.AsSpan(i * Size, Size);
            scores[i] = Dot(target, one) * norm * Norm(one);
        }
        var mean = scores.Average();
        return Math.Max(LeastMatch, (float)(mean + LeastSpread * Math.Sqrt(scores.Average(s => (s - mean) * (s - mean)))));
    }

    private static float Norm(ReadOnlySpan<sbyte> vector) => Dot(vector, vector) is > 0 and var square ? 1 / MathF.Sqrt(square) : 0;

    private static int Dot(ReadOnlySpan<sbyte> a, ReadOnlySpan<sbyte> b)
    {
        var sum = Vector<int>.Zero;
        var i = 0;
        for (; i <= a.Length - Vector<sbyte>.Count; i += Vector<sbyte>.Count)
        {
            Vector.Widen(new Vector<sbyte>(a[i..]), out var aLow, out var aHigh);
            Vector.Widen(new Vector<sbyte>(b[i..]), out var bLow, out var bHigh);
            // Due prodotti di valori fino a 127 stanno in 16 bit con il segno: 2 × 16129 = 32258.
            Vector.Widen(aLow * bLow + aHigh * bHigh, out var low, out var high);
            sum += low + high;
        }
        var total = Vector.Sum(sum);
        for (; i < a.Length; i++) total += a[i] * b[i];
        return total;
    }

    private static sbyte[] LoadReference()
    {
        using var stream = typeof(VisualIndex).Assembly.GetManifestResourceStream("riferimento.bin")!;
        var values = new sbyte[stream.Length];
        stream.ReadExactly(MemoryMarshal.AsBytes(values.AsSpan()));
        return values;
    }
}

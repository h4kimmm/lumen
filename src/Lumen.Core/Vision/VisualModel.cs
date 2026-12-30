using System.Runtime.InteropServices;
using Lumen.Core.Editing;
using Microsoft.ML.OnnxRuntime;
using Microsoft.Win32.SafeHandles;

namespace Lumen.Core.Vision;

/// <summary>
/// SigLIP 2: trasforma foto e frasi in vettori confrontabili tra loro, sul PC e senza rete.
/// Le due metà si caricano solo quando servono. I metodi si possono chiamare da thread diversi.
/// </summary>
public sealed class VisualModel(string directory) : IDisposable
{
    /// <summary>Cambia se cambia il modello: le foto analizzate con un altro si rifanno.</summary>
    public const int Version = 1;
    private const int Side = 224;
    private const string Output = "pooler_output";

    private readonly Lock _gate = new();
    private InferenceSession? _vision;
    private Text? _text;

    private string File(string name) => Path.Combine(directory, name);

    public bool IsPresent => new[] { "vista.onnx", "testo.onnx", "vocabolario.bin", "parole.model" }.All(f => System.IO.File.Exists(File(f)));

    /// <summary>Il vettore di una foto. Lavora solo nel thread di chi chiama, così la sua priorità vale davvero.</summary>
    public float[] Image(Pixels photo)
    {
        InferenceSession session;
        lock (_gate) session = _vision ??= Open("vista.onnx", threads: 1);
        using var input = OrtValue.CreateTensorValueFromMemory(Prepare(photo), [1, 3, Side, Side]);
        return Run(session, new() { [session.InputNames[0]] = input });
    }

    /// <summary>Il vettore di una frase, in italiano o in un'altra lingua.</summary>
    public float[] Phrase(string phrase)
    {
        lock (_gate) return (_text ??= new(this)).Read(phrase);
    }

    /// <summary>Libera la memoria della parte che guarda le foto, quando sono finite.</summary>
    public void CloseImages()
    {
        lock (_gate) { _vision?.Dispose(); _vision = null; }
    }

    private InferenceSession Open(string name, int threads)
    {
        using var options = new SessionOptions { IntraOpNumThreads = threads, InterOpNumThreads = 1, EnableCpuMemArena = false };
        // Senza questo i thread in attesa girano a vuoto e consumano il processore.
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        return new(File(name), options);
    }

    private static float[] Run(InferenceSession session, Dictionary<string, OrtValue> inputs)
    {
        using var run = new RunOptions();
        using var outputs = session.Run(run, inputs, [Output]);
        return outputs[0].GetTensorDataAsSpan<float>().ToArray();
    }

    /// <summary>224 × 224 pixel, tre piani, valori da -1 a 1. Le proporzioni non contano: il modello è stato addestrato così.</summary>
    internal static float[] Prepare(Pixels photo)
    {
        var small = Resize(photo);
        var result = new float[3 * Side * Side];
        for (var i = 0; i < Side * Side; i++)
            for (var c = 0; c < 3; c++) result[c * Side * Side + i] = small[i * 3 + 2 - c] / 127.5f - 1;
        return result;
    }

    /// <summary>Riduzione con filtro a triangolo largo quanto i pixel che si uniscono. La trasparenza diventa bianca.</summary>
    private static float[] Resize(Pixels photo)
    {
        var rows = new float[photo.Height * Side * 3];
        var across = Weights(photo.Width);
        for (var y = 0; y < photo.Height; y++)
            for (var x = 0; x < Side; x++)
            {
                var (first, weights) = across[x];
                float b = 0, g = 0, r = 0;
                for (var k = 0; k < weights.Length; k++)
                {
                    var at = (y * photo.Width + first + k) * 4;
                    var (alpha, w) = (photo.Bgra[at + 3] / 255f, weights[k]);
                    var white = 255 * (1 - alpha);
                    b += w * (photo.Bgra[at] * alpha + white);
                    g += w * (photo.Bgra[at + 1] * alpha + white);
                    r += w * (photo.Bgra[at + 2] * alpha + white);
                }
                var to = (y * Side + x) * 3;
                (rows[to], rows[to + 1], rows[to + 2]) = (b, g, r);
            }
        var result = new float[Side * Side * 3];
        var down = Weights(photo.Height);
        for (var y = 0; y < Side; y++)
        {
            var (first, weights) = down[y];
            for (var k = 0; k < weights.Length; k++)
                for (var i = 0; i < Side * 3; i++) result[y * Side * 3 + i] += weights[k] * rows[(first + k) * Side * 3 + i];
        }
        return result;
    }

    private static (int First, float[] Weights)[] Weights(int length)
    {
        var scale = (double)length / Side;
        var reach = Math.Max(1, scale);
        return [.. Enumerable.Range(0, Side).Select(i =>
        {
            var center = (i + 0.5) * scale;
            var (first, last) = (Math.Max(0, (int)(center - reach + 0.5)), Math.Min(length, (int)(center + reach + 0.5)));
            var weights = Enumerable.Range(first, last - first).Select(k => Math.Max(0, 1 - Math.Abs(k + 0.5 - center) / reach)).ToArray();
            var sum = weights.Sum();
            return (first, weights.Select(w => (float)(w / sum)).ToArray());
        })];
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _vision?.Dispose();
            _text?.Dispose();
            (_vision, _text) = (null, null);
        }
    }

    /// <summary>La parte che legge le frasi. Il vocabolario pesa 200 MB: resta su disco e se ne leggono solo le righe che servono.</summary>
    private sealed class Text : IDisposable
    {
        private const int Header = 8;
        private readonly InferenceSession _session;
        private readonly TextTokens _tokens;
        private readonly SafeFileHandle _words;
        private readonly int _rows, _columns;

        public Text(VisualModel model)
        {
            using (var words = System.IO.File.OpenRead(model.File("parole.model"))) _tokens = new(words);
            _session = model.Open("testo.onnx", Math.Clamp(Environment.ProcessorCount / 2, 1, 4));
            _words = System.IO.File.OpenHandle(model.File("vocabolario.bin"), options: FileOptions.RandomAccess);
            Span<int> size = stackalloc int[2];
            RandomAccess.Read(_words, MemoryMarshal.AsBytes(size), 0);
            (_rows, _columns) = (size[0], size[1]);
        }

        public float[] Read(string phrase)
        {
            var ids = _tokens.Read(phrase);
            var words = new float[ids.Length * _columns];
            var row = new sbyte[_columns];
            Span<float> scale = stackalloc float[1];
            for (var i = 0; i < ids.Length; i++)
            {
                RandomAccess.Read(_words, MemoryMarshal.AsBytes(scale), Header + ids[i] * sizeof(float));
                RandomAccess.Read(_words, MemoryMarshal.AsBytes(row.AsSpan()), Header + (long)_rows * sizeof(float) + ids[i] * _columns);
                for (var c = 0; c < _columns; c++) words[i * _columns + c] = row[c] * scale[0];
            }
            using var numbers = OrtValue.CreateTensorValueFromMemory(ids, [1, ids.Length]);
            using var values = OrtValue.CreateTensorValueFromMemory(words, [1, ids.Length, _columns]);
            return Run(_session, _session.InputNames.ToDictionary(n => n, n => n == "input_ids" ? numbers : values));
        }

        public void Dispose() { _session.Dispose(); _words.Dispose(); }
    }
}

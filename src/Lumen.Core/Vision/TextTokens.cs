using Microsoft.ML.Tokenizers;

namespace Lumen.Core.Vision;

/// <summary>Trasforma una frase nei numeri che il modello conosce.</summary>
public sealed class TextTokens
{
    public const int Length = 64;
    private const int End = 1;
    // Oltre questa misura il modello non leggerebbe comunque nulla: si evita solo il lavoro inutile.
    private const int MaxText = 1000;
    private readonly Tokenizer _tokenizer;

    public TextTokens(Stream model) => _tokenizer = LlamaTokenizer.Create(model, addBeginOfSentence: false, addEndOfSentence: false);

    /// <summary>Sempre 64 numeri: le parole, la fine della frase e zeri.</summary>
    public long[] Read(string text)
    {
        text = text.ToLowerInvariant();
        if (text.Length > MaxText) text = text[..MaxText];
        var ids = new long[Length];
        var at = 0;
        foreach (var id in _tokenizer.EncodeToIds(text).Take(Length - 1)) ids[at++] = id;
        ids[at] = End;
        return ids;
    }
}

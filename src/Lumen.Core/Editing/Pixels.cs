namespace Lumen.Core.Editing;

/// <summary>Un'immagine in memoria: blu, verde, rosso e trasparenza, un byte ciascuno, in sRGB.</summary>
public sealed record Pixels(byte[] Bgra, int Width, int Height)
{
    public Pixels(int width, int height) : this(new byte[checked(width * height * 4)], width, height) { }
}

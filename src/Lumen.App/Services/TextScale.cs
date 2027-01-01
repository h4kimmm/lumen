using Windows.UI.ViewManagement;

namespace Lumen.App.Services;

/// <summary>"Dimensioni testo" di Windows, da 1 a 2,25. Serve dove LUMEN calcola da sé gli spazi attorno alle scritte.</summary>
public static class TextScale
{
    // L'avviso di cambiamento arriva solo finché questo oggetto esiste.
    private static readonly UISettings Settings = new();

    static TextScale() => Settings.TextScaleFactorChanged += (_, _) => Changed?.Invoke();

    public static double Factor => Settings.TextScaleFactor;
    /// <summary>Con questi caratteri due righe non entrano più nella barra del titolo.</summary>
    public static bool IsLarge => Factor > 1.4;

    /// <summary>Arriva fuori dal thread della finestra.</summary>
    public static event Action? Changed;
}

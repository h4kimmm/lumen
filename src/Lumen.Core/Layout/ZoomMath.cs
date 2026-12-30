namespace Lumen.Core.Layout;

/// <summary>Come la foto sta nell'area di visione: ingrandimento e posizione dell'angolo in alto a sinistra.</summary>
public readonly record struct ZoomState(double Zoom, double X, double Y);

/// <summary>Ingrandimento e spostamento di una foto, nelle misure dello schermo. 1 vuol dire un pixel della foto per pixel dello schermo.</summary>
public sealed record ZoomMath(double ImageWidth, double ImageHeight, double ViewWidth, double ViewHeight)
{
    private const double Closest = 8;

    /// <summary>Tutta la foto visibile. Una foto più piccola dell'area non viene ingrandita.</summary>
    public double FitZoom => ImageWidth <= 0 || ImageHeight <= 0 ? 1 : Math.Min(1, Math.Min(ViewWidth / ImageWidth, ViewHeight / ImageHeight));

    public ZoomState Fit() => Settle(new(FitZoom, 0, 0));

    public bool IsFit(ZoomState state) => state.Zoom <= FitZoom * 1.001;

    /// <summary>Cambia l'ingrandimento tenendo fermo il punto della foto sotto il puntatore.</summary>
    public ZoomState ZoomAt(ZoomState state, double zoom, double x, double y)
    {
        zoom = Math.Clamp(zoom, FitZoom, Math.Max(FitZoom, Closest));
        var ratio = zoom / state.Zoom;
        return Settle(new(zoom, x - (x - state.X) * ratio, y - (y - state.Y) * ratio));
    }

    /// <summary>Alterna tutta la foto e dimensione reale.</summary>
    public ZoomState Toggle(ZoomState state, double x, double y) => IsFit(state) ? ZoomAt(state, FitZoom < 1 ? 1 : 2, x, y) : Fit();

    public ZoomState Move(ZoomState state, double dx, double dy) => Settle(state with { X = state.X + dx, Y = state.Y + dy });

    /// <summary>Mai bordi vuoti: se la foto è più piccola dell'area sta al centro, altrimenti la copre.</summary>
    private ZoomState Settle(ZoomState state) => state with
    {
        X = Along(state.X, ImageWidth * state.Zoom, ViewWidth),
        Y = Along(state.Y, ImageHeight * state.Zoom, ViewHeight),
    };

    private static double Along(double at, double size, double view) => size <= view ? (view - size) / 2 : Math.Clamp(at, view - size, 0);
}

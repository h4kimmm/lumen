namespace Lumen.Core.Editing;

[Flags]
public enum CropSide { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, All = 15 }

/// <summary>Come si muove il riquadro di ritaglio. Le proporzioni sono larghezza su altezza, in pixel.</summary>
public static class CropMath
{
    /// <summary>Il riquadro più grande con queste proporzioni, attorno al centro di quello attuale.</summary>
    /// <param name="photoRatio">Proporzioni della foto intera.</param>
    public static CropRect Fit(CropRect crop, double ratio, double photoRatio)
    {
        // In parti della foto le proporzioni cambiano: metà larghezza e metà altezza non sono lunghe uguali.
        var part = ratio / photoRatio;
        var (width, height) = part >= 1 ? (1.0, 1 / part) : (part, 1.0);
        var x = Math.Clamp(crop.X + crop.Width / 2 - width / 2, 0, 1 - width);
        var y = Math.Clamp(crop.Y + crop.Height / 2 - height / 2, 0, 1 - height);
        return new(x, y, width, height);
    }

    /// <summary>Trascina il riquadro intero, un lato o un angolo, restando dentro la foto.</summary>
    /// <param name="dx">Spostamento in parti della larghezza della foto.</param>
    /// <param name="part">Larghezza su altezza del riquadro, in parti della foto; null se è libero.</param>
    public static CropRect Drag(CropRect start, CropSide side, double dx, double dy, double minWidth, double minHeight, double? part = null)
    {
        if (side == CropSide.All)
            return start with { X = Math.Clamp(start.X + dx, 0, 1 - start.Width), Y = Math.Clamp(start.Y + dy, 0, 1 - start.Height) };

        double left = start.X, top = start.Y, right = start.X + start.Width, bottom = start.Y + start.Height;
        (minWidth, minHeight) = (Math.Min(minWidth, start.Width), Math.Min(minHeight, start.Height));
        if (side.HasFlag(CropSide.Left)) left = Math.Clamp(left + dx, 0, right - minWidth);
        if (side.HasFlag(CropSide.Right)) right = Math.Clamp(right + dx, left + minWidth, 1);
        if (side.HasFlag(CropSide.Top)) top = Math.Clamp(top + dy, 0, bottom - minHeight);
        if (side.HasFlag(CropSide.Bottom)) bottom = Math.Clamp(bottom + dy, top + minHeight, 1);
        if (part is not { } p) return new(left, top, right - left, bottom - top);

        // Con proporzioni fisse comanda il lato mosso di più, e si resta nello spazio che c'è.
        var horizontal = (side & (CropSide.Left | CropSide.Right)) != 0;
        var vertical = (side & (CropSide.Top | CropSide.Bottom)) != 0;
        var width = horizontal && vertical ? Math.Max(right - left, (bottom - top) * p) : horizontal ? right - left : (bottom - top) * p;
        var (centerX, centerY) = (start.X + start.Width / 2, start.Y + start.Height / 2);
        var roomX = side.HasFlag(CropSide.Left) ? start.X + start.Width : side.HasFlag(CropSide.Right) ? 1 - start.X : 2 * Math.Min(centerX, 1 - centerX);
        var roomY = side.HasFlag(CropSide.Top) ? start.Y + start.Height : side.HasFlag(CropSide.Bottom) ? 1 - start.Y : 2 * Math.Min(centerY, 1 - centerY);
        width = Math.Min(Math.Max(width, Math.Max(minWidth, minHeight * p)), Math.Min(roomX, roomY * p));
        var height = width / p;
        var x = side.HasFlag(CropSide.Left) ? start.X + start.Width - width : side.HasFlag(CropSide.Right) ? start.X : centerX - width / 2;
        var y = side.HasFlag(CropSide.Top) ? start.Y + start.Height - height : side.HasFlag(CropSide.Bottom) ? start.Y : centerY - height / 2;
        return new(Math.Max(0, x), Math.Max(0, y), width, height);
    }
}

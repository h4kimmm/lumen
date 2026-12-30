using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Controls;

/// <summary>Riempie il proprio spazio con un'immagine, girata di quarti di giro. Il file resta com'è.</summary>
public sealed partial class TurnedImage : Canvas
{
    private readonly RotateTransform _turn = new();

    public Image Image { get; }

    public TurnedImage()
    {
        // Un Canvas non ritaglia: l'immagine ha le misure scambiate finché la rotazione non la rimette al suo posto.
        Image = new Image { Stretch = Stretch.UniformToFill, RenderTransform = _turn, RenderTransformOrigin = new(0.5, 0.5) };
        Children.Add(Image);
        SizeChanged += (_, _) => Place();
    }

    public int Turn
    {
        get => (int)_turn.Angle;
        set { _turn.Angle = value; Place(); }
    }

    private void Place()
    {
        var (width, height) = Turn % 180 == 0 ? (ActualWidth, ActualHeight) : (ActualHeight, ActualWidth);
        (Image.Width, Image.Height) = (width, height);
        SetLeft(Image, (ActualWidth - width) / 2);
        SetTop(Image, (ActualHeight - height) / 2);
    }
}

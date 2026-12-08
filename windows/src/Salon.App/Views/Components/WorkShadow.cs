using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace Salon.App.Views.Components;

/// <summary>The shadow of a work in the UI (Theme.Elevation.WorkShadow): 0 1 2 at 22 % and 0 6 18 at 14 %,
/// drawn with composition drop shadows into a host element that lies under the image at the same size.</summary>
internal sealed class WorkShadow
{
    private readonly Image _image;
    private readonly ContainerVisual _container;
    private readonly SpriteVisual _near;
    private readonly SpriteVisual _far;
    private readonly DropShadow _nearShadow;
    private readonly DropShadow _farShadow;

    private WorkShadow(FrameworkElement host, Image image)
    {
        _image = image;
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        _farShadow = Shadow(compositor, offsetY: 6, blur: 18, opacity: 0.14f);
        _nearShadow = Shadow(compositor, offsetY: 1, blur: 2, opacity: 0.22f);
        _far = compositor.CreateSpriteVisual();
        _far.Shadow = _farShadow;
        _near = compositor.CreateSpriteVisual();
        _near.Shadow = _nearShadow;
        _container = compositor.CreateContainerVisual();
        _container.Children.InsertAtTop(_far);
        _container.Children.InsertAtTop(_near);
        ElementCompositionPreview.SetElementChildVisual(host, _container);

        image.SizeChanged += (_, _) => Update();
        image.ImageOpened += (_, _) => Update();
        Update();
    }

    /// <summary>Draws the work shadow of <paramref name="image"/> into <paramref name="host"/>.</summary>
    public static void Attach(FrameworkElement host, Image image) => _ = new WorkShadow(host, image);

    private void Update()
    {
        var size = new Vector2((float)_image.ActualWidth, (float)_image.ActualHeight);
        _container.Size = size;
        _near.Size = size;
        _far.Size = size;
        var visible = _image.Source is not null && size.X > 0 && size.Y > 0;
        _container.IsVisible = visible;
        if (!visible) return;
        var mask = _image.GetAlphaMask();
        _nearShadow.Mask = mask;
        _farShadow.Mask = mask;
    }

    private static DropShadow Shadow(Compositor compositor, float offsetY, float blur, float opacity)
    {
        var shadow = compositor.CreateDropShadow();
        shadow.Color = Colors.Black;
        shadow.Opacity = opacity;
        shadow.BlurRadius = blur;
        shadow.Offset = new Vector3(0, offsetY, 0);
        return shadow;
    }
}

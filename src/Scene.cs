using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace BlackHole;

/// <summary>Everything shown on one screen.</summary>
public sealed class Scene
{
    private readonly BlackHoleEffect _background, _overlay;
    private readonly Image _before;
    private readonly Model3DGroup _models = new();
    private readonly List<FlyingObject> _flying = [];

    public Grid View { get; } = new() { Background = Brushes.Black };
    /// <summary>When the last object has been swallowed.</summary>
    public double ObjectsEnd { get; }

    public Scene(System.Drawing.Rectangle screen, Pixels before, Pixels wallpaper, IEnumerable<DesktopObject> objects, byte[] background, byte[] overlay)
    {
        double aspect = (double)screen.Width / screen.Height;
        _background = new BlackHoleEffect(background, aspect);
        _overlay = new BlackHoleEffect(overlay, aspect);
        _before = new Image { Source = before.ToBitmap(), Stretch = Stretch.Fill };

        // One unit in the 3D view is one screen pixel, seen straight from the front.
        var viewport = new Viewport3D
        {
            Camera = new OrthographicCamera(new Point3D(0, 0, 1000), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), screen.Width) { NearPlaneDistance = 1, FarPlaneDistance = 2000 },
            IsHitTestVisible = false,
        };
        _models.Children.Add(new AmbientLight(Colors.White));
        viewport.Children.Add(new ModelVisual3D { Content = _models });

        var random = new Random();
        var size = new Size(screen.Width, screen.Height);
        double reach = Math.Sqrt(size.Width * size.Width + size.Height * size.Height) / 2;
        var list = objects.ToList();
        int windowsLeft = list.Count(o => o.Kind == Kind.Window);
        double windowGap = windowsLeft > 6 ? 1.8 / windowsLeft : 0.3;
        double depth = 0;
        foreach (DesktopObject item in list)
        {
            var area = new Rect(item.Area.X - screen.X, item.Area.Y - screen.Y, item.Area.Width, item.Area.Height);
            double away = new Vector(area.X + area.Width / 2 - size.Width / 2, area.Y + area.Height / 2 - size.Height / 2).Length / reach;
            // Windows go first, front to back. Icons follow, nearest first. Boxes and the bar go once they are empty.
            (double start, double length) = item.Kind switch
            {
                Kind.Window => (0.9 + windowGap * --windowsLeft, 1.8),
                Kind.Icon => (1.5 + 1.9 * away + random.NextDouble() * 0.5, 1.4),
                Kind.BarButton => (1.9 + 1.2 * away + random.NextDouble() * 0.5, 1.4),
                Kind.Gadget => (2.4 + 0.9 * random.NextDouble(), 1.5),
                Kind.Panel => (3.5 + 0.5 * random.NextDouble(), 1.4),
                _ => (3.7, 1.5),
            };
            var flying = new FlyingObject(item, area, size, depth += 0.5, start, length, random);
            _flying.Add(flying);
            _models.Children.Add(flying.Model);
        }
        ObjectsEnd = _flying.Count == 0 ? 1.5 : _flying.Max(f => f.End);

        View.Children.Add(new Image { Source = wallpaper.ToBitmap(), Stretch = Stretch.Fill, Effect = _background });
        View.Children.Add(viewport);
        View.Children.Add(_before);
        View.Children.Add(new Rectangle { Fill = Brushes.Transparent, Effect = _overlay });
    }

    public void Update(HoleState state)
    {
        _background.Update(state);
        _overlay.Update(state);
        // The real picture fades into the separate pieces, so there is no visible jump.
        _before.Opacity = Math.Clamp(1 - state.Time / 0.4, 0, 1);
        if (_before.Opacity == 0) _before.Visibility = Visibility.Collapsed;
        for (int i = _flying.Count - 1; i >= 0; i--)
        {
            if (_flying[i].Update(state.Time)) continue;
            _models.Children.Remove(_flying[i].Model);
            _flying.RemoveAt(i);
        }
    }
}

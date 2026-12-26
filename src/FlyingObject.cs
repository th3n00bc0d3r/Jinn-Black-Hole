using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace BlackHole;

/// <summary>
/// One desktop object as a flexible sheet. Every corner is pulled towards the hole on its own,
/// and the nearest part goes first, so the object stretches as it falls in.
/// </summary>
public sealed class FlyingObject
{
    private const double Lead = 0.35;

    private readonly Point[] _home; // relative to the hole, in pixels
    private readonly Point _center;
    private readonly double _nearest, _screenHeight, _depth, _spin, _swirl, _start, _length;
    private readonly bool _small;
    private readonly MeshGeometry3D _mesh = new();
    private bool _placed;

    public GeometryModel3D Model { get; }
    public double End { get; }

    public FlyingObject(DesktopObject source, Rect area, Size screen, double depth, double start, double length, Random random)
    {
        (_depth, _start, _length, _screenHeight) = (depth, start, length, screen.Height);
        _small = source.Kind is Kind.Icon or Kind.BarButton or Kind.Gadget;
        _swirl = 1.4 + random.NextDouble() * 0.6;
        double wildness = source.Kind switch { Kind.Icon or Kind.BarButton => 4, Kind.Window => 0.7, Kind.Bar => 0.1, _ => 1.4 };
        _spin = (random.NextDouble() * 2 - 1) * wildness;

        int columns = Math.Clamp((int)(area.Width / 45), 3, 36), rows = Math.Clamp((int)(area.Height / 45), 3, 24);
        _home = new Point[(columns + 1) * (rows + 1)];
        var texture = new PointCollection(_home.Length);
        var triangles = new Int32Collection(columns * rows * 6);
        for (int y = 0, i = 0; y <= rows; y++)
            for (int x = 0; x <= columns; x++, i++)
            {
                double u = (double)x / columns, v = (double)y / rows;
                texture.Add(new Point(u, v));
                _home[i] = new Point(area.X + u * area.Width - screen.Width / 2, area.Y + v * area.Height - screen.Height / 2);
                if (x == columns || y == rows) continue;
                foreach (int corner in new[] { i, i + columns + 1, i + 1, i + 1, i + columns + 1, i + columns + 2 }) triangles.Add(corner);
            }
        _mesh.TextureCoordinates = texture;
        _mesh.TriangleIndices = triangles;
        _center = new Point(area.X + area.Width / 2 - screen.Width / 2, area.Y + area.Height / 2 - screen.Height / 2);
        _nearest = _home.Min(p => ((Vector)p).Length);
        End = start + length * (1 + Lead * (_home.Max(p => ((Vector)p).Length) - _nearest) / screen.Height * 1.1) + 0.05;

        var material = new DiffuseMaterial(new ImageBrush(source.Picture.ToBitmap()) { Stretch = Stretch.Fill });
        Model = new GeometryModel3D(_mesh, material) { BackMaterial = material };
        Update(0);
    }

    /// <summary>Returns false once the object is gone.</summary>
    public bool Update(double t)
    {
        if (t >= End) return false;
        double wait = t - _start;
        if (wait < -0.5 && _placed) return true; // still at rest

        double fall = Math.Clamp(wait / _length, 0, 1);
        double loosen = Math.Clamp((wait + 0.5) / 0.5, 0, 1) * Math.Clamp(1 - fall * 3, 0, 1);
        double shakeX = Math.Sin(t * 71 + _swirl * 40) * 2.2 * loosen, shakeY = Math.Cos(t * 83 + _spin * 30) * 2.2 * loosen;
        double lift = 1 + 0.07 * Math.Clamp((wait + 0.2) / 0.4, 0, 1);
        (double sin, double cos) = Math.SinCos(_spin * fall * fall);

        var points = new Point3DCollection(_home.Length);
        if (_small)
        {
            // Small things keep their size while they fly, then are drawn out into a thin strand near the hole.
            double left = 1 - Math.Pow(fall, 2.4);
            (double os, double oc) = Math.SinCos(_swirl * Math.Pow(fall, 1.7));
            double cx = (_center.X * oc - _center.Y * os) * left, cy = (_center.X * os + _center.Y * oc) * left;
            double size = lift * Math.Pow(left, 0.35);
            double stretch = 1 + 2.2 * Math.Pow(fall, 5);
            double away = Math.Max(1, Math.Sqrt(cx * cx + cy * cy)), rx = cx / away, ry = cy / away;
            foreach (Point home in _home)
            {
                double lx = (home.X - _center.X) * size, ly = (home.Y - _center.Y) * size;
                double x = lx * cos - ly * sin, y = lx * sin + ly * cos;
                double along = (x * rx + y * ry) * stretch, across = (-x * ry + y * rx) / stretch;
                points.Add(new Point3D(cx + along * rx - across * ry + shakeX, -(cy + along * ry + across * rx + shakeY), _depth));
            }
            points.Freeze();
            _mesh.Positions = points;
            _placed = true;
            return fall < 1;
        }

        foreach (Point home in _home)
        {
            double lx = (home.X - _center.X) * lift, ly = (home.Y - _center.Y) * lift;
            double x = _center.X + lx * cos - ly * sin + shakeX, y = _center.Y + lx * sin + ly * cos + shakeY;

            double distance = Math.Sqrt(x * x + y * y);
            double late = Math.Max(0, distance - _nearest) / _screenHeight * Lead;
            double pull = Math.Clamp(fall == 0 ? 0 : wait / _length - late, 0, 1);
            double keep = 1 - Math.Pow(pull, 2.6);
            (double s, double c) = Math.SinCos(_swirl * Math.Pow(pull, 1.7));
            points.Add(new Point3D((x * c - y * s) * keep, -(x * s + y * c) * keep, _depth));
        }
        points.Freeze();
        _mesh.Positions = points;
        _placed = true;
        return true;
    }
}

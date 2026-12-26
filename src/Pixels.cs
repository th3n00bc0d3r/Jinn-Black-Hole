using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Drawing.Rectangle;

namespace BlackHole;

/// <summary>A picture as premultiplied BGRA numbers.</summary>
public sealed class Pixels(int width, int height, int[]? data = null)
{
    public readonly int Width = width, Height = height;
    public readonly int[] Data = data ?? new int[width * height];

    public int this[int x, int y]
    {
        get => Data[y * Width + x];
        set => Data[y * Width + x] = value;
    }

    public static Pixels From(System.Drawing.Bitmap bitmap)
    {
        var pixels = new Pixels(bitmap.Width, bitmap.Height);
        var bits = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try { Marshal.Copy(bits.Scan0, pixels.Data, 0, pixels.Data.Length); }
        finally { bitmap.UnlockBits(bits); }
        return pixels;
    }

    public Pixels Opaque()
    {
        for (int i = 0; i < Data.Length; i++) Data[i] |= unchecked((int)0xFF000000);
        return this;
    }

    public Pixels Crop(Rectangle area)
    {
        var result = new Pixels(area.Width, area.Height);
        for (int y = 0; y < area.Height; y++)
            Array.Copy(Data, (area.Y + y) * Width + area.X, result.Data, y * area.Width, area.Width);
        return result;
    }

    public BitmapSource ToBitmap()
    {
        BitmapSource source = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, Data, Width * 4);
        source.Freeze();
        return source;
    }

    public static int Channel(int color, int shift) => (color >> shift) & 0xFF;

    public static int Mix(int a, int b, double t)
    {
        int result = 0;
        for (int shift = 0; shift < 32; shift += 8)
            result |= (int)Math.Round(Channel(a, shift) * (1 - t) + Channel(b, shift) * t) << shift;
        return result;
    }

    public static int Difference(int a, int b)
    {
        int most = 0;
        for (int shift = 0; shift < 32; shift += 8) most = Math.Max(most, Math.Abs(Channel(a, shift) - Channel(b, shift)));
        return most;
    }

    /// <summary>
    /// Cuts an object off its smooth backing (a group box, the taskbar or nothing at all).
    /// The backing is guessed from the edges, and is repaired in this picture.
    /// Returns null if there is nothing visible in the area.
    /// </summary>
    public Pixels? Lift(Rectangle area, bool vertical)
    {
        area.Intersect(new Rectangle(0, 0, Width, Height));
        if (area.Width < 8 || area.Height < 8) return null;
        var lifted = new Pixels(area.Width, area.Height);
        int visible = 0;
        int right = area.Right - 1, bottom = area.Bottom - 1;
        for (int y = area.Top; y <= bottom; y++)
        {
            int first = this[area.Left, y], last = this[right, y];
            for (int x = area.Left; x <= right; x++)
            {
                int back = vertical
                    ? this[x, area.Top]
                    : Mix(first, last, (x - area.Left) / (double)(area.Width - 1));
                int color = this[x, y];
                double keep = Math.Clamp((Difference(color, back) - 8) / 28.0, 0, 1);
                if (keep <= 0) continue;
                lifted[x - area.Left, y - area.Top] = Mix(0, color, keep);
                if (keep > 0.5) visible++;
                if (!vertical || y > area.Top) this[x, y] = back;
            }
        }
        return visible >= 40 ? lifted : null;
    }
}

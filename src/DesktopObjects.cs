using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Bitmap = System.Drawing.Bitmap;
using Graphics = System.Drawing.Graphics;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace BlackHole;

public enum Kind { Panel, Icon, Gadget, Window, Bar, BarButton }

/// <summary>One thing on the desktop. Area is in screen pixels.</summary>
public sealed record DesktopObject(Kind Kind, Rectangle Area, Pixels Picture);

/// <summary>Takes the desktop apart into icons, group boxes, windows and taskbar buttons. Nothing on the real desktop changes.</summary>
public static class DesktopObjects
{
    public static List<DesktopObject> Find(Pixels screen, Rectangle all, Func<Rectangle, Pixels> wallpaper)
    {
        var objects = new List<DesktopObject>();
        // The desktop with its icons, but without any windows over it.
        Pixels? bare = null;
        Rectangle barePlace = default;
        Attempt(() => AddDesktop(objects, wallpaper, out bare, out barePlace));
        Attempt(() => AddWindows(objects, screen, all, bare, barePlace));
        Attempt(() => AddTaskbars(objects, screen, all));
        return objects;

        // One part failing must not lose the rest.
        static void Attempt(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is ExternalException or ArgumentException or InvalidOperationException or IndexOutOfRangeException) { }
        }
    }

    // --- Icons and group boxes -------------------------------------------------------------

    private static void AddDesktop(List<DesktopObject> objects, Func<Rectangle, Pixels> wallpaper, out Pixels? full, out Rectangle fullPlace)
    {
        IntPtr desktop = FindWindowEx(0, 0, "Progman", null);
        IntPtr view = FindWindowEx(desktop, 0, "SHELLDLL_DefView", null);
        for (IntPtr worker = 0; view == 0 && (worker = FindWindowEx(0, worker, "WorkerW", null)) != 0;)
        {
            view = FindWindowEx(worker, 0, "SHELLDLL_DefView", null);
            if (view != 0) desktop = worker;
        }
        full = Print(desktop, out fullPlace);
        IntPtr list = FindWindowEx(view, 0, "SysListView32", null);
        if (list == 0 || !IsWindowVisible(list)) return;

        // "layer" is icons on black, "full" is icons on the wallpaper. Comparing them gives the transparency.
        Pixels? layer = Print(view, out Rectangle place);
        Pixels? whole = full;
        if (layer == null || whole == null || place != fullPlace) return;
        Pixels paper = wallpaper(place);
        Parallel.For(0, layer.Data.Length, i =>
        {
            int l = layer.Data[i] & 0xFFFFFF, f = whole.Data[i], w = paper.Data[i];
            int shift = 0;
            if (Pixels.Channel(w, 8) > Pixels.Channel(w, shift)) shift = 8;
            if (Pixels.Channel(w, 16) > Pixels.Channel(w, shift)) shift = 16;
            double through = (Pixels.Channel(f, shift) - Pixels.Channel(l, shift)) / Math.Max(1.0, Pixels.Channel(w, shift));
            double alpha = Math.Clamp(1 - through, 0, 1);
            if (l == 0 && alpha < 0.15) alpha = 0;
            int a = Math.Max((int)(alpha * 255), Math.Max(l & 0xFF, Math.Max((l >> 8) & 0xFF, l >> 16)));
            if (l == 0 && alpha == 0) a = 0;
            layer.Data[i] = l | (a << 24);
        });

        var icons = new List<DesktopObject>();
        foreach (Rectangle item in IconAreas(list))
            if (layer.Lift(item, vertical: false) is Pixels picture)
                icons.Add(new DesktopObject(Kind.Icon, Move(Rectangle.Intersect(item, new Rectangle(0, 0, layer.Width, layer.Height)), place.Location), picture));

        // What is left is the group boxes. Each separate one becomes an object.
        foreach (Rectangle box in Islands(layer))
            objects.Add(new DesktopObject(Kind.Panel, Move(box, place.Location), layer.Crop(box)));
        objects.AddRange(icons);
    }

    private static List<Rectangle> IconAreas(IntPtr list)
    {
        const int getCount = 0x1004, getItemRect = 0x100E;
        var areas = new List<Rectangle>();
        GetWindowThreadProcessId(list, out uint process);
        IntPtr handle = OpenProcess(0x38, false, process);
        if (handle == 0) return areas;
        IntPtr memory = VirtualAllocEx(handle, 0, 16, 0x3000, 4);
        try
        {
            int count = (int)SendMessage(list, getCount, 0, 0);
            var box = new int[4];
            for (int i = 0; memory != 0 && i < count; i++)
            {
                box[0] = 0; // whole item: picture and label
                if (!WriteProcessMemory(handle, memory, box, 16, 0) || SendMessage(list, getItemRect, i, memory) == 0
                    || !ReadProcessMemory(handle, memory, box, 16, 0)) continue;
                areas.Add(Rectangle.FromLTRB(box[0], box[1], box[2], box[3]));
            }
        }
        finally
        {
            if (memory != 0) VirtualFreeEx(handle, memory, 0, 0x8000);
            CloseHandle(handle);
        }
        return areas;
    }

    private static List<Rectangle> Islands(Pixels layer)
    {
        const int cell = 4;
        int columns = layer.Width / cell, rows = layer.Height / cell;
        var used = new bool[columns * rows];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
                used[y * columns + x] = (uint)layer[x * cell + 1, y * cell + 1] >> 24 > 60;

        var result = new List<Rectangle>();
        var queue = new Queue<int>();
        for (int start = 0; start < used.Length; start++)
        {
            if (!used[start]) continue;
            int left = columns, top = rows, right = 0, bottom = 0, size = 0;
            used[start] = false;
            queue.Enqueue(start);
            while (queue.TryDequeue(out int at))
            {
                int x = at % columns, y = at / columns;
                (left, top, right, bottom, size) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y), size + 1);
                if (x > 0) Visit(at - 1);
                if (x < columns - 1) Visit(at + 1);
                if (y > 0) Visit(at - columns);
                if (y < rows - 1) Visit(at + columns);
            }
            if (size < 150) continue;
            result.Add(Rectangle.Intersect(new Rectangle(0, 0, layer.Width, layer.Height),
                Rectangle.FromLTRB((left - 1) * cell, (top - 1) * cell, (right + 2) * cell, (bottom + 2) * cell)));
        }
        return result;

        void Visit(int at)
        {
            if (!used[at]) return;
            used[at] = false;
            queue.Enqueue(at);
        }
    }

    // --- Windows ---------------------------------------------------------------------------

    private static void AddWindows(List<DesktopObject> objects, Pixels screen, Rectangle all, Pixels? bare, Rectangle barePlace)
    {
        var handles = new List<IntPtr>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window) || IsHungAppWindow(window)) return true;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var name = new StringBuilder(64);
            GetClassName(window, name, 64);
            if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            long style = GetWindowLongPtr(window, -20);
            if ((style & 0x80020) == 0x80020) return true; // click-through overlays
            handles.Add(window);
            return true;
        }, 0);

        // Ask all windows for their picture at once, and do not wait long for a slow one.
        Rectangle[] frames = handles.Select(Frame).ToArray();
        var tasks = handles.Select((h, i) => Task.Run(() =>
            GadgetFromScreen(h, frames[i], frames[..i], screen, all, bare, barePlace, mayBeCovered: false)
            ?? WindowObject(h, frames[i], screen, all)
            ?? GadgetFromScreen(h, frames[i], frames[..i], screen, all, bare, barePlace, mayBeCovered: true))).ToArray();
        Task.WaitAll(tasks, 1500);
        // Windows come front to back. The front one must be drawn last.
        foreach (Task<DesktopObject?> task in tasks.Reverse())
            if (task.IsCompletedSuccessfully && task.Result != null) objects.Add(task.Result);
    }

    private static bool IsLayered(IntPtr window) => (GetWindowLongPtr(window, -20) & 0x80000) != 0;

    /// <summary>The visible frame, without the invisible border Windows adds for resizing.</summary>
    private static Rectangle Frame(IntPtr window)
    {
        if (DwmGetWindowAttribute(window, 9, out Rect frame, 16) != 0) GetWindowRect(window, out frame);
        return Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
    }

    /// <summary>
    /// Gauges and widgets are partly see-through, so they are cut out of the screen picture: whatever differs
    /// from the bare desktop belongs to them. A covered part cannot be seen, so it gets the widget's own average color.
    /// </summary>
    private static DesktopObject? GadgetFromScreen(IntPtr window, Rectangle area, Rectangle[] above, Pixels screen, Rectangle all, Pixels? bare, Rectangle barePlace, bool mayBeCovered)
    {
        if (bare == null || !IsLayered(window)) return null;
        area.Intersect(all);
        area.Intersect(barePlace);
        if (area.Width < 30 || area.Height < 30) return null;
        Rectangle[] covers = above.Select(r => Rectangle.Intersect(r, area)).Where(r => r.Width > 0 && r.Height > 0).ToArray();
        long covered = covers.Sum(r => (long)r.Width * r.Height), size = (long)area.Width * area.Height;
        if (covered * 50 > size && !mayBeCovered) return null;

        Pixels picture = screen.Crop(Move(area, new Point(-all.X, -all.Y)));
        int visible = 0;
        long blue = 0, green = 0, red = 0;
        for (int y = 0; y < area.Height; y++)
            for (int x = 0; x < area.Width; x++)
            {
                if (covers.Any(r => r.Contains(area.X + x, area.Y + y))) continue;
                int under = bare[area.X - barePlace.X + x, area.Y - barePlace.Y + y] | unchecked((int)0xFF000000);
                double keep = Math.Clamp((Pixels.Difference(picture[x, y], under) - 4) / 12.0, 0, 1);
                if (keep > 0.5)
                {
                    visible++;
                    blue += Pixels.Channel(picture[x, y], 0);
                    green += Pixels.Channel(picture[x, y], 8);
                    red += Pixels.Channel(picture[x, y], 16);
                }
                if (keep < 1) picture[x, y] = Pixels.Mix(0, picture[x, y], keep);
            }
        if (visible < 40) return null;
        int average = unchecked((int)0xFF000000) | (int)(red / visible) << 16 | (int)(green / visible) << 8 | (int)(blue / visible);
        foreach (Rectangle cover in covers)
            for (int y = cover.Top - area.Y; y < cover.Bottom - area.Y; y++)
                for (int x = cover.Left - area.X; x < cover.Right - area.X; x++)
                    picture[x, y] = average;
        return visible * 10L < size ? null : new DesktopObject(Kind.Gadget, area, picture);
    }

    private static DesktopObject? WindowObject(IntPtr window, Rectangle area, Pixels screen, Rectangle all)
    {
        if (area.Width < 30 || area.Height < 30 || !area.IntersectsWith(all)) return null;
        bool layered = IsLayered(window);

        Pixels? picture = Print(window, out Rectangle whole);
        if (picture != null)
        {
            area.Intersect(whole);
            picture = picture.Crop(Move(area, new Point(-whole.X, -whole.Y)));
            if (picture.Data.All(p => (p & 0xFFFFFF) == 0)) picture = null;
        }
        if (picture == null)
        {
            // The window did not draw itself for us, so use what is on the screen.
            area.Intersect(all);
            if (layered || area.Width < 30 || area.Height < 30) return null;
            picture = screen.Crop(Move(area, new Point(-all.X, -all.Y)));
        }

        if (layered)
        {
            for (int i = 0; i < picture.Data.Length; i++)
                picture.Data[i] = (picture.Data[i] & 0xFFFFFF) == 0 ? 0 : picture.Data[i] | unchecked((int)0xFF000000);
        }
        else
        {
            RoundCorners(picture.Opaque(), IsZoomed(window) ? 0 : 10);
        }
        return new DesktopObject(layered ? Kind.Gadget : Kind.Window, area, picture);
    }

    private static void RoundCorners(Pixels picture, int radius)
    {
        for (int y = 0; y < radius; y++)
            for (int x = 0; x < radius; x++)
            {
                double distance = Math.Sqrt(Math.Pow(radius - x - 0.5, 2) + Math.Pow(radius - y - 0.5, 2));
                double keep = Math.Clamp(radius - distance + 0.5, 0, 1);
                if (keep >= 1) continue;
                foreach ((int px, int py) in new[] { (x, y), (picture.Width - 1 - x, y), (x, picture.Height - 1 - y), (picture.Width - 1 - x, picture.Height - 1 - y) })
                    picture[px, py] = Pixels.Mix(0, picture[px, py], keep);
            }
    }

    // --- Taskbar ---------------------------------------------------------------------------

    private static void AddTaskbars(List<DesktopObject> objects, Pixels screen, Rectangle all)
    {
        var bars = new List<IntPtr> { FindWindowEx(0, 0, "Shell_TrayWnd", null) };
        for (IntPtr next = 0; (next = FindWindowEx(0, next, "Shell_SecondaryTrayWnd", null)) != 0;) bars.Add(next);
        foreach (IntPtr window in bars.Where(b => b != 0 && IsWindowVisible(b)))
        {
            GetWindowRect(window, out Rect r);
            Rectangle area = Rectangle.Intersect(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), all);
            if (area.Width < 200 || area.Height < 20) continue; // hidden or upright bar
            Pixels bar = screen.Crop(Move(area, new Point(-all.X, -all.Y))).Opaque();

            const int top = 3;
            var busy = new bool[area.Width];
            for (int x = 0; x < area.Width; x++)
                for (int y = top; y < area.Height - 2 && !busy[x]; y++)
                    busy[x] = Pixels.Difference(bar[x, y], bar[x, top]) > 30;

            var buttons = new List<DesktopObject>();
            for (int x = 0; x < area.Width; x++)
            {
                if (!busy[x]) continue;
                int end = x;
                for (int look = x; look < area.Width && look - end < 12; look++) if (busy[look]) end = look;
                Rectangle spot = Rectangle.Intersect(Rectangle.FromLTRB(x - 3, top, end + 4, area.Height - 1), new Rectangle(0, 0, area.Width, area.Height));
                if (bar.Lift(spot, vertical: true) is Pixels picture)
                    buttons.Add(new DesktopObject(Kind.BarButton, Move(spot, area.Location), picture));
                x = end;
            }
            objects.Add(new DesktopObject(Kind.Bar, area, bar));
            objects.AddRange(buttons);
        }
    }

    // --- Wallpaper and helpers ---------------------------------------------------------------

    /// <summary>The wallpaper without icons, for one screen.</summary>
    public static Pixels Wallpaper(Rectangle area)
    {
        using var bitmap = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.Clear(System.Drawing.SystemColors.Desktop);
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            string? chosen = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
            if (!string.IsNullOrEmpty(chosen) && File.Exists(path))
            {
                using var stream = new MemoryStream(File.ReadAllBytes(path));
                using var image = System.Drawing.Image.FromStream(stream);
                double scale = Math.Max((double)area.Width / image.Width, (double)area.Height / image.Height);
                int width = (int)Math.Ceiling(image.Width * scale), height = (int)Math.Ceiling(image.Height * scale);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(image, (area.Width - width) / 2, (area.Height - height) / 2, width, height);
            }
        }
        return Pixels.From(bitmap).Opaque();
    }

    private static Pixels? Print(IntPtr window, out Rectangle place)
    {
        GetWindowRect(window, out Rect r);
        place = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        if (place.Width <= 0 || place.Height <= 0) return null;
        using var bitmap = new Bitmap(place.Width, place.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        bool done;
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            IntPtr dc = g.GetHdc();
            done = PrintWindow(window, dc, 2);
            g.ReleaseHdc(dc);
        }
        return done ? Pixels.From(bitmap) : null;
    }

    private static Rectangle Move(Rectangle area, Point by) => new(area.X + by.X, area.Y + by.Y, area.Width, area.Height);

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool EnumProc(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? name, string? title);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern nint SendMessage(IntPtr window, int message, nint wParam, nint lParam);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, nint size, uint type, uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, nint size, uint type);
    [DllImport("kernel32.dll")] private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, int[] data, nint size, IntPtr written);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, int[] data, nint size, IntPtr read);
}

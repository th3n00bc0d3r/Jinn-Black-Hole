using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Rectangle = System.Drawing.Rectangle;

namespace BlackHole;

/// <summary>
/// JinnBlackHole.exe              plays the animation only
/// BlackHole.exe --shutdown   asks first, plays the animation, then shuts Windows down
/// Adding --dry-run goes through all the steps, but does not shut down.
/// Esc or a mouse click cancels, including the shutdown.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        bool shutdown = args.Contains("--shutdown");
        int log = Array.IndexOf(args, "--log");
        string? logFile = log >= 0 && log + 1 < args.Length ? args[log + 1] : null;

        using var single = new Mutex(true, "JinnBlackHole.SingleInstance", out bool first);
        if (!first) return;
        s_dryRun = args.Contains("--dry-run");
        if (shutdown && !Confirmed()) return;

        try
        {
            Play(shutdown, logFile);
        }
        catch (Exception ex)
        {
            if (logFile != null) File.WriteAllText(logFile, ex.ToString());
            // A graphics problem must not stop the shutdown the user asked for.
            if (shutdown) ShutDown();
        }
    }

    private static bool s_dryRun;

    private static bool Confirmed()
    {
        Forms.Application.EnableVisualStyles();
        var yes = new Forms.TaskDialogButton("Shut down");
        var page = new Forms.TaskDialogPage
        {
            Caption = "Jinn Black Hole",
            Heading = "Shut down this PC?",
            Text = "Downloads and anything else still running will stop. You can cancel during the animation with Esc or a click.",
            Icon = Forms.TaskDialogIcon.Warning,
            Buttons = { yes, Forms.TaskDialogButton.Cancel },
            DefaultButton = Forms.TaskDialogButton.Cancel,
            AllowCancel = true,
        };
        if (Forms.TaskDialog.ShowDialog(page, Forms.TaskDialogStartupLocation.CenterScreen) != yes) return false;
        Thread.Sleep(350); // let the question fade away, so it is not in the picture
        return true;
    }

    private static void Play(bool shutdown, string? logFile)
    {
        var preparing = Stopwatch.StartNew();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Task<byte[]> background = Task.Run(() => BlackHoleEffect.Compile("Background")), overlay = Task.Run(() => BlackHoleEffect.Compile("Overlay"));

        // Take all pictures before showing anything.
        Rectangle all = Forms.SystemInformation.VirtualScreen;
        Rectangle[] screens = Forms.Screen.AllScreens.Select(s => s.Bounds).ToArray();
        Pixels before = Capture(all);
        var papers = screens.Select(DesktopObjects.Wallpaper).ToArray();
        List<DesktopObject> objects = DesktopObjects.Find(before, all, area => JoinWallpapers(area, screens, papers));

        var scenes = new List<Scene>();
        var windows = new List<Window>();
        for (int i = 0; i < screens.Length; i++)
        {
            Rectangle screen = screens[i];
            var here = objects.Where(o => Home(o, screens) == screen);
            var scene = new Scene(screen, before.Crop(new Rectangle(screen.X - all.X, screen.Y - all.Y, screen.Width, screen.Height)),
                papers[i], here, background.Result, overlay.Result);
            var window = new Window
            {
                Title = "Jinn Black Hole", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true,
                ShowInTaskbar = false, Background = Brushes.Black, Cursor = Cursors.None,
                WindowStartupLocation = WindowStartupLocation.Manual, Content = scene.View,
            };
            window.SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(window).Handle, -1,
                screen.X, screen.Y, screen.Width, screen.Height, 0);
            window.KeyDown += (_, e) => { if (e.Key == Key.Escape) app.Shutdown(); };
            window.MouseDown += (_, _) => app.Shutdown();
            scenes.Add(scene);
            windows.Add(window);
        }
        double objectsEnd = scenes.Max(s => s.ObjectsEnd);
        double end = objectsEnd + 2.4;

        foreach (Window window in windows) window.Show();
        windows[0].Activate();
        RaiseAll();
        GetAsyncKeyState(EscapeKey); // forget an earlier press
        long prepared = preparing.ElapsedMilliseconds;

        Stopwatch? clock = null;
        int frames = 0, slow = 0;
        double longest = 0, previous = 0, raised = 0;
        bool finished = false;
        CompositionTarget.Rendering += (_, _) =>
        {
            if (finished) return;
            clock ??= Stopwatch.StartNew();
            double t = clock.Elapsed.TotalSeconds;
            if (frames > 5)
            {
                longest = Math.Max(longest, t - previous);
                if (t - previous > 0.034) slow++;
            }
            previous = t;
            // Works even when another program has the keyboard.
            if (GetAsyncKeyState(EscapeKey) != 0)
            {
                finished = true;
                app.Shutdown();
                return;
            }
            // The taskbar also wants to be on top, so take the place back now and then.
            if (t - raised > 0.25)
            {
                raised = t;
                RaiseAll();
            }
            frames++;
            HoleState state = StateAt(t, objectsEnd);
            foreach (Scene scene in scenes) scene.Update(state);
            if (t < end) return;

            finished = true;
            if (logFile != null)
                File.WriteAllText(logFile, $"prepared in {prepared} ms; {frames} frames, average {frames / t:0} fps, longest {longest * 1000:0} ms, over 34 ms: {slow}; length {t:0.0} s; "
                    + string.Join(", ", objects.GroupBy(o => o.Kind).Select(g => $"{g.Key} {g.Count()}")) + $"; shutdown {shutdown}, dry run {s_dryRun}");
            if (!shutdown)
            {
                app.Shutdown();
                return;
            }

            ShutDown();
            if (s_dryRun)
            {
                app.Shutdown();
                return;
            }
            // Stay black while Windows closes. If another program stops the shutdown, give the desktop back.
            var release = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            release.Tick += (_, _) => app.Shutdown();
            release.Start();
        };
        app.Run();

        void RaiseAll()
        {
            foreach (Window window in windows)
                SetWindowPos(new WindowInteropHelper(window).Handle, -1, 0, 0, 0, 0, 0x13); // keep size and place, do not activate
        }
    }

    /// <summary>The hole opens, grows while it feeds, takes the wallpaper last, and collapses.</summary>
    private static HoleState StateAt(double t, double objectsEnd)
    {
        double paper = objectsEnd - 0.7, collapse = objectsEnd + 1.3;
        double hole = 0.05 * Ease(t, 0, 0.9) + 0.07 * Ease(t, 1, objectsEnd);
        hole *= 1 - Math.Pow(Ease(t, collapse, collapse + 0.55), 2);
        return new HoleState(t,
            Suck: 1.4 * Math.Pow(Linear(t, paper, paper + 1.8), 2.4),
            Hole: hole,
            Glow: Ease(t, 0, 0.9) * (1 - Ease(t, collapse + 0.4, collapse + 0.6)),
            Flash: Math.Exp(-Math.Pow((t - collapse - 0.57) / 0.1, 2)),
            Twist: 4.5 * Math.Pow(Linear(t, paper, paper + 1.8), 1.8),
            Light: 1 - Ease(t, collapse + 0.6, collapse + 0.95));
    }

    private static double Linear(double t, double from, double to) => Math.Clamp((t - from) / (to - from), 0, 1);

    private static double Ease(double t, double from, double to)
    {
        double x = Linear(t, from, to);
        return x * x * (3 - 2 * x);
    }

    /// <summary>The screen an object belongs to: the one that shows most of it.</summary>
    private static Rectangle Home(DesktopObject item, Rectangle[] screens) => screens.MaxBy(s =>
    {
        Rectangle shared = Rectangle.Intersect(s, item.Area);
        return (long)shared.Width * shared.Height;
    });

    private static Pixels JoinWallpapers(Rectangle area, Rectangle[] screens, Pixels[] papers)
    {
        var result = new Pixels(area.Width, area.Height);
        for (int i = 0; i < screens.Length; i++)
        {
            Rectangle shared = Rectangle.Intersect(area, screens[i]);
            for (int y = shared.Top; y < shared.Bottom; y++)
                Array.Copy(papers[i].Data, (y - screens[i].Y) * papers[i].Width + shared.X - screens[i].X,
                    result.Data, (y - area.Y) * area.Width + shared.X - area.X, shared.Width);
        }
        return result;
    }

    // Not forced, so programs with unsaved work can still ask to save.
    private static void ShutDown()
    {
        if (s_dryRun) return;
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /hybrid /t 0")
            { UseShellExecute = false, CreateNoWindow = true });
    }

    private static Pixels Capture(Rectangle area)
    {
        using var bitmap = new System.Drawing.Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size);
        return Pixels.From(bitmap).Opaque();
    }

    private const int EscapeKey = 0x1B;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}

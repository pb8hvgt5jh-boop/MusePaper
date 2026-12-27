using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MusePaper
{
    // Two separate processes. The renderer can only bind to the uniquely named
    // fixture in the other copy of this test executable, never to a real Muse.
    internal static class Regression
    {
        [DllImport("user32.dll")]
        static extern IntPtr SetActiveWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")]
        static extern IntPtr WindowFromPoint(ScreenPoint p);
        [DllImport("user32.dll")]
        static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")]
        static extern uint GetPixel(IntPtr dc, int x, int y);
        [StructLayout(LayoutKind.Sequential)]
        struct ScreenPoint
        {
            internal int x, y;
        }

        static readonly string self = Process.GetCurrentProcess().MainModule.FileName;
        static string title;
        static IntPtr host, layer;
        static Process child;
        static void Assert(bool condition, string cause)
        {
            if (!condition)
                throw new Exception(cause);
        }

        static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(ms)
            };
            timer.Tick += delegate
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        static void Until(Func<bool> condition, string cause, int timeout = 4000)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                Assert(!child.HasExited, "Renderer exited early");
                Assert(clock.ElapsedMilliseconds < timeout, cause);
                Pump(15);
            }
        }

        static void LayoutTests()
        {
            foreach (double ratio in new[] { 0.45, 0.6, 1, 1.6, 1.85, 2.4, 3.5 })
            foreach (double source in new[] { 0.56, 1, 1.78, 2.4 })
            foreach (double zoom in new[] { 1, 1.25, 1.8 })
            foreach (double y in new[] { -1.0, 0.0, 0.4, 1.0 })
            {
                var options = new LayoutOptions { Mode = Framing.Auto, Zoom = zoom, Y = y };
                var box = options.Frame(ratio * 900, 900, source * 700, 700);
                Assert(box.Left <= 0 && box.Top <= 0 && box.Right >= ratio * 900 - 1e-6 && box.Bottom >= 900 - 1e-6, "Edge exposed");
                Assert(Math.Abs(box.Width / box.Height - source) < 1e-6, "Aspect distortion");
            }

            Console.WriteLine("336 auto-framing cases passed");
        }

        static Paper Pattern(string path)
        {
            var data = Enumerable.Repeat((byte)255, 16 * 16 * 4).ToArray();
            var image = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgra32, null, data, 64);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var f = new FileStream(path, FileMode.CreateNew))
                encoder.Save(f);
            return Paper.Open(path, "Test");
        }

        static void Render(int pid, bool pair)
        {
            using (var parent = Process.GetProcessById(pid))
            {
                Assert(parent.MainModule.FileName == self, "Unknown fixture");
                Func<IntPtr> find = delegate
                {
                    IntPtr h = Win.FindWindow(null, title);
                    return Win.Pid(h) == pid ? h : IntPtr.Zero;
                };
                string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
                var pattern = Pattern(path);
                try
                {
                    using (var player = new Playback(IntPtr.Zero, find, pair))
                    {
                        player.Start(pattern, 25);
                        var limit = Stopwatch.StartNew();
                        while (!parent.HasExited && limit.Elapsed.TotalSeconds < 50)
                        {
                            player.Check();
                            Thread.Sleep(20);
                            if (stop.WaitOne(0))
                                break;
                        }
                    }
                }
                finally
                {
                    File.Delete(path);
                }
            }
        }

        static Window Plate(string name, double x, double width, Brush color)
        {
            var w = new Window
            {
                Title = name,
                Left = x,
                Top = 130,
                Width = width,
                Height = 360,
                ShowActivated = false,
                Background = color,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = true
            };
            w.Show();
            return w;
        }

        static IntPtr Id(Window w)
        {
            return new WindowInteropHelper(w).Handle;
        }

        // Unrelated hidden Windows helpers can occupy arbitrary Z slots. Compare
        // the stacking of the three test windows, not immediate HWND adjacency.
        static bool Above(IntPtr a, IntPtr b)
        {
            for (int n = 0; n < 2048; n++)
            {
                b = Win.GetWindow(b, 3);
                if (b == IntPtr.Zero)
                    return false;
                if (b == a)
                    return true;
            }

            return false;
        }

        static bool embedded;
        static bool Stacked(IntPtr other)
        {
            if (embedded)
                return Win.IsWindowVisible(layer) && Win.GetAncestor(layer, 1) == host && Win.GetWindow(host, 5) == layer;
            return Win.IsWindowVisible(layer) && Above(layer, host) && (Above(other, host) == Above(other, layer));
        }

        static bool Aligned()
        {
            var h = Win.GetWindow(host, embedded ? 5 : 3);
            if (Win.Pid(h) != child.Id || !Win.IsWindowVisible(h))
                return false;
            var a = Win.Bounds(host);
            var b = Win.Bounds(h);
            if (a.L != b.L || a.T != b.T || a.W != b.W || a.H != b.H)
                return false;
            layer = h;
            return true;
        }

        // Never sample a point unless hit testing identifies our own test plate.
        static int Probe(IntPtr plate)
        {
            var r = Win.Bounds(host);
            int x = plate == host ? r.W * 4 / 5 : 70;
            int sample = Sample(plate, r.L + x, r.T + r.H / 2);
            if (sample < 0)
                sample = Sample(plate, r.L + (plate == host ? r.W * 3 / 5 : 45), r.T + r.H / 4);
            return sample;
        }

        static int Sample(IntPtr plate, int x, int y)
        {
            var p = new ScreenPoint
            {
                x = x,
                y = y
            };
            var hit = WindowFromPoint(p);
            Assert(hit != layer, "Wallpaper intercepts pointer");
            if (Win.GetAncestor(hit, 2) != plate)
                return -1;
            var dc = GetDC(IntPtr.Zero);
            try
            {
                uint value = GetPixel(dc, p.x, p.y);
                return value == 0xffffffff ? -1 : (int)(value & 0xffffff);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, dc);
            }
        }

        static EventWaitHandle stop;
        static void MoveTest()
        {
            int aligned = 0;
            var start = Win.Bounds(host);
            for (int i = 0; i < 120; ++i)
            {
                int x = start.L + (i % 20) * 5;
                int y = start.T + (i % 12) * 3;
                Assert(Win.SetWindowPos(host, IntPtr.Zero, x, y, 0, 0, 0x15), "Move");
                if (Aligned())
                    ++aligned;
                if (i % 10 == 9)
                    Pump(10);
            }

            Console.WriteLine("Aligned immediately after move: {0}/120", aligned);
            if (embedded)
                Assert(aligned == 120, "Child detached during movement");
            Until(Aligned, "Position after movement");
        }

        static void Exercise(string key, bool pair)
        {
            embedded = pair;
            var main = Plate(title, 110, 580, Brushes.Black);
            var other = Plate(title + " other", 95, 300, Brushes.DarkRed);
            try
            {
                host = Id(main);
                SetActiveWindow(Id(other));
                Pump(130);
                var info = new ProcessStartInfo(self, key + " " + Process.GetCurrentProcess().Id + " " + pair)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (child = Process.Start(info))
                {
                    try
                    {
                        Until(Aligned, "Startup", 8000);
                        Pump(350);
                        Assert((embedded ? Win.GetAncestor(layer, 1) : Win.GetWindow(layer, 4)) == host, "Parent mismatch");
                        Assert((Win.GetWindowLong(layer, -20) & 0x08080020) == 0x08080020, "Pass-through");
                        Assert((Win.GetWindowLong(layer, -20) & 8) == 0, "Unexpected topmost");
                        int gaps = 0, late = 0, black = 0, sampled = 0, covered = 0;
                        int bleeds = 0, redSamples = 0;
                        for (int i = 0; i < 80; ++i)
                        {
                            IntPtr choice = (i % 2 == 0) ? host : Id(other);
                            SetActiveWindow(choice);
                            Assert(GetActiveWindow() == choice, "Activation failed");
                            if (!Stacked(Id(other)))
                                gaps++;
                            if (Above(Id(other), host))
                                covered++;
                            int pixel = Probe(host);
                            if (pixel >= 0)
                            {
                                sampled++;
                                if (pixel == 0)
                                    black++;
                            }

                            if (choice != host)
                            {
                                int red = Probe(choice);
                                if (red >= 0)
                                {
                                    redSamples++;
                                    if ((red & 0xffff00) > 0x1010ff)
                                        bleeds++;
                                }
                            }

                            Pump(25);
                            if (!Stacked(Id(other)))
                                late++;
                        }

                        Console.WriteLine("embedded={0} immediate gaps={1}/80 after 25ms={2}/80 black samples={3}/{4}", pair, gaps, late, black, sampled);
                        Console.WriteLine("Other window above host={0}/80, unexpected tint={1}/{2}", covered, bleeds, redSamples);
                        if (sampled == 0 || redSamples == 0)
                            Console.WriteLine("Some pixel checks skipped (occluded)");
                        if (pair)
                        {
                            Assert(gaps == 0 && late == 0 && black == 0 && bleeds == 0, "Activation gap");
                            Assert(covered > 0 && covered < 80, "No change in stacking");
                        }

                        Until(Aligned, "Z-order recovery");
                        MoveTest();
                        Win.SetWindowPos(host, IntPtr.Zero, 146, 155, 611, 413, 0x14);
                        Until(Aligned, "Resize");
                        main.WindowState = WindowState.Minimized;
                        Until(() => !Win.IsWindowVisible(layer), "Minimize");
                        main.WindowState = WindowState.Normal;
                        Until(Aligned, "Restore");
                        if (embedded)
                        {
                            Assert(Win.SetWindowPos(layer, IntPtr.Zero, 7, 9, 0, 0, 0x15), "Offset fixture");
                            Until(Aligned, "Child offset recovery");
                            MoveTest();
                        }
                        main.Hide();
                        Until(() => !Win.IsWindowVisible(layer), "Hide");
                        main.Show();
                        Until(Aligned, "Show");
                        main.Close();
                        Until(() => !Win.IsWindowVisible(layer), "Disconnected host");
                        Pump(800);
                        main = Plate(title, 160, 520, Brushes.Black);
                        host = Id(main);
                        Until(Aligned, "Reconnect");
                        Assert((embedded ? Win.GetAncestor(layer, 1) : Win.GetWindow(layer, 4)) == host, "Reconnect parent");
                        Console.WriteLine("Resize, minimize/restore, hide/show and reconnect passed");
                    }
                    finally
                    {
                        stop.Set();
                        var clock = Stopwatch.StartNew();
                        while (!child.HasExited && clock.ElapsedMilliseconds < 4000)
                            Pump(10);
                        Assert(child.HasExited && child.ExitCode == 0, "Renderer failed to stop");
                        Assert(!Win.IsWindowVisible(layer), "Orphaned wallpaper");
                    }
                }
            }
            finally
            {
                main.Close();
                other.Close();
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            Win.DPI();
            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };
            try
            {
                if (args.Length == 3)
                {
                    string key = Guid.ParseExact(args[0], "N").ToString("N");
                    title = "Muse Paper QA " + key;
                    using (stop = EventWaitHandle.OpenExisting(title))
                        Render(int.Parse(args[1]), bool.Parse(args[2]));
                }
                else
                {
                    LayoutTests();
                    foreach (bool pair in new[] { true, false })
                    {
                        string key = Guid.NewGuid().ToString("N");
                        title = "Muse Paper QA " + key;
                        using (stop = new EventWaitHandle(false, EventResetMode.ManualReset, title))
                            Exercise(key, pair);
                    }

                    Console.WriteLine("PASS");
                }

                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return 1;
            }
            finally
            {
                app.Shutdown();
            }
        }
    }
}

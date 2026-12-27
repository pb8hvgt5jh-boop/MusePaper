using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MusePaper
{
    // Pass a local video to exercise native video hosting without opening the client.
    internal static class VideoMotion
    {
        [DllImport("user32.dll")]
        static extern int GetWindowRgnBox(IntPtr h, out Win.Rect box);

        static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        static void WaitFor(Playback player, Func<bool> test, string detail)
        {
            var clock = Stopwatch.StartNew();
            while (!test())
            {
                player.Check();
                if (clock.ElapsedMilliseconds > 12000)
                    throw new Exception(detail);
                Pump(25);
            }
            Console.WriteLine("PASS " + detail);
        }

        static bool Matches(IntPtr host, IntPtr layer)
        {
            var a = Win.Bounds(host);
            var b = Win.Bounds(layer);
            return Win.IsWindowVisible(layer) && Win.GetAncestor(layer, 1) == host &&
                a.L == b.L && a.T == b.T && a.W == b.W && a.H == b.H;
        }

        [STAThread]
        static int Main(string[] args)
        {
            Win.DPI();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var win = new Window
            {
                Left = -5600, Top = 80, Width = 810, Height = 660, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false
            };
            try
            {
                var video = Paper.Open(Path.GetFullPath(args[0]), "video");
                if (!video.Video) throw new ArgumentException("Use a local video file.");
                win.Show();
                var host = new WindowInteropHelper(win).Handle;
                using (var player = new Playback(IntPtr.Zero, () => host))
                {
                    player.Start(video, 18);
                    WaitFor(player, () => player.Status.Ready && player.Status.Embedded &&
                        Matches(host, player.Status.Handle), "Native video child");
                    var layer = player.Status.Handle;
                    if (Win.GetWindow(layer, 5) == IntPtr.Zero ||
                        (Win.GetWindowLong(layer, -20) & 0x08080020) != 0x08080020)
                        throw new Exception("Missing nested video or click-through flags");
                    win.WindowState = WindowState.Minimized;
                    WaitFor(player, () => player.Status.Hidden, "Minimized");
                    win.WindowState = WindowState.Normal;
                    WaitFor(player, () => !player.Status.Hidden && Matches(host, layer), "Restored");
                    for (int i = 0; i < 100; i++)
                    {
                        if (!Win.SetWindowPos(host, IntPtr.Zero, -5400 + i * 3, 100 + i, 0, 0, 0x15) ||
                            !Matches(host, layer)) throw new Exception("Child misaligned during movement");
                        if (i % 8 == 7) Pump(20);
                    }
                    Console.WriteLine("PASS 100 immediate moves");
                    player.SetIntensity(20);
                    win.Width = 1120;
                    win.Height = 760;
                    Pump(120);
                    WaitFor(player, () => Matches(host, layer) && Matches(layer, Win.GetWindow(layer, 5)), "Resize");
                    player.Layout(new LayoutOptions { Mode = Framing.Fit });
                    Pump(450);
                    Win.Rect region;
                    if (GetWindowRgnBox(layer, out region) != 0)
                    {
                        if (region.W <= 0 || region.H <= 0) throw new Exception("Invalid clip");
                        player.Layout(new LayoutOptions { Mode = Framing.Auto });
                        WaitFor(player, () => GetWindowRgnBox(layer, out region) == 0, "Full window after fit");
                    }
                    player.Check();
                }
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
            finally
            {
                win.Close();
                app.Shutdown();
            }
        }
    }
}

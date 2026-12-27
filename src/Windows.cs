using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace MusePaper
{
    internal static class Win
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int L, T, R, B;
            public int W
            {
                get
                {
                    return R - L;
                }
            }

            public int H
            {
                get
                {
                    return B - T;
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Pt
        {
            public int x, y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Placement
        {
            public int length, flags, show;
            public Pt min, max;
            public Rect normal;
        }

        [DllImport("user32.dll")]
        static extern bool GetWindowPlacement(IntPtr h, ref Placement position);
        internal delegate bool EnumProc(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        internal static extern bool EnumWindows(EnumProc p, IntPtr data);
        [DllImport("user32.dll")]
        internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")]
        internal static extern bool SetWindowPos(IntPtr h, IntPtr z, int x, int y, int w, int b, uint flags);
        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")]
        internal static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetAncestor(IntPtr h, int cmd);
        [DllImport("user32.dll")]
        internal static extern bool GetClientRect(IntPtr h, out Rect rect);
        [DllImport("user32.dll")]
        static extern bool ClientToScreen(IntPtr h, ref Pt pt);
        [DllImport("user32.dll")]
        static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Pt origin, uint count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr h, StringBuilder b, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")]
        internal static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte opacity, uint flags);
        [DllImport("user32.dll")]
        internal static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")]
        internal static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr h, int a, out int result, int n);
        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int value, int n);
        internal static void DPI()
        {
            try
            {
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            }
            catch
            {
            }
        }

        internal static int Pid(IntPtr h)
        {
            int pid;
            GetWindowThreadProcessId(h, out pid);
            return pid;
        }

        internal static Rect Bounds(IntPtr h)
        {
            Rect r;
            Pt p = new Pt();
            if (!GetClientRect(h, out r) || !ClientToScreen(h, ref p))
                return new Rect();
            r.L += p.x;
            r.R += p.x;
            r.T += p.y;
            r.B += p.y;
            return r;
        }

        internal static bool Visible(IntPtr h)
        {
            int bits;
            return h != IntPtr.Zero && IsWindowVisible(h) && !IsIconic(h) && (DwmGetWindowAttribute(h, 14, out bits, 4) != 0 || bits == 0);
        }

        internal static Rect DesignBounds(IntPtr h)
        {
            if (IsIconic(h))
            {
                var p = new Placement
                {
                    length = Marshal.SizeOf(typeof(Placement))
                };
                if (GetWindowPlacement(h, ref p))
                    return p.normal;
            }

            return Bounds(h);
        }

        internal static bool IsHost(IntPtr h)
        {
            if (h == IntPtr.Zero || GetWindow(h, 4) != IntPtr.Zero || (GetWindowLong(h, -20) & 0x80) != 0)
                return false;
            // Exclude the caption widgets, floating assistant and WebView2 helpers.
            int style = GetWindowLong(h, -16);
            if (style < 0 && (style & 0x00c40000) == 0)
                return false;
            StringBuilder s = new StringBuilder(100);
            GetClassName(h, s, 100);
            if (s.ToString() != "WinUIDesktopWin32WindowClass" || (style & 0x00c00000) != 0x00c00000 || (GetWindowLong(h, -20) & 0x08000008) != 0)
                return false;
            Rect r = DesignBounds(h);
            if (r.W < 360 || r.H < 260)
                return false;
            try
            {
                using (Process proc = Process.GetProcessById(Pid(h)))
                {
                    string file = proc.MainModule.FileName;
                    string app = Path.GetDirectoryName(file);
                    string exe = Path.GetFileName(file).ToLowerInvariant();
                    string pkg = Path.GetFileName(app);
                    return exe == "muse.root.exe" && pkg.StartsWith("Facebook.Muse_", StringComparison.OrdinalIgnoreCase) && pkg.EndsWith("__8xx8rvfyw5nnt", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                return false;
            }
        }

        internal static IntPtr Target()
        {
            IntPtr found = IntPtr.Zero, restorable = IntPtr.Zero;
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (Visible(h) && IsHost(h))
                {
                    found = h;
                    return false;
                }

                return true;
            }, IntPtr.Zero);
            if (found != IntPtr.Zero)
                return found;
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (IsIconic(h) && IsWindowVisible(h) && IsHost(h))
                {
                    restorable = h;
                    return false;
                }

                return true;
            }, IntPtr.Zero);
            return restorable;
        }

        // Only our overlay or the verified, uniquely named player is changed.
        internal static void PassThrough(IntPtr h, bool child = false)
        {
            int bits = 0x08080020 | (child ? 4 : 0x80); // no activate, layered, transparent + no parent notify/tool window
            SetWindowLong(h, -20, (GetWindowLong(h, -20) & ~0x40000) | bits);
            if ((GetWindowLong(h, -20) & bits) != bits)
                throw new InvalidOperationException("无法设置鼠标穿透，已停止显示。");
        }

        internal static void DisableLayerAnimation(IntPtr h)
        {
            int yes = 1;
            DwmSetWindowAttribute(h, 3, ref yes, 4); // DWMWA_TRANSITIONS_FORCEDISABLED
        }

        internal static bool FitChild(IntPtr layer, IntPtr target, Rect area)
        {
            // Measure the offset in parent coordinates in a single call. Two
            // screen-coordinate reads could straddle a move and cause jitter.
            if (GetAncestor(layer, 1) != target || !IsWindowVisible(target) || IsIconic(target))
                return false;
            Rect current;
            if (!GetClientRect(layer, out current))
                return false;
            Pt origin = new Pt();
            MapWindowPoints(layer, target, ref origin, 1);
            bool anchored = origin.x == 0 && origin.y == 0;
            bool sized = current.W == area.W && current.H == area.H;
            bool first = GetWindow(target, 5) == layer;
            bool visible = IsWindowVisible(layer);
            if (anchored && sized && first && visible)
                return true;
            const uint NoSize = 1, NoMove = 2, NoZ = 4, NoActivate = 16, Show = 64;
            uint flags = NoActivate | (anchored ? NoMove : 0) | (sized ? NoSize : 0)
                | (first ? NoZ : 0) | (visible ? 0 : Show);
            return SetWindowPos(layer, IntPtr.Zero, 0, 0, area.W, area.H, flags);
        }

        internal static bool Place(IntPtr layer, IntPtr target, Rect dest)
        {
            const uint NoSize = 1, NoMove = 2, NoZ = 4, NoActivate = 16, Show = 64, NoOwnerZ = 512;
            if (layer == IntPtr.Zero || target == IntPtr.Zero || layer == target)
                return false;
            if (IsIconic(layer))
                ShowWindow(layer, 4); // restore without taking keyboard focus
            // The overlay is always a normal, click-through window. Insert it in
            // the slot immediately above the host, BELOW any covering application.
            // The previous HWND may disappear while a popup or Alt+Tab closes.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!IsWindowVisible(target) || IsIconic(target))
                    return false;
                IntPtr prev = GetWindow(target, 3);
                Rect was = Bounds(layer);
                bool same = prev == layer, placed = was.L == dest.L && was.T == dest.T;
                bool sized = was.W == dest.W && was.H == dest.H, visible = IsWindowVisible(layer);
                if (same && placed && sized && visible)
                    return true;
                if (prev != IntPtr.Zero && (GetWindowLong(prev, -20) & 8) != 0)
                    prev = IntPtr.Zero;
                uint flags = NoActivate | NoOwnerZ | (visible ? 0 : Show) | (same ? NoZ : 0) | (placed ? NoMove : 0) | (sized ? NoSize : 0);
                if (SetWindowPos(layer, same ? IntPtr.Zero : prev, dest.L, dest.T, dest.W, dest.H, flags))
                    return true;
            }

            return false;
        }
    }

    internal sealed class Layer : IDisposable
    {
        internal IntPtr Handle, Target;
        int targetPid;
        readonly IntPtr panel;
        readonly Func<IntPtr> testHost;
        readonly bool preferChild;
        HwndSource surface;
        VideoFrame videoFrame;
        internal bool Embedded
        {
            get
            {
                return videoFrame != null || (surface != null && !surface.IsDisposed);
            }
        }

        internal Func<IntPtr> Locate
        {
            get
            {
                return testHost ?? Win.Target;
            }
        }

        internal Paper Item;
        internal Window canvas;
        internal MediaElement movie;
        internal PaperView View;
        internal LayoutOptions Options = new LayoutOptions();
        Follow follower;
        internal bool Listening
        {
            get
            {
                return follower != null && follower.Listening;
            }
        }

        internal bool Waiting
        {
            get
            {
                return Target == IntPtr.Zero;
            }
        }

        internal bool HideOnDrag;
        bool dragging;
        int layerPid;
        bool updating;
        int placementMisses;
        long retryAt;
        readonly Stopwatch uptime = Stopwatch.StartNew();
        internal void Layout(LayoutOptions opt)
        {
            Options = opt.Copy();
            if (View != null)
                View.Configure(Options);
        }

        void Watch()
        {
            if (follower != null)
                follower.Dispose();
            follower = null;
            dragging = false;
            placementMisses = 0;
            if (Target != IntPtr.Zero)
                follower = new Follow(Target, Changed, Embedded, videoFrame != null);
        }

        // The app owns this transparent popup, never the Muse window. The OS can
        // keep it above its owner during activation, before WinEvents are delivered.
        // Never change the owner of Wallpaper Engine's independent player.
        void Pair(IntPtr owner)
        {
            if (canvas == null || !OwnLayer())
                return;
            try
            {
                var link = new WindowInteropHelper(canvas);
                if (owner != IntPtr.Zero && (Win.Pid(owner) != targetPid || owner == Handle))
                    return;
                if (link.Owner != owner)
                    link.Owner = owner;
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (ArgumentException)
            {
            }
        }

        void Changed(uint type)
        {
            if (disposed || Handle == IntPtr.Zero)
                return;
            try
            {
                if (type == 10)
                    dragging = true;
                if (type == 11)
                    dragging = false;
                if (updating)
                {
                    if (follower != null)
                        follower.Recheck();
                    return;
                }

                if (type == 0x800B && videoFrame != null)
                {
                    // The native child stays at (0,0) during a move. Avoid
                    // synchronous DWM queries and needless window positioning.
                    if (hidden || (dragging && HideOnDrag))
                        return;
                    Win.Rect area;
                    if (Win.GetClientRect(Target, out area) && area.W >= 260 && area.H >= 180)
                    {
                        if (videoFrame.NeedsResize(area.W, area.H) && OwnLayer())
                            Position(area);
                        return;
                    }
                }
                if (type == 0x800B && !hidden && !(dragging && HideOnDrag) && Win.Pid(Target) == targetPid && Win.Visible(Target) && OwnLayer())
                {
                    var r = Win.Bounds(Target);
                    if (r.W >= 260 && r.H >= 180)
                    {
                        Position(r);
                        return;
                    }
                }

                Update();
            }
            catch
            {
                // An asynchronous notification can race window destruction. Re-read
                // current state on the watchdog tick; do not turn it into a media error.
                if (follower != null)
                    follower.Recheck();
            }
        }

        bool OwnLayer()
        {
            if (Handle == IntPtr.Zero || Win.Pid(Handle) != layerPid)
                return false;
            if (Item.Scene)
                return MyPlayer() == Handle;
            if (videoFrame != null)
                return Handle == videoFrame.Handle && videoFrame.Valid;
            if (surface != null)
                return Embedded && surface.Handle == Handle && Win.GetAncestor(Handle, 1) == Target;
            return canvas != null && new WindowInteropHelper(canvas).Handle == Handle;
        }

        void Position(Win.Rect r)
        {
            bool ok = Embedded ? Win.FitChild(Handle, Target, r) : Win.Place(Handle, Target, r);
            if (ok && videoFrame != null)
                ok = videoFrame.Resize(r.W, r.H);
            if (!ok)
            {
                placementMisses++;
                if (!Win.Visible(Target) || placementMisses >= 3)
                    Conceal();
                if (follower != null && placementMisses <= 3)
                    follower.Recheck();
                return;
            }

            placementMisses = 0;
            if (hidden && movie != null)
            {
                start = DateTime.UtcNow;
                movie.Play();
            }

            hidden = false;
        }

        void Bind(IntPtr next)
        {
            if ((surface != null || videoFrame != null) && next != Target)
                CloseCanvas();
            Target = next;
            targetPid = Win.Pid(next);
            lastScanWindow = IntPtr.Zero;
            Pair(next);
            Watch();
        }

        bool ResolveTarget(IntPtr fg)
        {
            bool current = Target != IntPtr.Zero && targetPid != 0 && Win.Pid(Target) == targetPid;
            if (fg != lastScanWindow)
            {
                lastScanWindow = fg;
                if (testHost == null && fg != IntPtr.Zero && fg != Target && fg != panel && fg != Handle && Win.Visible(fg) && Win.IsHost(fg))
                {
                    Bind(fg);
                    return true;
                }
            }

            if (current)
                return true;
            if (Target != IntPtr.Zero)
            {
                Conceal();
                Bind(IntPtr.Zero);
                retryAt = 0;
            }

            if (uptime.ElapsedMilliseconds >= retryAt)
            {
                retryAt = uptime.ElapsedMilliseconds + 650;
                IntPtr next = Locate();
                if (next != IntPtr.Zero && Win.Pid(next) != 0)
                {
                    Bind(next);
                    return true;
                }
            }

            return false;
        }

        string name, exe;
        int enginePid, strength;
        bool disposed, hidden = true, ready;
        DateTime start;
        public string Error;
        internal bool Ready
        {
            get
            {
                return ready;
            }
        }

        internal bool Hidden
        {
            get
            {
                return hidden;
            }
        }

        internal Layer(IntPtr ui, Func<IntPtr> fixture = null, bool embed = true)
        {
            panel = ui;
            testHost = fixture;
            preferChild = embed;
        }

        internal void Start(Paper it, int alpha)
        {
            Item = it;
            strength = alpha;
            start = DateTime.UtcNow;
            Target = Locate();
            targetPid = Win.Pid(Target);
            if (Target == IntPtr.Zero)
                throw new Exception("请先打开 " + Product.Host + " 主窗口，再点应用。");
            if (it.Scene)
            {
                exe = Paper.Engine(out enginePid);
                if (exe == null)
                    throw new Exception("请先启动 Wallpaper Engine，再应用场景。");
                var r = Win.DesignBounds(Target);
                name = Product.Id + "-" + Guid.NewGuid().ToString("N");
                InvokeEngine("-control openWallpaper -file \"" + it.Source + "\" -playInWindow \"" + name + "\" -width " + Math.Max(320, r.W - 16) + " -height " + Math.Max(180, r.H - 39) + " -x " + Math.Max(0, r.L) + " -y " + Math.Max(0, r.T) + " -borderless");
            }
            else
                CreateCanvas();
            Watch();
            Update();
        }

        bool TryEmbed()
        {
            if (!preferChild || Win.Pid(Target) != targetPid || targetPid == 0)
                return false;
            if (Item.Video)
            {
                videoFrame = VideoFrame.Create(Target, View, strength);
                if (videoFrame != null)
                {
                    Handle = videoFrame.Handle;
                    layerPid = Win.Pid(Handle);
                    return true;
                }
            }
            var bounds = Win.DesignBounds(Target);
            var parameters = new HwndSourceParameters(Product.Title + " Surface", Math.Max(1, bounds.W), Math.Max(1, bounds.H))
            {
                WindowStyle = 0x44000000, // WS_CHILD | WS_CLIPSIBLINGS
                ExtendedWindowStyle = 0x08000024, // NOACTIVATE | TRANSPARENT | NOPARENTNOTIFY
                ParentWindow = Target,
                PositionX = 0,
                PositionY = 0,
                UsesPerPixelTransparency = true,
                TreatAsInputRoot = false
            };
            HwndSource created = null;
            try
            {
                created = new HwndSource(parameters);
                if (Win.GetAncestor(created.Handle, 1) != Target || Win.Pid(Target) != targetPid)
                    return false;
                Win.PassThrough(created.Handle, true);
                created.SizeToContent = SizeToContent.Manual;
                created.CompositionTarget.BackgroundColor = Colors.Transparent;
                created.RootVisual = View;
                Handle = created.Handle;
                layerPid = Win.Pid(Handle);
                surface = created;
                return true;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
            finally
            {
                if (created != null && surface != created)
                    created.Dispose();
            }
        }

        void CreateCanvas()
        {
            ready = false;
            start = DateTime.UtcNow;
            View = new PaperView(Item.Video);
            View.Configure(Options);
            if (Item.Video)
            {
                movie = View.Movie;
                var current = movie;
                movie.MediaEnded += delegate
                {
                    if (!disposed && current == movie)
                    {
                        movie.Position = TimeSpan.Zero;
                        if (!hidden)
                            movie.Play();
                    }
                };
                movie.MediaOpened += delegate
                {
                    if (!disposed && current == movie)
                        ready = movie.NaturalVideoWidth > 0;
                };
                movie.MediaFailed += delegate
                {
                    if (current == movie)
                        Error = "视频解码失败，请使用 H.264 编码的 MP4。";
                };
            }
            else
            {
                View.SetImage(Paper.Picture(Item.Media, 4096));
                ready = true;
            }

            if (!TryEmbed())
            {
                canvas = new Window
                {
                    Title = Product.Title + " Layer",
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    Focusable = false,
                    IsHitTestVisible = false,
                    Left = -9000,
                    Top = -9000,
                    Width = 480,
                    Height = 270,
                    Opacity = 0,
                    Content = View
                };
                Handle = new WindowInteropHelper(canvas).EnsureHandle();
                layerPid = Win.Pid(Handle);
                Win.PassThrough(Handle);
                Win.DisableLayerAnimation(Handle);
                canvas.Show();
                Win.PassThrough(Handle);
                Pair(Target);
            }

            if (movie != null)
                View.SetVideo(Item.Media);
            hidden = false;
            SetIntensity(strength);
        }

        void CloseCanvas()
        {
            if (movie != null)
            {
                var old = movie;
                movie = null;
                old.Stop();
                old.Close();
                old.Source = null;
            }

            if (videoFrame != null)
            {
                videoFrame.Dispose();
                videoFrame = null;
            }
            if (surface != null)
            {
                if (!surface.IsDisposed)
                    surface.Dispose();
                surface = null;
            }

            if (canvas != null)
            {
                Pair(IntPtr.Zero);
                var old = canvas;
                canvas = null;
                if (new WindowInteropHelper(old).Handle != IntPtr.Zero)
                {
                    old.Content = null;
                    old.Close();
                }
            }

            View = null;
            if (Item != null && !Item.Scene)
                Handle = IntPtr.Zero;
        }

        void InvokeEngine(string args)
        {
            var info = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(exe)
            };
            using (Process cmd = Process.Start(info))
            {
            }
        }

        IntPtr MyPlayer()
        {
            IntPtr found = Win.FindWindow("WPEOverlappedWallpaper", name);
            return found != IntPtr.Zero && Win.Pid(found) == enginePid ? found : IntPtr.Zero;
        }

        internal void SetIntensity(int alpha)
        {
            strength = Math.Max(3, Math.Min(38, alpha));
            if (videoFrame != null)
            {
                if (videoFrame.Valid && !videoFrame.SetAlpha(strength))
                    throw new InvalidOperationException("无法设置视频透明度，请使用兼容模式。");
            }
            else if (Embedded)
                View.Opacity = strength / 100.0;
            else if (canvas != null)
                canvas.Opacity = strength / 100.0;
            else if (Handle != IntPtr.Zero && MyPlayer() == Handle && !Win.SetLayeredWindowAttributes(Handle, 0, (byte)Math.Round(strength * 2.55), 2))
                throw new Exception("场景无法设置透明度，已关闭。");
        }

        void Conceal()
        {
            if (OwnLayer() && Win.IsWindowVisible(Handle))
                Win.ShowWindow(Handle, 0);
            if (!hidden && movie != null)
                movie.Pause();
            hidden = true;
        }

        internal void Update()
        {
            if (disposed || updating)
                return;
            updating = true;
            try
            {
                Sync();
            }
            finally
            {
                updating = false;
            }
        }

        void Sync()
        {
            if (Error != null)
                throw new Exception(Error);
            if (Item.Scene)
            {
                IntPtr h = MyPlayer();
                if (Handle == IntPtr.Zero)
                {
                    if (h == IntPtr.Zero)
                    {
                        if ((DateTime.UtcNow - start).TotalSeconds > 12)
                            throw new Exception("场景未能打开。请检查项目和 Wallpaper Engine。");
                        return;
                    }

                    Handle = h;
                    layerPid = enginePid;
                    Win.PassThrough(h);
                    SetIntensity(strength);
                    ready = true;
                    hidden = false;
                }
                else if (h != Handle)
                    throw new Exception("独立场景窗口已关闭。");
            }
            else if (!ready && !hidden && (DateTime.UtcNow - start).TotalSeconds > 15)
                throw new Exception("视频加载超时，请改用兼容的 MP4。");
            var fg = Win.GetForegroundWindow();
            if (!ResolveTarget(fg))
            {
                Conceal();
                return;
            }

            if (!OwnLayer())
            {
                if (Item.Scene)
                    throw new Exception("独立场景窗口已关闭。");
                CloseCanvas();
                CreateCanvas();
                Watch();
            }

            // Losing focus (including a temporary null foreground HWND) does not
            // mean the host is invisible. The z-order determines occlusion.
            bool visible = Win.Visible(Target);
            if (!visible || (fg != IntPtr.Zero && fg != Target))
            {
                dragging = false;
                if (follower != null)
                    follower.StopSizing();
            }
            if (!visible || (dragging && HideOnDrag))
            {
                Conceal();
                return;
            }

            var r = Win.Bounds(Target);
            if (r.W < 260 || r.H < 180)
            {
                Conceal();
                return;
            }

            Position(r);
        }

        IntPtr lastScanWindow;
        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            if (follower != null)
            {
                follower.Dispose();
                follower = null;
            }

            CloseCanvas();
            if (name != null)
                try
                {
                    // No unscoped close, pause or mute commands. Never close a different player.
                    int id;
                    if (Paper.Engine(out id) == exe && id == enginePid)
                        InvokeEngine("-control closeWallpaper -location \"" + name + "\"");
                    else
                    {
                        var h = MyPlayer();
                        if (h != IntPtr.Zero)
                            Win.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
                    }
                }
                catch
                {
                    var h = MyPlayer();
                    if (h != IntPtr.Zero)
                        Win.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
                }

            Handle = IntPtr.Zero;
        }
    }
}

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MusePaper
{
    // WPF updates a per-pixel layered HWND in screen coordinates on every video
    // frame. Moving its parent can race that update. Keep opacity on a separate
    // native child and let WPF draw into an ordinary opaque child inside it.
    internal sealed class VideoFrame : IDisposable
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateWindowEx(int ex, string cls, string title, int style,
            int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);
        [DllImport("user32.dll")]
        static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr obj);

        internal IntPtr Handle { get; private set; }
        readonly IntPtr parent;
        readonly PaperView view;
        HwndSource content;
        int width, height;
        Int32Rect clip;
        bool clipped;

        VideoFrame(IntPtr target, PaperView root)
        {
            parent = target;
            view = root;
        }

        internal static VideoFrame Create(IntPtr target, PaperView root, int alpha)
        {
            var frame = new VideoFrame(target, root);
            bool complete = false;
            try
            {
                var bounds = Win.DesignBounds(target);
                frame.width = Math.Max(1, bounds.W);
                frame.height = Math.Max(1, bounds.H);
                frame.Handle = CreateWindowEx(0x08080024, "STATIC", Product.Title + " Frame",
                    0x46000000, 0, 0, frame.width, frame.height, target,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (frame.Handle == IntPtr.Zero || Win.GetAncestor(frame.Handle, 1) != target)
                    return null;
                Win.PassThrough(frame.Handle, true);
                if (!frame.SetAlpha(alpha))
                    return null;
                var args = new HwndSourceParameters(Product.Title + " Video", frame.width, frame.height)
                {
                    ParentWindow = frame.Handle,
                    WindowStyle = 0x54000000, // visible, child, clip siblings
                    ExtendedWindowStyle = 0x08000024,
                    PositionX = 0,
                    PositionY = 0,
                    TreatAsInputRoot = false
                };
                frame.content = new HwndSource(args);
                frame.content.SizeToContent = SizeToContent.Manual;
                frame.content.CompositionTarget.BackgroundColor = Colors.Black;
                frame.content.RootVisual = root;
                root.LayoutUpdated += frame.ClipToVideo;
                complete = true;
                return frame;
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            finally
            {
                if (!complete)
                    frame.Dispose();
            }
        }

        internal bool Valid
        {
            get
            {
                return content != null && !content.IsDisposed &&
                    Win.GetAncestor(content.Handle, 1) == Handle && Win.GetAncestor(Handle, 1) == parent;
            }
        }

        internal bool SetAlpha(int percent)
        {
            return Win.SetLayeredWindowAttributes(Handle, 0, (byte)Math.Round(percent * 2.55), 2);
        }

        internal bool NeedsResize(int w, int h)
        {
            return width != w || height != h;
        }

        internal bool Resize(int w, int h)
        {
            if (width == w && height == h)
                return true;
            if (!Valid || !Win.SetWindowPos(content.Handle, IntPtr.Zero, 0, 0, w, h, 0x14))
                return false;
            width = w;
            height = h;
            return true;
        }

        // For Fit and Soft, keep unused space fully transparent. The normal
        // full-bleed case never allocates or sets a window region.
        void ClipToVideo(object sender, EventArgs args)
        {
            if (content == null || content.IsDisposed || view.Frame.IsEmpty ||
                view.Frame.Width <= 0 || view.ActualWidth <= 0 || view.ActualHeight <= 0)
                return;
            var frame = view.Frame;
            double sx = width / view.ActualWidth, sy = height / view.ActualHeight;
            int left = Math.Max(0, (int)Math.Floor(frame.Left * sx));
            int top = Math.Max(0, (int)Math.Floor(frame.Top * sy));
            int right = Math.Min(width, (int)Math.Ceiling(frame.Right * sx));
            int bottom = Math.Min(height, (int)Math.Ceiling(frame.Bottom * sy));
            if (left >= right || top >= bottom)
                return;
            if (left == 0 && top == 0 && right == width && bottom == height)
            {
                if (clipped && Valid && SetWindowRgn(Handle, IntPtr.Zero, true) != 0)
                    clipped = false;
                return;
            }
            var next = new Int32Rect(left, top, right - left, bottom - top);
            if ((clipped && clip == next) || !Valid)
                return;
            IntPtr region = CreateRectRgn(left, top, right, bottom);
            if (region == IntPtr.Zero)
                return;
            if (SetWindowRgn(Handle, region, true) == 0)
            {
                DeleteObject(region);
                return;
            }
            clip = next;
            clipped = true;
        }

        public void Dispose()
        {
            view.LayoutUpdated -= ClipToVideo;
            try
            {
                if (content != null && !content.IsDisposed)
                    content.Dispose();
            }
            finally
            {
                content = null;
                if (Handle != IntPtr.Zero && Win.GetAncestor(Handle, 1) == parent)
                    DestroyWindow(Handle);
                Handle = IntPtr.Zero;
            }
        }
    }
}

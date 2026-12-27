using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MusePaper
{
    // Out-of-process WinEvents only. Move on the UI thread that owns the WPF layer.
    internal sealed class Follow : IDisposable
    {
        delegate void EventProc(IntPtr hook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")]
        static extern IntPtr SetWinEventHook(uint lo, uint hi, IntPtr module, EventProc callback, int pid, uint thread, uint flags);
        [DllImport("user32.dll")]
        static extern bool UnhookWinEvent(IntPtr hook);
        readonly EventProc callback;
        readonly Action<uint> run;
        readonly IntPtr target;
        [DllImport("user32.dll")]
        static extern IntPtr GetDesktopWindow();
        readonly IntPtr desktop = GetDesktopWindow();
        readonly IntPtr changes, drag, focus, life, minimize, cloak, order;
        readonly DispatcherTimer sizing;
        // A focus event can precede the final stacking order. Check again after the
        // burst, without toggling visibility or running a high-rate idle loop.
        readonly DispatcherTimer settle = new DispatcherTimer(DispatcherPriority.Input);
        int remaining;
        bool disposed, busy, again;
        internal bool Listening
        {
            get
            {
                return (changes != IntPtr.Zero || (sizing != null && drag != IntPtr.Zero)) && focus != IntPtr.Zero;
            }
        }

        internal Follow(IntPtr host, Action<uint> notify, bool embedded = false, bool nativeVideo = false)
        {
            target = host;
            run = notify;
            callback = OnEvent;
            int id = Win.Pid(host);
            if (id <= 0)
                return;
            drag = SetWinEventHook(10, 11, IntPtr.Zero, callback, id, 0, 0);
            focus = SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0);
            if (nativeVideo)
            {
                // WinUI can emit a large volume of accessibility notifications
                // while dragging. The child never needs screen coordinates.
                // Only monitor the client size during a move/resize gesture.
                sizing = new DispatcherTimer(DispatcherPriority.Background);
                sizing.Interval = TimeSpan.FromMilliseconds(16);
                sizing.Tick += CheckSize;
            }
            else
            {
                changes = SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, callback, id, 0, 0);
                life = SetWinEventHook(0x8001, 0x8003, IntPtr.Zero, callback, id, 0, 0);
                order = SetWinEventHook(0x8004, 0x8004, IntPtr.Zero, callback, embedded ? id : 0, 0, 2);
            }
            minimize = SetWinEventHook(0x16, 0x17, IntPtr.Zero, callback, id, 0, 0);
            cloak = SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, callback, id, 0, 0);
            settle.Tick += OnSettled;
        }

        void CheckSize(object sender, EventArgs e)
        {
            if (!disposed && !busy)
                run(0x800B);
        }

        internal void StopSizing()
        {
            if (sizing != null)
                sizing.Stop();
        }

        void OnSettled(object sender, EventArgs e)
        {
            settle.Stop();
            if (disposed)
                return;
            if (--remaining > 0)
            {
                settle.Interval = TimeSpan.FromMilliseconds(80);
                settle.Start();
            }

            if (!busy)
                run(0);
        }

        internal void Recheck()
        {
            if (disposed || settle.IsEnabled)
                return;
            remaining = 2;
            settle.Interval = TimeSpan.FromMilliseconds(20);
            settle.Start();
        }

        void OnEvent(IntPtr hook, uint what, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (disposed)
                return;
            if (what == 0x8004)
            {
                if (hwnd != desktop && hwnd != target)
                    return;
            }
            else if (what != 3 && (target != hwnd || obj != 0 || child != 0))
                return;
            if (sizing != null)
            {
                if (what == 10)
                    sizing.Start();
                else if (what == 11 || what == 0x16 || (what == 3 && hwnd != target))
                    sizing.Stop();
            }
            if (what != 0x800B)
                Recheck();
            if (busy)
            {
                again = true;
                return;
            }

            busy = true;
            try
            {
                run(what);
                if (again && !disposed)
                {
                    again = false;
                    run(3);
                }
            }
            catch
            { /* The timer also checks the window and reports any errors. */
            }
            finally
            {
                busy = false;
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            StopSizing();
            if (sizing != null)
                sizing.Tick -= CheckSize;
            settle.Stop();
            settle.Tick -= OnSettled;
            if (changes != IntPtr.Zero)
                UnhookWinEvent(changes);
            if (drag != IntPtr.Zero)
                UnhookWinEvent(drag);
            if (focus != IntPtr.Zero)
                UnhookWinEvent(focus);
            if (life != IntPtr.Zero)
                UnhookWinEvent(life);
            if (order != IntPtr.Zero)
                UnhookWinEvent(order);
            if (minimize != IntPtr.Zero)
                UnhookWinEvent(minimize);
            if (cloak != IntPtr.Zero)
                UnhookWinEvent(cloak);
            GC.KeepAlive(callback);
        }
    }
}

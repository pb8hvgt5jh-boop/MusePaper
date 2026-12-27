using System;
using System.Threading;
using System.Windows.Threading;

namespace MusePaper
{
    // Only the renderer touches the window paired to the host. File dialogs,
    // previews and the panel's message loop stay on the original STA.
    internal sealed class Playback : IDisposable
    {
        internal sealed class State
        {
            internal readonly IntPtr Handle, Target;
            internal readonly bool Ready, Hidden, Embedded;
            internal bool Waiting
            {
                get
                {
                    return Target == IntPtr.Zero;
                }
            }

            internal State(Layer layer)
            {
                if (layer == null)
                    return;
                Handle = layer.Handle;
                Target = layer.Target;
                Ready = layer.Ready;
                Hidden = layer.Hidden;
                Embedded = layer.Embedded;
            }
        }

        readonly IntPtr panel;
        readonly Func<IntPtr> fixture;
        internal readonly bool PreferChild;
        readonly object gate = new object ();
        volatile Dispatcher dispatcher;
        volatile State state = new State(null);
        volatile Exception error;
        volatile bool stopping;
        Thread thread;
        Layer layer;
        DispatcherTimer watchdog;
        int strength;
        bool hideOnDrag, pending;
        LayoutOptions options = new LayoutOptions();
        internal Playback(IntPtr ui, Func<IntPtr> host = null, bool preferChild = true)
        {
            panel = ui;
            fixture = host;
            PreferChild = preferChild;
        }

        internal State Status
        {
            get
            {
                return state;
            }
        }

        internal Paper Item { get; private set; }

        internal LayoutOptions Options
        {
            get
            {
                lock (gate)
                    return options.Copy();
            }
        }

        internal bool HideOnDrag
        {
            set
            {
                lock (gate)
                {
                    hideOnDrag = value;
                    QueueSettings();
                }
            }
        }

        internal void Layout(LayoutOptions value)
        {
            lock (gate)
            {
                options = value.Copy();
                QueueSettings();
            }
        }

        internal void SetIntensity(int value)
        {
            lock (gate)
            {
                strength = value;
                QueueSettings();
            }
        }

        internal void Check()
        {
            var failure = error;
            if (failure != null)
                throw failure;
        }

        internal void Start(Paper item, int alpha)
        {
            Item = item;
            strength = alpha;
            thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "Muse Paper renderer"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        // Coalesce rapid slider/drag changes. Never call across dispatchers synchronously.
        void QueueSettings()
        {
            var d = dispatcher;
            if (d == null || stopping || pending)
                return;
            pending = true;
            d.BeginInvoke(DispatcherPriority.Input, new Action(ApplySettings));
        }

        void ApplySettings()
        {
            if (stopping)
                return;
            LayoutOptions layout;
            int alpha;
            lock (gate)
            {
                pending = false;
                layout = options;
                alpha = strength;
                layer.HideOnDrag = hideOnDrag;
            }

            try
            {
                layer.Layout(layout);
                layer.SetIntensity(alpha);
                Tick();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        void Tick()
        {
            if (stopping)
                return;
            try
            {
                layer.Update();
                state = new State(layer);
                watchdog.Interval = TimeSpan.FromMilliseconds(layer.Waiting ? 350 : !layer.Ready && (Item.Scene || !layer.Hidden) ? 25 : layer.Listening ? 240 : 32);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        void Fail(Exception failure)
        {
            error = failure;
            dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(StopRenderer));
        }

        void StopRenderer()
        {
            // Close the player while its HWND and media dispatcher are still valid.
            watchdog.Stop();
            try
            {
                layer.Dispose();
            }
            catch (Exception e)
            {
                if (error == null)
                    error = e;
            }

            Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
        }

        void Run()
        {
            var d = Dispatcher.CurrentDispatcher;
            try
            {
                layer = new Layer(panel, fixture, PreferChild);
                watchdog = new DispatcherTimer(DispatcherPriority.Background, d);
                watchdog.Tick += delegate
                {
                    Tick();
                };
                int alpha;
                lock (gate)
                {
                    if (stopping)
                        return;
                    layer.Layout(options);
                    layer.HideOnDrag = hideOnDrag;
                    alpha = strength;
                }

                layer.Start(Item, alpha);
                lock (gate)
                {
                    if (stopping)
                        return;
                    dispatcher = d;
                }

                ApplySettings();
                watchdog.Start();
                Dispatcher.Run();
            }
            catch (Exception e)
            {
                error = e;
            }
            finally
            {
                dispatcher = null;
                if (watchdog != null)
                    watchdog.Stop();
                try
                {
                    if (layer != null)
                        layer.Dispose();
                }
                catch (Exception e)
                {
                    if (error == null)
                        error = e;
                }

                if (!d.HasShutdownStarted)
                    d.InvokeShutdown();
            }
        }

        public void Dispose()
        {
            Dispatcher d;
            lock (gate)
            {
                if (stopping)
                    return;
                stopping = true;
                d = dispatcher;
            }

            if (d != null && !d.HasShutdownStarted)
                d.BeginInvoke(DispatcherPriority.Send, new Action(StopRenderer));
            if (thread != null)
                thread.Join(1200);
        }
    }
}

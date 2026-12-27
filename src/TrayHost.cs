using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace MusePaper
{
    internal static class Product
    {
        internal const string Host = "Muse";
        internal const string Title = Host + " Paper";
        internal const string Id = Host + "Paper";
        internal static readonly string Preferences = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Id + ".local.txt");
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Command
        {
            get
            {
                return "\"" + Forms.Application.ExecutablePath + "\" --background";
            }
        }

        internal static bool AutoStart
        {
            get
            {
                try
                {
                    string value = Registry.GetValue(@"HKEY_CURRENT_USER\" + RunKey, Id, null) as string;
                    return String.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            }

            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    var previous = key.GetValue(Id);
                    if (previous != null && !String.Equals(previous as string, Command, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("已有同名启动项，请先检查原程序的登录设置。");
                    if (value)
                        key.SetValue(Id, Command, RegistryValueKind.String);
                    else
                        key.DeleteValue(Id, false);
                }
            }
        }

        internal static void WriteSettings(string[] lines)
        {
            string temp = Preferences + ".tmp";
            File.WriteAllLines(temp, lines, Encoding.UTF8);
            if (File.Exists(Preferences))
                File.Replace(temp, Preferences, null);
            else
                File.Move(temp, Preferences);
        }

        internal static bool ShouldRestore()
        {
            if (!File.Exists(Preferences))
                return false;
            string[] lines = File.ReadAllLines(Preferences);
            return lines.Length >= 2 && !String.IsNullOrWhiteSpace(lines[1]) && (lines.Length < 9 || lines[8] != "paused");
        }
    }

    // The tray owns the application lifetime. A login launch defers the WPF
    // panel, library scan and decoder until a matching window is available.
    internal sealed class TrayHost : IDisposable
    {
        readonly Application app;
        readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
        readonly Forms.NotifyIcon icon = new Forms.NotifyIcon();
        readonly Drawing.Icon trayIcon = Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly RegisteredWaitHandle showRegistration;
        readonly Forms.ToolStripItem remove;
        Panel panel;
        bool pending, quitting, disposed;
        int absentTicks;
        internal TrayHost(Application application, EventWaitHandle show)
        {
            app = application;
            menu.Items.Add("打开 " + Product.Title, null, delegate
            {
                Open();
            });
            remove = menu.Items.Add("移除壁纸", null, delegate
            {
                EnsurePanel();
                panel.Remove();
            });
            menu.Opening += delegate
            {
                remove.Enabled = pending || (panel != null && panel.Active != null);
            };
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出 " + Product.Title, null, delegate
            {
                quitting = true;
                app.Dispatcher.BeginInvoke(new Action(app.Shutdown));
            });
            icon.Text = Product.Title;
            icon.Icon = trayIcon;
            icon.ContextMenuStrip = menu;
            icon.MouseDoubleClick += delegate (object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left)
                    Open();
            };
            app.SessionEnding += delegate
            {
                quitting = true;
            };
            app.Exit += delegate
            {
                Dispose();
            };
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.Tick += delegate
            {
                CheckWindow();
            };
            showRegistration = ThreadPool.RegisterWaitForSingleObject(show, delegate
            {
                if (!app.Dispatcher.HasShutdownStarted)
                    app.Dispatcher.BeginInvoke(new Action(Open));
            }, null, Timeout.Infinite, false);
        }

        internal void Start(bool background, bool resume)
        {
            icon.Visible = true;
            try
            {
                pending = (background || resume) && Product.ShouldRestore();
                if (pending)
                    CheckWindow();
                if (!background && !resume)
                    Open();
                if (resume)
                {
                    EnsurePanel();
                    panel.Ui.ShowActivated = false;
                    panel.Ui.WindowState = WindowState.Minimized;
                    panel.Ui.Show();
                }
            }
            catch (Exception e)
            {
                Report(e.Message);
            }

            timer.Start();
        }

        void EnsurePanel()
        {
            if (panel != null)
                return;
            panel = new Panel(true);
            app.MainWindow = panel.Ui;
            panel.ManualChange += delegate
            {
                pending = false;
                absentTicks = 0;
            };
            panel.Error += Report;
            panel.Ui.Closing += delegate (object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (quitting || app.Dispatcher.HasShutdownStarted)
                    return;
                e.Cancel = true;
                panel.Ui.Hide();
            };
            if (pending)
                panel.Waiting();
        }

        void Open()
        {
            if (quitting)
                return;
            EnsurePanel();
            panel.Ui.ShowActivated = true;
            if (panel.Ui.WindowState == WindowState.Minimized)
                panel.Ui.WindowState = WindowState.Normal;
            panel.Ui.Show();
            panel.Ui.Activate();
        }

        void Report(string message)
        {
            icon.Text = Product.Title + " · 请检查设置";
            if (panel == null || !panel.Ui.IsVisible)
                icon.ShowBalloonTip(4000, Product.Title, message, Forms.ToolTipIcon.Warning);
        }

        void CheckWindow()
        {
            if (quitting)
                return;
            try
            {
                if (panel != null && panel.Active != null)
                {
                    var state = panel.Active.Status;
                    if (state.Ready && !state.Waiting && !state.Hidden)
                    {
                        absentTicks = 0;
                        icon.Text = Product.Title + " · 正在显示";
                    }
                    else if (state.Ready && (state.Waiting || state.Hidden))
                    {
                        // Do not retain a video decoder or external player indefinitely.
                        if (++absentTicks >= 4 && Win.Target() == IntPtr.Zero)
                        {
                            panel.Stop();
                            panel.Waiting();
                            pending = true;
                            absentTicks = 0;
                        }
                    }

                    return;
                }

                if (!pending)
                {
                    icon.Text = Product.Title + " · 双击打开";
                    return;
                }

                icon.Text = Product.Title + " · 等待 " + Product.Host;
                if (!Win.Visible(Win.Target()))
                    return;
                EnsurePanel();
                if (panel.SavedSource == null)
                {
                    pending = false;
                    Report("上次的素材不可用，双击托盘图标重新选择壁纸。");
                    return;
                }

                if (panel.Resume())
                    pending = false;
            }
            catch (Exception e)
            {
                pending = false;
                Report(e.Message);
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = quitting = true;
            timer.Stop();
            showRegistration.Unregister(null);
            if (panel != null)
                panel.Shutdown();
            icon.Visible = false;
            icon.Dispose();
            trayIcon.Dispose();
            menu.Dispose();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle(MusePaper.Product.Title)]
[assembly: AssemblyDescription("Local wallpaper layer for " + MusePaper.Product.Host)]
[assembly: AssemblyVersion("2.5.1.0")]
namespace MusePaper
{
    internal sealed class Panel
    {
        internal readonly Window Ui;
        readonly List<Paper> personal = new List<Paper>();
        readonly Dictionary<string, List<Paper>> collections = new Dictionary<string, List<Paper>>();
        readonly HashSet<string> loading = new HashSet<string>();
        string currentPage = "Mine";
        bool changingList;
        readonly CheckBox compatibility;
        bool lightPreview;
        readonly ListBox library;
        readonly Slider level;
        readonly TextBlock status;
        readonly MediaElement motion;
        readonly PaperView sample = new PaperView(true);
        readonly Grid stage, preview;
        readonly CheckBox hideDrag;
        readonly DispatcherTimer clock = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(220)
        };
        readonly DispatcherTimer previewTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(330)
        };
        readonly LayoutOptions choice = new LayoutOptions();
        Point last;
        bool panning;
        IntPtr previewTarget;
        int winW, winH;
        string recent, localImage;
        Paper remembered;
        LayoutOptions prior;
        internal Playback Active;
        bool showOriginal, clean, persist, done;
        readonly string prefs = Product.Preferences;
        bool dirty;
        readonly Stopwatch edits = new Stopwatch();
        internal event Action ManualChange;
        internal event Action<string> Error;
        internal string SavedSource
        {
            get
            {
                return recent;
            }
        }

        T Find<T>(string key)
            where T : class
        {
            return Ui.FindName(key) as T;
        }

        Button Btn(string id)
        {
            return Find<Button>(id);
        }

        TextBlock Txt(string id)
        {
            return Find<TextBlock>(id);
        }

        Paper Selected
        {
            get
            {
                return library.SelectedItem as Paper;
            }
        }

        int Intensity
        {
            get
            {
                return (int)Math.Round(level.Value);
            }
        }

        internal Panel(bool localSettings)
        {
            persist = localSettings;
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml")))
                Ui = (Window)XamlReader.Parse(reader.ReadToEnd());
            Ui.SourceInitialized += delegate
            {
                int d = 1;
                Win.DwmSetWindowAttribute(new WindowInteropHelper(Ui).Handle, 20, ref d, 4);
            };
            Ui.Closed += delegate
            {
                Shutdown();
            };
            Ui.StateChanged += delegate
            {
                if (Ui.WindowState == WindowState.Minimized)
                    motion.Pause();
                else if (Ui.IsActive && motion.Source != null)
                    motion.Play();
            };
            Ui.Deactivated += delegate
            {
                if (motion.Source != null)
                    motion.Pause();
            };
            Ui.IsVisibleChanged += delegate
            {
                if (Ui.IsVisible)
                {
                    previewTimer.Start();
                    if (Selected != null && Selected.Video && motion.Source == null)
                        sample.SetVideo(Selected.Media);
                }
                else
                {
                    previewTimer.Stop();
                    if (motion.Source != null)
                    {
                        motion.Close();
                        motion.Source = null;
                    }
                }
            };
            Ui.Activated += delegate
            {
                Find<CheckBox>("AutoStart").IsChecked = Product.AutoStart;
                if (motion.Source != null)
                    motion.Play();
            };
            Ui.PreviewDragOver += delegate (object o, DragEventArgs e)
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Ui.Drop += delegate (object o, DragEventArgs e)
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                    Import(files[0]);
            };
            library = Find<ListBox>("Library");
            level = Find<Slider>("Level");
            status = Txt("Status");
            motion = sample.Movie;
            Find<Grid>("PictureHost").Children.Add(sample);
            stage = Find<Grid>("Stage");
            preview = Find<Grid>("Preview");
            hideDrag = Find<CheckBox>("HideDrag");
            preview.MouseLeftButtonDown += delegate (object sender, MouseButtonEventArgs e)
            {
                if (Selected == null || Selected.Scene || sample.SourceH <= 0)
                    return;
                if (showOriginal)
                {
                    SetFocus(e.GetPosition(preview));
                    e.Handled = true;
                    return;
                }

                last = e.GetPosition(preview);
                panning = preview.CaptureMouse();
            };
            preview.MouseWheel += delegate (object sender, MouseWheelEventArgs e)
            {
                if (Selected == null || Selected.Scene || showOriginal || choice.Mode != Framing.Auto)
                    return;
                AdjustZoom(e.Delta > 0 ? .05 : -.05);
                e.Handled = true;
            };
            preview.MouseMove += delegate (object sender, MouseEventArgs e)
            {
                if (!panning || e.LeftButton != MouseButtonState.Pressed)
                    return;
                Point at = e.GetPosition(preview);
                double w = sample.ActualWidth, h = sample.ActualHeight;
                var box = choice.Frame(w, h, sample.SourceW, sample.SourceH);
                if (choice.Pan(at.X - last.X, at.Y - last.Y, box, w, h))
                    Reframe();
                last = at;
            };
            preview.MouseLeftButtonUp += delegate
            {
                if (panning)
                {
                    panning = false;
                    preview.ReleaseMouseCapture();
                    PaintPreview();
                }
            };
            preview.LostMouseCapture += delegate
            {
                panning = false;
            };
            stage.SizeChanged += delegate
            {
                ResizePreview();
            };
            Ui.Loaded += delegate
            {
                RefreshBounds();
                previewTimer.Start();
                LoadExamples();
            };
            previewTimer.Tick += delegate
            {
                if (Ui.IsActive && Ui.WindowState != WindowState.Minimized)
                    RefreshBounds();
            };
            Btn("Adaptive").Click += delegate
            {
                Mode(Framing.Auto);
            };
            Btn("Fit").Click += delegate
            {
                Mode(Framing.Fit);
            };
            Btn("Cover").Click += delegate
            {
                Mode(Framing.Cover);
            };
            Btn("Soft").Click += delegate
            {
                Mode(Framing.Soft);
            };
            Btn("Reset").Click += delegate
            {
                Mode(choice.Mode);
            };
            hideDrag.Click += delegate
            {
                if (Active != null)
                {
                    Active.HideOnDrag = hideDrag.IsChecked == true;
                    MarkDirty();
                }
            };
            var autoStart = Find<CheckBox>("AutoStart");
            autoStart.IsChecked = Product.AutoStart;
            autoStart.Click += delegate
            {
                try
                {
                    Product.AutoStart = autoStart.IsChecked == true;
                }
                catch (Exception ex)
                {
                    autoStart.IsChecked = Product.AutoStart;
                    MessageBox.Show(Ui, ex.Message, Product.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            motion.MediaEnded += delegate
            {
                motion.Position = TimeSpan.Zero;
                if (Ui.IsActive)
                    motion.Play();
            };
            motion.MediaFailed += delegate
            {
                Txt("Detail").Text = "视频预览失败，请选用 H.264 编码的 MP4。";
            };
            compatibility = Find<CheckBox>("Compatibility");
            compatibility.Click += delegate
            {
                if (Active != null && !Active.Item.Scene)
                {
                    var options = Active.Options;
                    var wallpaper = Active.Item;
                    Start(wallpaper, options);
                }
            };
            collections.Add("Mine", personal);
            library.SelectionChanged += delegate
            {
                if (!changingList)
                    Preview();
            };
            library.MouseDoubleClick += delegate (object sender, MouseButtonEventArgs e)
            {
                if (ItemsControl.ContainerFromElement(library, e.OriginalSource as DependencyObject) != null)
                    Apply();
            };
            level.ValueChanged += delegate
            {
                if (Ui.IsVisible && Selected != null && !showOriginal)
                    clean = false;
                PaintPreview();
                if (Active != null)
                    try
                    {
                        Active.SetIntensity(Intensity);
                        MarkDirty();
                    }
                    catch (Exception ex)
                    {
                        Fail(ex);
                    }
            };
            Btn("Reveal").Click += delegate
            {
                showOriginal = !showOriginal;
                PaintPreview();
            };
            Btn("Clean").Click += delegate
            {
                if (showOriginal)
                    showOriginal = false;
                clean = !clean;
                PaintPreview();
            };
            Btn("Theme").Click += delegate
            {
                lightPreview = !lightPreview;
                PaintPreview();
            };
            Btn("Mine").Click += delegate
            {
                Page("Mine", null);
            };
            Btn("Workshop").Click += delegate
            {
                Page("Workshop", null);
            };
            Btn("BuiltIn").Click += delegate
            {
                Page("BuiltIn", null);
            };
            Btn("Refresh").Click += delegate
            {
                if (currentPage == "Mine")
                    return;
                collections.Remove(currentPage);
                Page(currentPage, null);
            };
            Find<TextBox>("Filter").TextChanged += delegate
            {
                if (!changingList)
                    ShowCollection(Selected);
            };
            Btn("Apply").Click += delegate
            {
                Apply();
            };
            Btn("Import").Click += delegate
            {
                OpenFileDialog select = new OpenFileDialog
                {
                    Title = "选择壁纸文件",
                    CheckFileExists = true,
                    Multiselect = false,
                    Filter = "图片、视频和 Wallpaper Engine 场景|*.jpg;*.jpeg;*.png;*.bmp;*.mp4;*.m4v;*.wmv;project.json;scene.pkg|图片|*.jpg;*.jpeg;*.png;*.bmp|视频|*.mp4;*.m4v;*.wmv|Wallpaper Engine 项目|project.json;scene.pkg"
                };
                if (select.ShowDialog(Ui) == true)
                    Import(select.FileName);
            };
            Btn("Stop").Click += delegate
            {
                Remove();
            };
            clock.Tick += delegate
            {
                Tick();
            };
            Ui.PreviewKeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape && Btn("Stop").IsEnabled)
                {
                    Remove();
                    e.Handled = true;
                }
            };
            Paper saved = null;
            if (persist && File.Exists(prefs))
                try
                {
                    string[] lines = File.ReadAllLines(prefs);
                    int a;
                    if (lines.Length >= 1 && Int32.TryParse(lines[0], out a))
                        level.Value = Math.Min(38, Math.Max(3, a));
                    if (lines.Length >= 2)
                    {
                        saved = Paper.Open(lines[1], "最近使用");
                        personal.Insert(0, saved);
                        remembered = saved;
                        recent = saved.Source;
                        if (!saved.Video && !saved.Scene)
                            localImage = saved.Source;
                        else if (lines.Length >= 7 && !String.IsNullOrWhiteSpace(lines[6]))
                            try
                            {
                                var lastImage = Paper.Open(lines[6], "本地");
                                if (!lastImage.Video && !lastImage.Scene)
                                {
                                    localImage = lastImage.Source;
                                    personal.Insert(0, lastImage);
                                }
                            }
                            catch
                            {
                            }

                        int mode;
                        if (lines.Length >= 6 && int.TryParse(lines[2], out mode) && mode >= 0 && mode <= 3)
                        {
                            prior = new LayoutOptions
                            {
                                Mode = (Framing)mode,
                                X = ReadAnchor(lines[3]),
                                Y = ReadAnchor(lines[4])
                            };
                            double z;
                            if (lines.Length >= 8 && double.TryParse(lines[7], NumberStyles.Float, CultureInfo.InvariantCulture, out z) && z >= 1 && z <= 1.8)
                                prior.Zoom = z;
                            else if (prior.Mode == Framing.Auto)
                                prior.Reset();
                            hideDrag.IsChecked = lines[5] == "1";
                            compatibility.IsChecked = lines.Length >= 10 && lines[9] == "popup";
                        }
                    }
                }
                catch
                {
                }

            Page("Mine", saved);
            Tell("未应用   ·   选择壁纸后可预览");
        }

        void LoadExamples()
        {
            var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "examples");
            foreach (string name in new[] { "雾紫山谷", "潮汐之夜", "琥珀落日" })
            {
                var path = Path.Combine(folder, name + ".png");
                if (!File.Exists(path) || personal.Any(it => String.Equals(it.Source, path, StringComparison.OrdinalIgnoreCase)))
                    continue;
                try
                {
                    personal.Add(Paper.Open(path, "示例"));
                }
                catch (IOException)
                {
                }
            }

            if (currentPage == "Mine")
                ShowCollection(Selected);
        }

        void Page(string page, Paper select)
        {
            currentPage = page;
            changingList = true;
            Find<TextBox>("Filter").Clear();
            changingList = false;
            Btn("Refresh").Visibility = page == "Mine" ? Visibility.Collapsed : Visibility.Visible;
            foreach (string id in new[] { "Mine", "Workshop", "BuiltIn" })
            {
                Btn(id).Background = (Brush)Ui.Resources[page == id ? "Accent" : "Control"];
                Btn(id).Foreground = page == id ? (Brush)Ui.Resources["Ink"] : Brushes.White;
            }

            if (!collections.ContainsKey(page) && loading.Add(page))
            {
                // Only enumerate Workshop files after the user selects this tab.
                // Frozen thumbnails cross the dispatcher boundary with their metadata.
                ThreadPool.QueueUserWorkItem(delegate
                {
                    List<Paper> items;
                    try
                    {
                        items = Paper.Scan(page == "BuiltIn");
                    }
                    catch
                    {
                        items = new List<Paper>();
                    }

                    if (Ui.Dispatcher.HasShutdownStarted)
                        return;
                    Ui.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (done)
                            return;
                        loading.Remove(page);
                        collections[page] = items;
                        if (currentPage == page)
                            ShowCollection(null);
                    }));
                });
            }

            ShowCollection(select);
        }

        void ShowCollection(Paper select)
        {
            List<Paper> items;
            if (!collections.TryGetValue(currentPage, out items))
                items = new List<Paper>();
            var filter = Find<TextBox>("Filter").Text.Trim();
            var list = items.Where(p => p.Title.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            var previous = Selected;
            changingList = true;
            library.ItemsSource = list;
            library.SelectedItem = list.Contains(select) ? select : list.FirstOrDefault();
            changingList = false;
            if (Selected != null)
                library.ScrollIntoView(Selected);
            Txt("Empty").Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Txt("Empty").Text = loading.Contains(currentPage) ? "正在读取壁纸…" : filter.Length > 0 ? "没有匹配的壁纸" : currentPage == "Mine" ? "拖入图片、视频或项目文件，开始预览。" : "暂未找到壁纸。打开 Wallpaper Engine 后刷新，或直接拖入 project.json。";
            if (Selected != previous || Selected == null)
                Preview();
        }

        internal void Import(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    path = Path.Combine(path, "project.json");
                var it = Paper.Open(path, "本地");
                personal.RemoveAll(p => p.Source.Equals(it.Source, StringComparison.OrdinalIgnoreCase));
                personal.Insert(0, it);
                Page("Mine", it);
                if (Active == null)
                    Tell("已载入   ·   点击应用即可显示");
            }
            catch (Exception e)
            {
                Tell(e is IOException ? e.Message : "文件无法打开，请检查项目格式。", true);
            }
        }

        static double ReadAnchor(string s)
        {
            double n;
            return Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && n >= 0 && n <= 1 ? n : -1;
        }

        void RefreshBounds()
        {
            IntPtr h = Active != null ? Active.Status.Target : previewTarget;
            if (!Win.Visible(h))
            {
                h = Win.Target();
                previewTarget = h;
            }

            Txt("Connection").Text = h == IntPtr.Zero ? "等待 Muse" : Win.IsIconic(h) ? "Muse 已最小化" : "Muse 已连接";
            if (h == IntPtr.Zero)
            {
                winW = 0;
                winH = 0;
            }

            var r = Win.DesignBounds(h);
            if (r.W > 0 && r.H > 0)
            {
                winW = r.W;
                winH = r.H;
            }

            ResizePreview();
        }

        void ResizePreview()
        {
            double w = stage.ActualWidth, h = stage.ActualHeight;
            if (w < 1 || h < 1)
                return;
            double aspect = winH > 0 ? (double)winW / winH : 16.0 / 9;
            if (showOriginal && sample.SourceH > 0)
                aspect = sample.SourceW / sample.SourceH;
            preview.Width = Math.Min(w, h * aspect);
            preview.Height = Math.Min(h, w / aspect);
            string size = winH > 0 ? winW + " × " + winH : "未检测到窗口";
            bool canPin = Selected != null && !Selected.Scene;
            Txt("Dims").Text = showOriginal ? "点击原图选择焦点" : Product.Host + "   " + size + (!canPin ? "" : choice.Mode == Framing.Auto ? "   ·   缩放 " + Math.Round(100 * choice.Zoom) + "%" : "   ·   拖动预览调整位置");
            Find<Canvas>("PinLayer").Visibility = showOriginal && canPin ? Visibility.Visible : Visibility.Collapsed;
            if (showOriginal && canPin && sample.SourceH > 0)
            {
                Point pin = choice.Mode == Framing.Auto ? choice.Focus(sample.SourceW / sample.SourceH) : new Point(.5, .5);
                var marker = Find<Grid>("Pin");
                Canvas.SetLeft(marker, preview.Width * pin.X - 10);
                Canvas.SetTop(marker, preview.Height * pin.Y - 10);
            }
        }

        internal void SetFocus(Point p)
        {
            if (sample.SourceW <= 0 || sample.SourceH <= 0 || preview.ActualWidth < 1 || preview.ActualHeight < 1)
                return;
            choice.Mode = Framing.Auto;
            choice.X = Math.Min(1, Math.Max(0, p.X / preview.ActualWidth));
            choice.Y = Math.Min(1, Math.Max(0, p.Y / preview.ActualHeight));
            showOriginal = false;
            PaintPreview();
            Reframe();
        }

        internal void AdjustZoom(double by)
        {
            choice.Zoom = Math.Max(1, Math.Min(1.8, Math.Round(choice.Zoom + by, 2)));
            PaintPreview();
            Reframe();
        }

        void Mode(Framing m)
        {
            choice.Mode = m;
            choice.Reset();
            showOriginal = false;
            PaintPreview();
            Reframe();
        }

        void Reframe()
        {
            sample.Configure(showOriginal ? new LayoutOptions { Mode = Framing.Fit } : choice);
            if (Active != null && Selected != null && Active.Item.Source == Selected.Source)
            {
                Active.Layout(choice);
                MarkDirty();
            }
        }

        void Preview()
        {
            motion.Close();
            motion.Source = null;
            sample.SetImage(null);
            showOriginal = false;
            clean = true;
            var it = Selected;
            var opt = it != null && Active != null && Active.Item.Source == it.Source ? Active.Options : (it != null && it.Source == recent ? prior : null);
            choice.Reset();
            choice.Mode = Framing.Auto;
            if (opt != null)
            {
                choice.Mode = opt.Mode;
                choice.X = opt.X;
                choice.Y = opt.Y;
                choice.Zoom = opt.Zoom;
            }

            Find<System.Windows.Controls.Primitives.UniformGrid>("ModeBar").IsEnabled = it != null && !it.Scene;
            compatibility.IsEnabled = it == null || !it.Scene;
            Btn("Apply").IsEnabled = Btn("Clean").IsEnabled = it != null;
            Btn("Reveal").IsEnabled = it != null && !it.Scene;
            Txt("Caption").Text = it == null ? "请选择壁纸" : it.Title;
            Txt("Caption").ToolTip = it == null ? null : it.Source;
            if (it != null)
                try
                {
                    if (it.Video)
                    {
                        if (Ui.IsVisible)
                            sample.SetVideo(it.Media);
                        if (!Ui.IsActive)
                            motion.Pause();
                    }
                    else if (!String.IsNullOrEmpty(it.Preview))
                        sample.SetImage(Paper.Picture(it.Preview, 1080));
                }
                catch
                {
                    Txt("Detail").Text = "无法读取预览，请检查源文件。";
                }

            PaintPreview();
        }

        void PaintPreview()
        {
            Txt("Percent").Text = Intensity + "%";
            Btn("Reveal").Content = showOriginal ? "返回" : "原图定焦";
            Btn("Clean").Content = clean ? "阅读预览" : "查看取景";
            sample.Opacity = showOriginal || clean ? 1 : Intensity / 100.0;
            bool reading = !showOriginal && !clean && Selected != null;
            Btn("Theme").Visibility = Find<Viewbox>("Mock").Visibility = reading ? Visibility.Visible : Visibility.Collapsed;
            Btn("Theme").Content = lightPreview ? "深色预览" : "浅色预览";
            preview.Background = lightPreview && reading ? Brushes.WhiteSmoke : (Brush)Ui.Resources["PreviewDark"];
            System.Windows.Documents.TextElement.SetForeground(Find<Grid>("MockText"), lightPreview ? Brushes.Black : Brushes.White);
            for (int i = 0; i < 4; i++)
            {
                Button b = Btn(new[] { "Adaptive", "Fit", "Cover", "Soft" }[i]);
                bool active = Selected != null && !Selected.Scene && (int)choice.Mode == i;
                b.Background = (Brush)Ui.Resources[active ? "Accent" : "Control"];
                b.Foreground = active ? (Brush)Ui.Resources["Ink"] : Brushes.White;
            }

            var it = Selected;
            var detail = Txt("Detail");
            if (it == null)
                detail.Text = "拖入图片、视频或场景项目即可预览。";
            else if (it.Scene)
                detail.Text = "场景由 Wallpaper Engine 自行取景，预览仅显示封面。";
            else if (showOriginal)
                detail.Text = "点一下想保留的位置，例如人物的眼睛。窗口改变时会自动重新取景。";
            else if (choice.Mode == Framing.Cover)
                detail.Text = "铺满窗口，超出部分会被裁切。拖动预览选择要保留的区域。";
            else if (choice.Mode == Framing.Fit)
                detail.Text = "等比显示完整画面，留白处保留 " + Product.Host + " 原色。";
            else if (choice.Mode == Framing.Soft)
                detail.Text = "保留完整画面。宽屏中的竖图自动靠右，静态图边缘柔和过渡。";
            else
                detail.Text = "拖动预览平移，滚轮缩放。点「原图定焦」可指定要保留的主体。";
            preview.Cursor = it == null || it.Scene ? Cursors.Arrow : showOriginal ? Cursors.Cross : Cursors.SizeAll;
            sample.Configure(showOriginal ? new LayoutOptions { Mode = Framing.Fit } : choice);
            ResizePreview();
        }

        void Tell(string text, bool error = false)
        {
            if (status.Text == text)
                return;
            status.Text = text;
            status.ToolTip = text;
            status.Foreground = error ? new SolidColorBrush(Color.FromRgb(255, 181, 142)) : (Brush)Ui.Resources["Accent"];
        }

        void MarkDirty()
        {
            dirty = true;
            edits.Restart();
        }

        void Save()
        {
            if (Active == null)
                return;
            dirty = false;
            remembered = Active.Item;
            recent = Active.Item.Source;
            prior = Active.Options.Copy();
            if (!Active.Item.Video && !Active.Item.Scene)
                localImage = recent;
            if (persist)
                try
                {
                    Product.WriteSettings(new[]
                    {
                        Intensity.ToString(), recent, ((int)prior.Mode).ToString(),
                        prior.X.ToString("R", CultureInfo.InvariantCulture),
                        prior.Y.ToString("R", CultureInfo.InvariantCulture),
                        hideDrag.IsChecked == true ? "1" : "0", localImage ?? "",
                        prior.Zoom.ToString("R", CultureInfo.InvariantCulture),
                        "active", Active.PreferChild ? "child" : "popup"
                    });
                }
                catch
                {
                    if (Error != null)
                        Error("壁纸设置保存失败，请检查程序目录写入权限。");
                }
        }

        internal void Waiting()
        {
            Tell("等待 " + Product.Host + " 窗口或壁纸引擎，准备好后自动恢复");
            Btn("Stop").IsEnabled = true;
        }

        internal void Remove()
        {
            if (ManualChange != null)
                ManualChange();
            Stop();
            try
            {
                if (persist && File.Exists(prefs))
                {
                    var lines = File.ReadAllLines(prefs).ToList();
                    while (lines.Count < 9)
                        lines.Add("");
                    lines[8] = "paused";
                    Product.WriteSettings(lines.ToArray());
                }

                Tell("已移除壁纸，重新应用后恢复自动显示");
            }
            catch
            {
                Tell("本次已移除，未能保存暂停状态", true);
            }
        }

        internal bool Resume()
        {
            var saved = remembered;
            if (saved == null)
                return false;
            int pid;
            if (Win.Target() == IntPtr.Zero || (saved.Scene && Paper.Engine(out pid) == null))
            {
                Waiting();
                return false;
            }

            Start(saved, prior ?? new LayoutOptions());
            return true;
        }

        internal void Apply()
        {
            var it = Selected;
            if (it == null)
                return;
            if (it.Scene)
            {
                int pid;
                if (Paper.Engine(out pid) == null)
                {
                    Tell("先启动 Wallpaper Engine，再应用场景。", true);
                    return;
                }
            }

            if (Win.Target() == IntPtr.Zero)
            {
                Tell("请先打开 " + Product.Host + " 主窗口，再点应用。", true);
                return;
            }

            if (ManualChange != null)
                ManualChange();
            Start(it, choice);
        }

        void Start(Paper it, LayoutOptions framing)
        {
            Stop();
            try
            {
                Active = new Playback(new WindowInteropHelper(Ui).EnsureHandle(), null, compatibility.IsChecked != true);
                Active.Layout(framing);
                Active.HideOnDrag = hideDrag.IsChecked == true;
                Active.Start(it, Intensity);
                MarkDirty();
                Btn("Stop").IsEnabled = true;
                Tick();
                if (Active != null)
                    clock.Start();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        void Fail(Exception error)
        {
            Stop();
            Tell(error.Message, true);
            if (Error != null)
                Error(error.Message);
        }

        internal void Tick()
        {
            if (Active == null)
                return;
            try
            {
                Active.Check();
                var s = Active.Status;
                if (dirty && s.Ready && edits.ElapsedMilliseconds >= 450)
                    Save();
                string message;
                if (s.Waiting && s.Ready)
                    message = "等待 " + Product.Host + " 窗口，打开后自动恢复";
                else if (s.Hidden && s.Handle != IntPtr.Zero)
                    message = "已暂隐，窗口还原后恢复";
                else if (!s.Ready)
                    message = "正在载入";
                else if (Active.Item.Scene)
                    message = "场景播放中";
                else
                    message = s.Embedded ? "已嵌入 Muse" : "正在显示（兼容模式）";
                Tell(message + "   ·   " + Active.Item.Title);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        internal void Stop()
        {
            clock.Stop();
            if (Active != null)
            {
                var prev = Active;
                if (prev.Status.Ready)
                    Save();
                Active = null;
                prev.Dispose();
            }

            Btn("Stop").IsEnabled = false;
        }

        internal void Shutdown()
        {
            if (done)
                return;
            done = true;
            previewTimer.Stop();
            Stop();
            motion.Close();
        }
    }

    internal static class App
    {
        [STAThread]
        static void Main(string[] args)
        {
            Win.DPI();
            bool first;
            bool background = args.Length == 1 && args[0] == "--background";
            bool resume = args.Length == 1 && args[0] == "--resume";
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + Product.Id + "-ShowPanel"))
            using (Mutex mutex = new Mutex(true, @"Local\" + Product.Id + "-AB325C77", out first))
            {
                if (!first)
                {
                    if (!background && !resume)
                        show.Set();
                    return;
                }

                try
                {
                    var app = new Application
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown
                    };
                    using (var tray = new TrayHost(app, show))
                    {
                        app.Startup += delegate
                        {
                            tray.Start(background, resume);
                        };
                        app.Run();
                    }
                }
                catch (Exception e)
                {
                    if (!background)
                        MessageBox.Show(e.Message, Product.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }
    }
}

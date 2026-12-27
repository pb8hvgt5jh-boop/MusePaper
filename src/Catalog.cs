using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace MusePaper
{
    internal sealed class Paper
    {
        public string Source, Media, Preview, Kind, Origin, Label;
        public string Title
        {
            get
            {
                return Label;
            }
        }

        public string Sub
        {
            get
            {
                return Origin + "   ·   " + Kind;
            }
        }

        public BitmapSource Thumb { get; private set; }

        public bool Scene
        {
            get
            {
                return Kind == "场景";
            }
        }

        public bool Video
        {
            get
            {
                return Kind == "视频";
            }
        }

        public override string ToString()
        {
            return Label;
        }

        public static string Local(string f)
        {
            string p = Path.GetFullPath(f);
            if (p.StartsWith(@"\\") || p.IndexOfAny(new[] { '\r', '\n', '"' }) >= 0 || p.IndexOf(':', 2) >= 0 || !File.Exists(p))
                throw new IOException("请选用本机上可读取的文件。");
            return p;
        }

        static string Within(string dir, string file)
        {
            if (String.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file))
                return null;
            string s = Path.GetFullPath(Path.Combine(dir, file));
            if (!s.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return null;
            return File.Exists(s) ? Local(s) : null;
        }

        public static BitmapSource Picture(string file, int pixels)
        {
            if (String.IsNullOrEmpty(file))
                return null;
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var d = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                int x = d.Frames[0].PixelWidth, y = d.Frames[0].PixelHeight;
                if (x < 1 || y < 1 || x * (long)y > 160000000L)
                    throw new InvalidDataException("图片像素过大，建议使用 4K 或更小尺寸。");
                fs.Position = 0;
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.StreamSource = fs;
                if (x > pixels || y > pixels)
                {
                    if (x >= y)
                        b.DecodePixelWidth = pixels;
                    else
                        b.DecodePixelHeight = pixels;
                }

                b.EndInit();
                b.Freeze();
                return b;
            }
        }

        static string Field(Dictionary<string, object> d, string name)
        {
            object value;
            return d.TryGetValue(name, out value) ? value as string : null;
        }

        static bool VideoExt(string s)
        {
            return s == ".mp4" || s == ".m4v" || s == ".wmv";
        }

        public static Paper Open(string file, string source)
        {
            string p = Local(file), dir = Path.GetDirectoryName(p), ext = Path.GetExtension(p).ToLowerInvariant();
            Paper it = new Paper
            {
                Source = p,
                Media = p,
                Label = Path.GetFileNameWithoutExtension(p),
                Origin = source
            };
            if (ext == ".pkg")
            {
                if (!Path.GetFileName(p).Equals("scene.pkg", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("场景请选 project.json 或同目录的 scene.pkg。");
                return Open(Path.Combine(dir, "project.json"), source);
            }

            if (ext == ".json")
            {
                if (!Path.GetFileName(p).Equals("project.json", StringComparison.OrdinalIgnoreCase) || new FileInfo(p).Length > 8388608)
                    throw new IOException("请选择 Wallpaper Engine 项目中的 project.json。");
                var json = new JavaScriptSerializer
                {
                    MaxJsonLength = 8388608,
                    RecursionLimit = 96
                };
                var raw = json.DeserializeObject(File.ReadAllText(p, Encoding.UTF8)) as Dictionary<string, object>;
                if (raw == null)
                    throw new IOException("项目格式无效。");
                var d = new Dictionary<string, object>(raw, StringComparer.OrdinalIgnoreCase);
                string t = (Field(d, "type") ?? "").Trim().ToLowerInvariant();
                string entry = Field(d, "file") ?? "";
                string target = Within(dir, entry);
                if (t == "scene" && (entry.Equals("scene.json", StringComparison.OrdinalIgnoreCase) || entry.Equals("scene.pkg", StringComparison.OrdinalIgnoreCase)) && (target != null || Within(dir, "scene.pkg") != null))
                    it.Kind = "场景";
                else if (t == "video" && target != null && VideoExt(Path.GetExtension(target).ToLowerInvariant()))
                {
                    it.Kind = "视频";
                    it.Media = target;
                }
                else
                    throw new IOException("仅支持标准场景和本地 MP4、M4V、WMV 视频项目。");
                it.Preview = Within(dir, Field(d, "preview"));
                string title = Field(d, "title");
                it.Label = String.IsNullOrWhiteSpace(title) ? new DirectoryInfo(dir).Name : title.Replace('\n', ' ').Replace('\r', ' ').Trim();
            }
            else if (VideoExt(ext))
                it.Kind = "视频";
            else if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
            {
                it.Kind = "图片";
                it.Preview = p;
            }
            else
                throw new IOException("请选择 JPG、PNG、BMP、MP4、M4V、WMV 或场景项目。");
            try
            {
                it.Thumb = Picture(it.Preview, 180);
            }
            catch
            {
                if (it.Kind == "图片")
                    throw new IOException("无法解码图片。请检查文件是否完整。");
                it.Preview = null;
            }

            return it;
        }

        public static string Engine(out int pid)
        {
            pid = 0;
            foreach (string name in new[] { "wallpaper64", "wallpaper32" })
                foreach (Process p in Process.GetProcessesByName(name))
                    using (p)
                        try
                        {
                            string bin = p.MainModule.FileName;
                            string dir = Path.GetDirectoryName(bin);
                            if (!Path.GetFileName(dir).Equals("wallpaper_engine", StringComparison.OrdinalIgnoreCase)
                                || !String.Equals(Path.GetFileName(bin), name + ".exe", StringComparison.OrdinalIgnoreCase)
                                || !String.Equals(FileVersionInfo.GetVersionInfo(bin).ProductName, "Wallpaper Engine", StringComparison.OrdinalIgnoreCase))
                                continue;
                            pid = p.Id;
                            return bin;
                        }
                        catch
                        {
                        }

            return null;
        }

        public static List<Paper> Scan(bool presets)
        {
            int pid;
            string exe = Engine(out pid);
            List<Paper> list = new List<Paper>();
            string folder;
            try
            {
                string home;
                if (exe != null)
                    home = Path.GetDirectoryName(exe);
                else
                {
                    var steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                    if (String.IsNullOrWhiteSpace(steam))
                        steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
                    home = Path.Combine(steam, @"steamapps\common\wallpaper_engine");
                }

                folder = Path.GetFullPath(Path.Combine(home, presets ? @"projects\defaultprojects" : @"..\..\workshop\content\431960"));
                if (folder.StartsWith(@"\\"))
                    return list;
            }
            catch
            {
                return list;
            }

            if (Directory.Exists(folder))
                try
                {
                    foreach (string dir in Directory.GetDirectories(folder))
                    {
                        try
                        {
                            list.Add(Open(Path.Combine(dir, "project.json"), presets ? "内置" : "创意工坊"));
                        }
                        catch
                        {
                        }

                        if (list.Count >= 200)
                            break;
                    }
                }
                catch
                {
                }

            list.Sort((x, y) => String.Compare(x.Label, y.Label, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }
    }
}

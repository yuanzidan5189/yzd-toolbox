using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace YzdSetup
{
    // ============================================================
    //  袁紫淡工具箱 · 引导式安装器
    //  只有一个文件；每次打开都从我们自己的仓库拉取清单，
    //  有新版就下载安装，没有就直接启动。
    // ============================================================
    static class Program
    {
        public const string Ver = "1.0";
        public const string Owner = "yuanzidan5189";
        public const string RepoName = "yzd-toolbox";

        public static string InstallDir
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("YZD_INSTALL_DIR");
                if (!string.IsNullOrEmpty(env)) return env;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    @"Programs\YzdToolbox");
            }
        }

        public static string Marker { get { return Path.Combine(InstallDir, "version.txt"); } }

        public static readonly string[] ManifestHosts = new string[]
        {
            "https://api.github.com/repos/" + Owner + "/" + RepoName + "/contents/update.json",
            "https://gh-proxy.org/https://raw.githubusercontent.com/" + Owner + "/" + RepoName + "/main/update.json",
            "https://ghproxy.net/https://raw.githubusercontent.com/" + Owner + "/" + RepoName + "/main/update.json",
            "https://raw.githubusercontent.com/" + Owner + "/" + RepoName + "/main/update.json"
        };

        [STAThread]
        static void Main(string[] args)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            ServicePointManager.DefaultConnectionLimit = 32;
            ServicePointManager.Expect100Continue = false;

            if (args != null && args.Length > 0)
            {
                if (args[0] == "--check")
                {
                    string outp = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "yzd_setup_check.txt");
                    File.WriteAllText(outp, Core.Report(), new UTF8Encoding(false));
                    return;
                }
                if (args[0] == "--silent")
                {
                    string outp = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "yzd_setup_silent.txt");
                    File.WriteAllText(outp, Core.RunSilent(), new UTF8Encoding(false));
                    return;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }
    }

    // ------------------------------------------------------------ 核心逻辑
    class Manifest
    {
        public string Version = "";
        public long Size;
        public string Md5 = "";
        public string Asset = "";
        public string Notes = "";
        public string[] Urls = new string[0];
    }

    static class Core
    {
        public static string InstalledVersion()
        {
            try
            {
                if (File.Exists(Program.Marker))
                    return File.ReadAllText(Program.Marker, Encoding.UTF8).Trim();
            }
            catch { }
            return "";
        }

        public static Manifest Fetch()
        {
            foreach (var host in Program.ManifestHosts)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(host + (host.Contains("api.github.com") ? "?t=" + DateTime.Now.Ticks : ""));
                    req.Timeout = 20000;
                    req.UserAgent = "YzdSetup/" + Program.Ver;
                    req.KeepAlive = false;
                    if (host.Contains("api.github.com")) req.Accept = "application/vnd.github+json";

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string body = sr.ReadToEnd();
                        string json = body;
                        if (host.Contains("api.github.com"))
                        {
                            var m = Regex.Match(body, "\"content\"\\s*:\\s*\"([^\"]+)\"");
                            if (!m.Success) continue;
                            string b64 = m.Groups[1].Value.Replace("\\n", "").Replace("\\r", "").Replace("\n", "").Replace("\r", "").Replace(" ", "");
                            json = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                        }
                        if (!json.Contains("\"version\"")) continue;

                        var man = new Manifest();
                        man.Version = Str(json, "version");
                        man.Size = Num(json, "size");
                        man.Md5 = Str(json, "md5");
                        man.Asset = Str(json, "asset");
                        man.Notes = Str(json, "notes");
                        man.Urls = Urls(json, "urls");
                        if (man.Urls.Length > 0) return man;
                    }
                }
                catch { }
            }
            return null;
        }

        static string Str(string body, string key)
        {
            var m = Regex.Match(body, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : "";
        }

        static long Num(string body, string key)
        {
            var m = Regex.Match(body, "\"" + key + "\"\\s*:\\s*(\\d+)");
            long v; return m.Success && long.TryParse(m.Groups[1].Value, out v) ? v : 0;
        }

        static string[] Urls(string body, string key)
        {
            var m = Regex.Match(body, "\"" + key + "\"\\s*:\\s*\\[(.*?)\\]", RegexOptions.Singleline);
            if (!m.Success) return new string[0];
            var list = new List<string>();
            foreach (Match u in Regex.Matches(m.Groups[1].Value, "\"([^\"]+)\""))
                list.Add(u.Groups[1].Value);
            return list.ToArray();
        }

        public static string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine("YzdSetup " + Program.Ver);
            sb.AppendLine("安装目录: " + Program.InstallDir);
            sb.AppendLine("已安装版本: " + (InstalledVersion().Length == 0 ? "(未安装)" : InstalledVersion()));
            var man = Fetch();
            if (man == null) { sb.AppendLine("云端清单: 读取失败"); return sb.ToString(); }
            sb.AppendLine("云端版本: " + man.Version);
            sb.AppendLine("包名: " + man.Asset + "  " + (man.Size / 1048576) + " MB");
            sb.AppendLine("MD5: " + man.Md5);
            sb.AppendLine("下载源: " + man.Urls.Length + " 个");
            sb.AppendLine("决策: " + (NeedUpdate(man) ? "需要下载安装" : "已是最新，可直接启动"));
            return sb.ToString();
        }

        public static bool NeedUpdate(Manifest man)
        {
            string cur = InstalledVersion();
            if (cur.Length == 0) return true;
            return !string.Equals(cur, man.Version, StringComparison.OrdinalIgnoreCase);
        }

        public static string RunSilent()
        {
            var sb = new StringBuilder();
            var man = Fetch();
            if (man == null) return "清单读取失败";
            sb.AppendLine("云端 " + man.Version + "，本地 " + (InstalledVersion().Length == 0 ? "未安装" : InstalledVersion()));
            if (!NeedUpdate(man)) return sb.AppendLine("已是最新").ToString();

            string pkg = Path.Combine(Path.GetTempPath(), "yzd_pkg_" + man.Version + ".zip");
            if (!Download(man, pkg, null)) return sb.AppendLine("下载失败").ToString();
            sb.AppendLine("下载完成 " + new FileInfo(pkg).Length + " 字节，MD5 校验通过");
            string err = Install(pkg, man.Version, null);
            sb.AppendLine(err == null ? "安装完成: " + Program.InstallDir : "安装失败: " + err);
            return sb.ToString();
        }

        public static bool Download(Manifest man, string target, Action<long, long> progress)
        {
            foreach (var url in man.Urls)
            {
                string tmp = target + ".part";
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 60000;
                    req.UserAgent = "YzdSetup/" + Program.Ver;
                    req.AllowAutoRedirect = true;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var s = resp.GetResponseStream())
                    using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                    {
                        long total = man.Size > 0 ? man.Size : resp.ContentLength;
                        byte[] buf = new byte[1 << 16];
                        long done = 0; int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            fs.Write(buf, 0, n);
                            done += n;
                            if (progress != null) progress(done, total);
                        }
                    }

                    if (File.Exists(target)) File.Delete(target);
                    File.Move(tmp, target);

                    if (man.Size > 0 && new FileInfo(target).Length != man.Size) continue;
                    if (man.Md5.Length > 0 && Md5File(target) != man.Md5) continue;
                    return true;
                }
                catch
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
            return false;
        }

        public static string Md5File(string path)
        {
            using (var md5 = MD5.Create())
            using (var fs = File.OpenRead(path))
            {
                var sb = new StringBuilder();
                foreach (var b in md5.ComputeHash(fs)) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // 解压安装 + 写版本标记
        public static string Install(string zipPath, string version, Action<string> log)
        {
            try
            {
                string dir = Program.InstallDir;
                Directory.CreateDirectory(dir);

                if (log != null) log("解压到 " + dir);
                using (var archive = ZipFile.OpenRead(zipPath))
                {
                    foreach (var e in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(e.Name)) continue;   // 目录项
                        string dst = Path.Combine(dir, e.FullName.Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        e.ExtractToFile(dst, true);
                    }
                }

                File.WriteAllText(Program.Marker, version, new UTF8Encoding(false));
                CreateShortcut();
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        static void CreateShortcut()
        {
            try
            {
                string bat = Path.Combine(Program.InstallDir, "start_yzd.bat");
                if (!File.Exists(bat)) return;

                string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                                          "袁紫淡工具箱.lnk");
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                dynamic sh = Activator.CreateInstance(t);
                dynamic sc = sh.CreateShortcut(lnk);
                sc.TargetPath = bat;
                sc.WorkingDirectory = Program.InstallDir;
                sc.IconLocation = Path.Combine(Program.InstallDir, @"app\Assets\icon.ico");
                sc.Save();
            }
            catch { }
        }

        public static void Launch()
        {
            try
            {
                string bat = Path.Combine(Program.InstallDir, "start_yzd.bat");
                if (File.Exists(bat))
                    Process.Start(new ProcessStartInfo(bat) { WorkingDirectory = Program.InstallDir, UseShellExecute = true });
            }
            catch { }
        }
    }

    // ------------------------------------------------------------ 界面
    class SetupForm : Form
    {
        Label _title, _sub, _status, _detail;
        ProgressBar _bar;
        Button _action, _launch, _close;
        volatile bool _busy;
        Manifest _man;

        public SetupForm()
        {
            Text = "袁紫淡工具箱 · 安装程序";
            ClientSize = new Size(520, 260);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(250, 250, 252);
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _title = new Label();
            _title.Text = "袁紫淡工具箱";
            _title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            _title.Location = new Point(22, 18);
            _title.Size = new Size(300, 30);
            Controls.Add(_title);

            _sub = new Label();
            _sub.Text = "引导式安装：每次打开都从云端拉取最新版";
            _sub.ForeColor = Color.Gray;
            _sub.Location = new Point(24, 50);
            _sub.Size = new Size(470, 20);
            Controls.Add(_sub);

            _status = new Label();
            _status.Text = "正在获取云端版本信息…";
            _status.Location = new Point(24, 86);
            _status.Size = new Size(470, 20);
            Controls.Add(_status);

            _bar = new ProgressBar();
            _bar.Location = new Point(24, 112);
            _bar.Size = new Size(470, 16);
            Controls.Add(_bar);

            _detail = new Label();
            _detail.Text = "";
            _detail.ForeColor = Color.FromArgb(15, 108, 189);
            _detail.Location = new Point(24, 134);
            _detail.Size = new Size(470, 20);
            Controls.Add(_detail);

            _action = MakeButton("开始安装", 24, 176, 150, delegate { StartInstall(); });
            Controls.Add(_action);

            _launch = MakeButton("启动工具箱", 186, 176, 130, delegate { Core.Launch(); });
            _launch.Enabled = false;
            Controls.Add(_launch);

            _close = MakeButton("关闭", 328, 176, 90, delegate { Close(); });
            Controls.Add(_close);

            var hint = new Label();
            hint.Text = "安装位置: " + Program.InstallDir;
            hint.ForeColor = Color.Gray;
            hint.Location = new Point(24, 220);
            hint.Size = new Size(470, 20);
            Controls.Add(hint);

            Load += delegate { CheckAsync(); };
        }

        Button MakeButton(string text, int x, int y, int w, EventHandler onClick)
        {
            var b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 34);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(215, 215, 220);
            b.Click += onClick;
            return b;
        }

        void CheckAsync()
        {
            var th = new Thread(delegate ()
            {
                Manifest man = null;
                try { man = Core.Fetch(); } catch { }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _man = man;
                        if (man == null)
                        {
                            _status.Text = "无法获取云端版本（请检查网络）";
                            _action.Text = "重试";
                            return;
                        }
                        string cur = Core.InstalledVersion();
                        _status.Text = "云端版本 " + man.Version + "　|　已安装 " + (cur.Length == 0 ? "无" : cur);
                        if (!Core.NeedUpdate(man))
                        {
                            _action.Text = "重新安装";
                            _launch.Enabled = true;
                            _detail.Text = "已是最新，可直接启动";
                        }
                        else
                        {
                            _action.Text = cur.Length == 0 ? "开始安装" : "更新到最新版";
                            _detail.Text = man.Asset + "　" + (man.Size / 1048576) + " MB";
                            StartInstall();     // 按需求：打开即自动拉取安装
                        }
                    });
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void StartInstall()
        {
            if (_busy || _man == null) return;
            _busy = true;
            _action.Enabled = false;
            _launch.Enabled = false;

            var man = _man;
            var th = new Thread(delegate ()
            {
                string pkg = Path.Combine(Path.GetTempPath(), "yzd_pkg_" + man.Version + ".zip");
                SetText("正在下载 " + man.Asset + "…");

                bool ok = Core.Download(man, pkg, delegate (long done, long total)
                {
                    int pct = total > 0 ? (int)(done * 100 / total) : 0;
                    SetBar(pct);
                    SetDetail("已下载 " + (done / 1048576) + " / " + (total / 1048576) + " MB　" + pct + "%");
                });

                if (!ok)
                {
                    SetText("下载失败，可点「重试」");
                    SetBusy(false);
                    return;
                }

                SetDetail("下载完成，校验并解压…");
                string err = Core.Install(pkg, man.Version, delegate (string s) { SetText(s); });
                try { File.Delete(pkg); } catch { }

                if (err == null)
                {
                    SetBar(100);
                    SetText("安装完成：" + man.Version);
                    SetDetail("位置 " + Program.InstallDir);
                    SetBusy(false);
                    SetLaunch(true);
                    // 首次安装后自动启动
                    Thread.Sleep(600);
                    Core.Launch();
                }
                else
                {
                    SetText("安装失败: " + err);
                    SetBusy(false);
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        void SetText(string s) { Safe(delegate { _status.Text = s; }); }
        void SetDetail(string s) { Safe(delegate { _detail.Text = s; }); }
        void SetBar(int v) { Safe(delegate { try { _bar.Value = Math.Max(0, Math.Min(100, v)); } catch { } }); }
        void SetBusy(bool b) { Safe(delegate { _busy = false; _action.Enabled = b; }); }
        void SetLaunch(bool b) { Safe(delegate { _launch.Enabled = b; }); }

        void Safe(MethodInvoker act)
        {
            try { if (!IsDisposed) BeginInvoke(act); } catch { }
        }
    }
}

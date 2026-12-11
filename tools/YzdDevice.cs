using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace YzdDevice
{
    // ============================================================
    //  袁紫淡工具箱 · 维护助手（独立程序，不碰受保护的主程序 DLL）
    //  1) 设备诊断   2) 一键修复   3) 包管理   4) 诊断打包
    // ============================================================
    static class Program
    {
        public const string Ver = "1.2";
        public const string AliasIp = "202.189.16.90";
        public const int Port = 11451;
        public const string FwRule = "YZD-BlockAuthorServer";

        public static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }

        // 找工具箱根目录（含 app\、forwarder\ 的那一级）
        public static string Root
        {
            get
            {
                string dir = BaseDir;
                for (int i = 0; i < 5; i++)
                {
                    if (Directory.Exists(Path.Combine(dir, "forwarder")) &&
                        Directory.Exists(Path.Combine(dir, "app"))) return dir;
                    string p = Path.GetDirectoryName(dir);
                    if (string.IsNullOrEmpty(p) || p == dir) break;
                    dir = p;
                }
                foreach (var cand in new[] { @"C:\YZD", Path.GetFullPath(Path.Combine(BaseDir, "..")), Path.GetFullPath(Path.Combine(BaseDir, "..\\..")) })
                    if (Directory.Exists(Path.Combine(cand, "forwarder"))) return Path.GetFullPath(cand);
                return BaseDir;
            }
        }

        public static string PlatformTools { get { return Path.Combine(Root, @"app\tools\platform_tools"); } }
        public static string DataDir { get { return Path.Combine(Root, @"forwarder\data"); } }
        public static string CloudDir { get { return Path.Combine(Root, @"app\takeover\cloud"); } }

        [STAThread]
        static void Main(string[] args)
        {
            if (args != null && args.Length > 0 && args[0] == "--text")
            {
                string outPath = args.Length > 1 ? args[1] : Path.Combine(BaseDir, "device_report.txt");
                File.WriteAllText(outPath, Probe.Report(), new UTF8Encoding(false));
                return;
            }
            if (args != null && args.Length > 0 && args[0] == "--get")
            {
                if (args.Length < 2) { File.WriteAllText(Path.Combine(BaseDir, "get_report.txt"), "用法: --get <机型>  [输出路径]", new UTF8Encoding(false)); return; }
                string report = "";
                try
                {
                    var lines = new System.Collections.Generic.List<string>();
                    report = Repo.FetchModel(args[1],
                        delegate (string s) { lines.Add(s); },
                        delegate (long d, long t) { });
                }
                catch (Exception ex) { report = "异常: " + ex.Message; }
                string outPath = args.Length > 2 ? args[2] : Path.Combine(BaseDir, "get_report.txt");
                File.WriteAllText(outPath, args[1] + " → " + report, new UTF8Encoding(false));
                return;
            }
            if (args != null && args.Length > 0 && args[0] == "--update")
            {
                string outPath = args.Length > 1 ? args[1] : Path.Combine(BaseDir, "update_report.txt");
                string r = "";
                try
                {
                    var info = Repo.CheckUpdate();
                    if (info == null) r = "无法读取 tools.json";
                    else
                    {
                        r = "云端版本: " + info.Version + "\r\n本地版本: " + Ver + "\r\n";
                        if (info.Version == Ver) r += "已是最新，无需更新";
                        else
                        {
                            string dst = Path.Combine(BaseDir, "YzdDevice.new.exe");
                            bool ok = Repo.Download(info.Exe, dst, null);
                            r += ok ? ("已下载新版: " + dst) : "下载失败";
                        }
                    }
                }
                catch (Exception ex) { r = "异常: " + ex.Message; }
                File.WriteAllText(outPath, r, new UTF8Encoding(false));
                return;
            }
            if (args != null && args.Length > 0 && args[0] == "--pkg")
            {
                string outPath = args.Length > 1 ? args[1] : Path.Combine(BaseDir, "pkg_report.txt");
                File.WriteAllText(outPath, Packages.List(), new UTF8Encoding(false));
                return;
            }
            if (args != null && args.Length > 0 && args[0] == "--diag")
            {
                string zip = Diag.Build();
                string outPath = args.Length > 1 ? args[1] : Path.Combine(BaseDir, "diag_report.txt");
                File.WriteAllText(outPath, "已生成: " + zip, new UTF8Encoding(false));
                return;
            }
            if (args != null && args.Length > 0 && args[0] == "--fix")
            {
                string log = Checker.FixAll();
                string outPath = args.Length > 1 ? args[1] : Path.Combine(BaseDir, "fix_report.txt");
                File.WriteAllText(outPath, log, new UTF8Encoding(false));
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    // ------------------------------------------------------------ 通用执行
    static class Sh
    {
        public static string Run(string file, string args, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    var sb = new StringBuilder();
                    p.OutputDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                    else p.WaitForExit();
                    return sb.ToString();
                }
            }
            catch (Exception ex) { return "ERROR: " + ex.Message; }
        }

        public static string Ps(string script, int timeoutMs)
        {
            return Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"", timeoutMs);
        }
    }

    // ------------------------------------------------------------ 检查 / 修复
    static class Checker
    {
        public class Item
        {
            public string Name;
            public bool Ok;
            public string Detail;
            public Func<string> Fix;
        }

        public static List<Item> Collect()
        {
            var list = new List<Item>();

            // 1. 回环别名
            list.Add(new Item
            {
                Name = "回环别名 " + Program.AliasIp,
                Ok = HasAlias(),
                Detail = HasAlias() ? "在位" : "缺失（程序将连到作者真实服务器）",
                Fix = AddAlias
            });

            // 2. 后端监听
            list.Add(new Item
            {
                Name = "后端监听 " + Program.Port,
                Ok = HasListener(),
                Detail = HasListener() ? "在监听" : "未监听",
                Fix = StartBackend
            });

            // 3. 防火墙封锁
            list.Add(new Item
            {
                Name = "出站封锁 " + Program.AliasIp,
                Ok = HasFirewallRule(),
                Detail = HasFirewallRule() ? "规则在位" : "缺规则",
                Fix = AddFirewallRule
            });

            // 4. 平台工具真伪
            foreach (var exe in new[] { "adb.exe", "fastboot.exe" })
            {
                string path = Path.Combine(Program.PlatformTools, exe);
                long size = File.Exists(path) ? new FileInfo(path).Length : 0;
                bool ok = size > 1024 * 1024;
                string name = "平台工具 " + exe;
                string realPath = Path.Combine(Program.PlatformTools, Path.GetFileNameWithoutExtension(exe) + ".real.exe");
                list.Add(new Item
                {
                    Name = name,
                    Ok = ok,
                    Detail = size == 0 ? "缺失" : (ok ? (size / 1024) + " KB 真实" : (size / 1024) + " KB 疑似伪装层"),
                    Fix = delegate
                    {
                        if (File.Exists(realPath))
                        {
                            File.Copy(realPath, path, true);
                            return "已用 " + Path.GetFileName(realPath) + " 覆盖";
                        }
                        return "缺少 " + Path.GetFileName(realPath) + "，无法修复";
                    }
                });
            }

            // 5. 配置文件编码
            string ini = Path.Combine(@"C:\yuanzidan_Toolbox_", "settings.ini");
            bool iniOk = true;
            string iniDetail = "不存在";
            if (File.Exists(ini))
            {
                var head = new byte[3];
                using (var fs = File.OpenRead(ini)) { fs.Read(head, 0, 3); }
                bool bom = head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF;
                string text = File.ReadAllText(ini, Encoding.UTF8);
                bool hasPw = text.IndexOf("PasswordPlain", StringComparison.OrdinalIgnoreCase) >= 0;
                iniOk = !bom && hasPw;
                iniDetail = (bom ? "带 BOM（会导致密码失效）" : "无 BOM") + (hasPw ? "，含密码" : "，缺密码");
            }
            list.Add(new Item
            {
                Name = "配置文件 settings.ini",
                Ok = iniOk,
                Detail = iniDetail,
                Fix = delegate
                {
                    if (!File.Exists(ini)) return "文件不存在，启动一次主程序即可生成";
                    string text = File.ReadAllText(ini, Encoding.UTF8).TrimStart('\uFEFF');
                    File.WriteAllText(ini, text, new UTF8Encoding(false));
                    return "已重写为 UTF-8 无 BOM";
                }
            });

            // 6. 更新源
            string upd = Path.Combine(Program.DataDir, "update.dat");
            bool updOk = true;
            string updDetail = "不存在";
            if (File.Exists(upd))
            {
                string t = File.ReadAllText(upd, Encoding.UTF8);
                updOk = t.IndexOf("releases/download", StringComparison.OrdinalIgnoreCase) < 0;
                updDetail = updOk ? "不含下载地址（不会弹更新）" : "含下载地址（会弹强制更新）";
            }
            list.Add(new Item { Name = "更新源 update.dat", Ok = updOk, Detail = updDetail, Fix = delegate { return "请人工确认：程序更新源应为空"; } });

            return list;
        }

        public static bool HasAlias()
        {
            string o = Sh.Run("powershell.exe", "-NoProfile -Command \"(Get-NetIPAddress -IPAddress " + Program.AliasIp + " -ErrorAction SilentlyContinue | Measure-Object).Count\"", 15000);
            return o.Trim().EndsWith("1");
        }

        public static string AddAlias()
        {
            string o = Sh.Run("netsh.exe", "interface ipv4 add address \"Loopback Pseudo-Interface 1\" " + Program.AliasIp + " 255.255.255.255", 20000);
            Thread.Sleep(800);
            return HasAlias() ? "已添加别名" : ("添加失败（可能无管理员权限）: " + o.Trim());
        }

        public static bool HasListener()
        {
            string o = Sh.Run("powershell.exe", "-NoProfile -Command \"(Get-NetTCPConnection -State Listen -LocalPort " + Program.Port + " -ErrorAction SilentlyContinue | Measure-Object).Count\"", 15000);
            return o.Trim().EndsWith("1");
        }

        public static string StartBackend()
        {
            string exe = Path.Combine(Program.Root, @"forwarder\yzd_minihttp.exe");
            if (!File.Exists(exe)) return "找不到 " + exe;
            var psi = new ProcessStartInfo(exe)
            {
                Arguments = "--listen " + Program.AliasIp + " --lport " + Program.Port + " --data \"" + Program.DataDir + "\" --mirror https://gh-proxy.org/",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
            Thread.Sleep(1500);
            return HasListener() ? "已拉起后端" : "拉起失败";
        }

        public static bool HasFirewallRule()
        {
            string o = Sh.Run("powershell.exe", "-NoProfile -Command \"(Get-NetFirewallRule -DisplayName '" + Program.FwRule + "' -ErrorAction SilentlyContinue | Measure-Object).Count\"", 15000);
            return o.Trim().EndsWith("1");
        }

        public static string AddFirewallRule()
        {
            Sh.Run("powershell.exe", "-NoProfile -Command \"New-NetFirewallRule -DisplayName '" + Program.FwRule + "' -Direction Outbound -Action Block -RemoteAddress " + Program.AliasIp + " -Profile Any -ErrorAction SilentlyContinue | Out-Null\"", 25000);
            Thread.Sleep(500);
            return HasFirewallRule() ? "已建立出站封锁规则" : "建立失败（需要管理员权限）";
        }

        public static string FixAll()
        {
            var sb = new StringBuilder();
            sb.AppendLine("袁紫淡工具箱 · 一键修复报告");
            sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("根目录: " + Program.Root);
            sb.AppendLine();

            foreach (var it in Collect())
            {
                string line = (it.Ok ? "[OK]   " : "[FIX]  ") + it.Name + "  →  " + it.Detail;
                sb.AppendLine(line);
                if (!it.Ok && it.Fix != null)
                {
                    try
                    {
                        string r = it.Fix();
                        sb.AppendLine("       动作: " + r);
                    }
                    catch (Exception ex) { sb.AppendLine("       修复异常: " + ex.Message); }
                }
            }

            sb.AppendLine();
            sb.AppendLine("=== 修复后复检 ===");
            foreach (var it in Collect())
                sb.AppendLine((it.Ok ? "[OK]   " : "[FAIL] ") + it.Name + "  →  " + it.Detail);

            return sb.ToString();
        }
    }

    // ------------------------------------------------------------ 设备诊断
    static class Probe
    {
        static string G(string text, string pattern)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var m = Regex.Match(text, pattern);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        static string FirstSerial(string devicesOutput, string kind)
        {
            if (string.IsNullOrEmpty(devicesOutput)) return null;
            foreach (var line in devicesOutput.Replace("\r", "").Split('\n'))
            {
                string t = line.Trim();
                if (t.Length == 0 || t.StartsWith("List of devices")) continue;
                int tab = t.IndexOf('\t');
                if (tab <= 0) continue;
                string serial = t.Substring(0, tab).Trim();
                string state = t.Substring(tab + 1).Trim().ToLowerInvariant();
                if (serial.Length < 4) continue;
                if (kind == "fastboot" && state.StartsWith("fastboot")) return serial;
                if (kind == "adb" && (state.StartsWith("device") || state.StartsWith("recovery"))) return serial;
            }
            return null;
        }

        static string Adb(string serial, string args)
        {
            return Sh.Run(Path.Combine(Program.PlatformTools, "adb.exe"), "-s " + serial + " " + args, 15000).Trim();
        }

        public static string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine("袁紫淡工具箱 · 设备诊断");
            sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("工具目录: " + Program.PlatformTools);
            sb.AppendLine("adb 存在: " + File.Exists(Path.Combine(Program.PlatformTools, "adb.exe")));
            sb.AppendLine("fastboot 存在: " + File.Exists(Path.Combine(Program.PlatformTools, "fastboot.exe")));
            sb.AppendLine();

            string fbDev = Sh.Run(Path.Combine(Program.PlatformTools, "fastboot.exe"), "devices", 15000);
            string adbDev = Sh.Run(Path.Combine(Program.PlatformTools, "adb.exe"), "devices", 15000);
            string fbSerial = FirstSerial(fbDev, "fastboot");
            string adbSerial = FirstSerial(adbDev, "adb");

            sb.AppendLine("=== Fastboot ===");
            sb.AppendLine(fbDev.Trim());
            sb.AppendLine("=== ADB ===");
            sb.AppendLine(adbDev.Trim());
            sb.AppendLine();

            if (fbSerial != null)
            {
                sb.AppendLine("=== 设备（Fastboot 模式）===");
                sb.AppendLine("序列号: " + fbSerial);
                string all = Sh.Run(Path.Combine(Program.PlatformTools, "fastboot.exe"), "-s " + fbSerial + " getvar all", 20000);
                sb.AppendLine("代号: " + G(all, @"product:\s*(\S+)"));
                sb.AppendLine("BL 版本: " + G(all, @"version-bootloader:\s*(\S+)"));
                sb.AppendLine("基带: " + G(all, @"version-baseband:\s*(\S+)"));
                sb.AppendLine("BL 锁: " + G(all, @"unlocked:\s*(\S+)"));
                sb.AppendLine("防回滚: " + G(all, @"anti:\s*(\S+)"));
                sb.AppendLine("当前槽位: " + G(all, @"current-slot:\s*(\S+)"));
            }
            else if (adbSerial != null)
            {
                sb.AppendLine("=== 设备（ADB 模式）===");
                sb.AppendLine("序列号: " + adbSerial);
                sb.AppendLine("型号: " + Adb(adbSerial, "shell getprop ro.product.model"));
                sb.AppendLine("代号: " + Adb(adbSerial, "shell getprop ro.product.device"));
                sb.AppendLine("SoC: " + Adb(adbSerial, "shell getprop ro.board.platform"));
                sb.AppendLine("系统版本: " + Adb(adbSerial, "shell getprop ro.build.version.incremental"));
                sb.AppendLine("Android: " + Adb(adbSerial, "shell getprop ro.build.version.release"));
                sb.AppendLine("MIUI/HyperOS: " + Adb(adbSerial, "shell getprop ro.mi.os.version.name"));
                sb.AppendLine("BL 锁: " + Adb(adbSerial, "shell getprop ro.boot.verifiedbootstate"));
            }
            else
            {
                sb.AppendLine("=== 未检测到设备 ===");
                sb.AppendLine("请确认：USB 连接正常 / 已装驱动 / 手机已进入 Fastboot 或已开启 USB 调试");
            }
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------ 包管理
    static class Packages
    {
        public static string List()
        {
            var sb = new StringBuilder();
            string cloud = Program.CloudDir;
            sb.AppendLine("本地镜像目录: " + cloud);
            sb.AppendLine();

            if (!Directory.Exists(cloud)) { sb.AppendLine("目录不存在"); return sb.ToString(); }

            var dirs = Directory.GetDirectories(cloud).OrderBy(x => x).ToList();
            long total = 0;
            sb.AppendLine("机型数: " + dirs.Count);
            sb.AppendLine();
            sb.AppendLine("机型\t小包MB\tMD5\tABL");

            foreach (var d in dirs)
            {
                string name = Path.GetFileName(d);
                string pkg = Path.Combine(d, "DowngradePackage.7z");
                string md5File = Path.Combine(d, "DowngradePackage.7z.md5");
                long size = File.Exists(pkg) ? new FileInfo(pkg).Length : 0;
                total += size;

                string md5State = "无";
                if (File.Exists(md5File) && size > 0)
                {
                    string expect = File.ReadAllText(md5File).Trim();
                    var m = Regex.Match(expect, "[0-9a-fA-F]{32}");
                    if (m.Success)
                    {
                        string actual = Md5(pkg);
                        md5State = string.Equals(m.Value, actual, StringComparison.OrdinalIgnoreCase) ? "通过" : "不符";
                    }
                }

                bool abl = File.Exists(Path.Combine(Program.DataDir, @"abl\" + name + ".elf")) ||
                           File.Exists(Path.Combine(Program.DataDir, "abl", name));

                sb.AppendLine(string.Format("{0}\t{1:N1}\t{2}\t{3}", name, size / 1048576.0, md5State, abl ? "有" : "缺"));
            }

            sb.AppendLine();
            sb.AppendLine("小包合计: " + (total / 1048576.0).ToString("N1") + " MB");
            return sb.ToString();
        }

        public static string Verify(string onlyModel)
        {
            var sb = new StringBuilder();
            string cloud = Program.CloudDir;
            if (!Directory.Exists(cloud)) { sb.AppendLine("目录不存在"); return sb.ToString(); }

            var dirs = Directory.GetDirectories(cloud).OrderBy(x => x).ToList();
            int ok = 0, bad = 0, skip = 0;
            sb.AppendLine("机型\t结果\t实际MD5");

            foreach (var d in dirs)
            {
                string name = Path.GetFileName(d);
                if (!string.IsNullOrEmpty(onlyModel) && name != onlyModel) continue;

                string pkg = Path.Combine(d, "DowngradePackage.7z");
                string md5File = pkg + ".md5";
                if (!File.Exists(pkg)) { sb.AppendLine(name + "\t缺包\t-"); skip++; continue; }

                string expect = File.Exists(md5File) ? File.ReadAllText(md5File).Trim() : "";
                var m = Regex.Match(expect, "[0-9a-fA-F]{32}");
                string actual = Md5(pkg);
                if (!m.Success) { sb.AppendLine(name + "\t无记录\t" + actual); skip++; continue; }

                bool same = string.Equals(m.Value, actual, StringComparison.OrdinalIgnoreCase);
                sb.AppendLine(name + "\t" + (same ? "通过" : "不符") + "\t" + actual);
                if (same) ok++; else bad++;
            }

            sb.AppendLine();
            sb.AppendLine("通过 " + ok + "，不符 " + bad + "，跳过 " + skip);
            return sb.ToString();
        }

        public static string Md5(string path)
        {
            try
            {
                using (var md5 = System.Security.Cryptography.MD5.Create())
                using (var fs = File.OpenRead(path))
                {
                    byte[] h = md5.ComputeHash(fs);
                    var sb = new StringBuilder();
                    foreach (var b in h) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }
    }

    // ------------------------------------------------------------ 诊断打包
    static class Diag
    {
        public static string Build()
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string outDir = Path.Combine(Program.BaseDir, "诊断包");
            Directory.CreateDirectory(outDir);
            string work = Path.Combine(outDir, "diag_" + stamp);
            Directory.CreateDirectory(work);

            // 1. 系统信息
            var sys = new StringBuilder();
            sys.AppendLine("=== 系统 ===");
            sys.AppendLine("OS: " + Environment.OSVersion);
            sys.AppendLine("64位: " + Environment.Is64BitOperatingSystem);
            sys.AppendLine("机器名: " + Environment.MachineName);
            sys.AppendLine("用户: " + Environment.UserName);
            sys.AppendLine();
            sys.AppendLine("=== 后端状态 ===");
            sys.AppendLine("别名: " + Checker.HasAlias());
            sys.AppendLine("监听: " + Checker.HasListener());
            sys.AppendLine("防火墙: " + Checker.HasFirewallRule());
            sys.AppendLine();
            sys.AppendLine("=== 主程序进程 ===");
            foreach (var p in Process.GetProcessesByName("yuanzidan_Tools_WinUI3"))
                sys.AppendLine("PID " + p.Id + "  " + p.StartTime);
            File.WriteAllText(Path.Combine(work, "system.txt"), sys.ToString(), new UTF8Encoding(true));

            // 2. 各日志
            CopyIfExists(Path.Combine(Program.Root, @"hook\hook.log"), Path.Combine(work, "hook.log"));
            CopyIfExists(Path.Combine(Program.Root, @"logs\guard.log"), Path.Combine(work, "guard.log"));
            CopyIfExists(Path.Combine(Program.Root, @"forwarder\access.log"), Path.Combine(work, "access.log"));
            CopyIfExists(Path.Combine(Program.Root, @"forwarder\forwarder.log"), Path.Combine(work, "forwarder.log"));

            // 3. 最近崩溃事件
            string ev = Sh.Run("powershell.exe", "-NoProfile -Command \"Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=(Get-Date).AddDays(-2)} -ErrorAction SilentlyContinue | Where-Object { $_.ProviderName -match '.NET Runtime|Application Error' } | Select-Object -First 20 | Format-List TimeCreated,ProviderName,Message | Out-String -Width 200\"", 60000);
            File.WriteAllText(Path.Combine(work, "events.txt"), ev, new UTF8Encoding(true));

            // 4. 一键修复复检
            File.WriteAllText(Path.Combine(work, "check.txt"), Checker.FixAll(), new UTF8Encoding(true));

            // 5. 设备诊断
            File.WriteAllText(Path.Combine(work, "device.txt"), Probe.Report(), new UTF8Encoding(true));

            string zip = Path.Combine(outDir, "诊断包_" + stamp + ".zip");
            if (File.Exists(zip)) File.Delete(zip);
            ZipFile.CreateFromDirectory(work, zip, CompressionLevel.Optimal, true);
            try { Directory.Delete(work, true); } catch { }

            return zip;
        }

        static void CopyIfExists(string src, string dst)
        {
            try { if (File.Exists(src)) File.Copy(src, dst, true); } catch { }
        }
    }

    // ------------------------------------------------------------ 界面
    class MainForm : Form
    {
        TextBox _log;
        Label _status;
        TabControl _tabs;
        CheckedListBox _checks;
        ComboBox _cbModel;
        TextBox _logDl;
        volatile bool _busy;

        public MainForm()
        {
            Text = "袁紫淡工具箱 · 维护助手 v" + Program.Ver;
            ClientSize = new Size(900, 640);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(900, 640);
            BackColor = Color.FromArgb(250, 250, 252);
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var title = new Label();
            title.Text = "维护助手";
            title.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold);
            title.Location = new Point(16, 10);
            title.Size = new Size(240, 28);
            Controls.Add(title);

            var sub = new Label();
            sub.Text = "设备诊断 · 一键修复 · 包管理 · 诊断打包　（全部在当前机器实跑校验）　源码可自由修改，改完跑 build.ps1 重建";
            sub.ForeColor = Color.Gray;
            sub.Location = new Point(18, 40);
            sub.Size = new Size(700, 20);
            Controls.Add(sub);

            _tabs = new TabControl();
            _tabs.Location = new Point(16, 66);
            _tabs.Size = new Size(868, 500);
            Controls.Add(_tabs);

            // --- 诊断页
            var tDiag = new TabPage("设备诊断");
            tDiag.BackColor = Color.FromArgb(250, 250, 252);
            tDiag.Controls.Add(MakeButton("重新检测", 12, 10, 110, delegate { RunDiag(); }));
            tDiag.Controls.Add(MakeButton("复制信息", 132, 10, 110, delegate { try { Clipboard.SetText(_log.Text); _status.Text = "已复制"; } catch { } }));
            tDiag.Controls.Add(MakeButton("保存为文件", 252, 10, 120, delegate { SaveText(_log.Text, "设备诊断"); }));
            _tabs.TabPages.Add(tDiag);
            var boxDiag = MakeBox(12, 50, 840, 410);
            tDiag.Controls.Add(boxDiag);
            _log = boxDiag;

            // --- 修复页
            var tFix = new TabPage("一键修复");
            tFix.BackColor = Color.FromArgb(250, 250, 252);
            tFix.Controls.Add(MakeButton("重新检查", 12, 10, 110, delegate { RunCheck(); }));
            tFix.Controls.Add(MakeButton("一键修复", 132, 10, 110, delegate { RunFix(); }));
            tFix.Controls.Add(MakeButton("保存报告", 252, 10, 110, delegate { SaveText(LastFixReport, "修复报告"); }));
            _checks = new CheckedListBox();
            _checks.Location = new Point(12, 50);
            _checks.Size = new Size(840, 410);
            _checks.Font = new Font("Consolas", 9F);
            _checks.CheckOnClick = false;
            tFix.Controls.Add(_checks);
            _tabs.TabPages.Add(tFix);

            // --- 包管理页
            var tPkg = new TabPage("包管理");
            tPkg.BackColor = Color.FromArgb(250, 250, 252);
            tPkg.Controls.Add(MakeButton("扫描本地包", 12, 10, 120, delegate { RunPkg(); }));
            tPkg.Controls.Add(MakeButton("复制清单", 142, 10, 110, delegate { try { Clipboard.SetText(_log.Text); _status.Text = "已复制"; } catch { } }));
            tPkg.Controls.Add(MakeButton("打开镜像目录", 262, 10, 130, delegate { try { Process.Start("explorer.exe", Program.CloudDir); } catch { } }));
            tPkg.Controls.Add(MakeButton("打开 ABL 目录", 402, 10, 130, delegate { try { Process.Start("explorer.exe", Path.Combine(Program.DataDir, "abl")); } catch { } }));
            var boxPkg = MakeBox(12, 50, 840, 410);
            tPkg.Controls.Add(boxPkg);
            _tabs.TabPages.Add(tPkg);

            // --- 下载页
            var tDl = new TabPage("下载");
            tDl.BackColor = Color.FromArgb(250, 250, 252);
            var lbModel = new Label();
            lbModel.Text = "机型";
            lbModel.Location = new Point(12, 16);
            lbModel.Size = new Size(40, 20);
            tDl.Controls.Add(lbModel);

            _cbModel = new ComboBox();
            _cbModel.DropDownStyle = ComboBoxStyle.DropDownList;
            _cbModel.Location = new Point(56, 13);
            _cbModel.Size = new Size(200, 24);
            tDl.Controls.Add(_cbModel);

            var btnModels = MakeButton("刷新机型", 266, 10, 110, delegate { LoadModels(); });
            tDl.Controls.Add(btnModels);
            var btnGet = MakeButton("下载小包+ABL", 386, 10, 140, delegate { FetchOne(); });
            tDl.Controls.Add(btnGet);
            var btnAll = MakeButton("全部下载", 536, 10, 110, delegate { FetchAll(); });
            tDl.Controls.Add(btnAll);
            var btnUpd = MakeButton("检查本体更新", 656, 10, 130, delegate { CheckSelf(); });
            tDl.Controls.Add(btnUpd);

            var boxDl = MakeBox(12, 50, 840, 410);
            tDl.Controls.Add(boxDl);
            _logDl = boxDl;
            _tabs.TabPages.Add(tDl);

            // --- 诊断包页
            var tPack = new TabPage("诊断打包");
            tPack.BackColor = Color.FromArgb(250, 250, 252);
            tPack.Controls.Add(MakeButton("生成诊断包", 12, 10, 130, delegate { RunPack(); }));
            tPack.Controls.Add(MakeButton("打开输出目录", 152, 10, 130, delegate { try { Process.Start("explorer.exe", Path.Combine(Program.BaseDir, "诊断包")); } catch { } }));
            var boxPack = MakeBox(12, 50, 840, 410);
            tPack.Controls.Add(boxPack);
            _tabs.TabPages.Add(tPack);

            _status = new Label();
            _status.Text = "就绪";
            _status.Location = new Point(16, 576);
            _status.Size = new Size(860, 20);
            Controls.Add(_status);

            Load += delegate { RunDiag(); RunCheck(); LoadModels(); };
        }

        string LastFixReport = "";

        Button MakeButton(string text, int x, int y, int w, EventHandler onClick)
        {
            var b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 30);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(215, 215, 220);
            b.Click += onClick;
            return b;
        }

        TextBox MakeBox(int x, int y, int w, int h)
        {
            var t = new TextBox();
            t.Multiline = true;
            t.ReadOnly = true;
            t.ScrollBars = ScrollBars.Both;
            t.WordWrap = false;
            t.Font = new Font("Consolas", 9F);
            t.Location = new Point(x, y);
            t.Size = new Size(w, h);
            t.BackColor = Color.White;
            return t;
        }

        void SaveText(string content, string prefix)
        {
            var dlg = new SaveFileDialog();
            dlg.Filter = "文本文件 (*.txt)|*.txt";
            dlg.FileName = prefix + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                try { File.WriteAllText(dlg.FileName, content, new UTF8Encoding(true)); _status.Text = "已保存: " + dlg.FileName; }
                catch (Exception ex) { _status.Text = "保存失败: " + ex.Message; }
            }
        }

        void RunDiag()
        {
            _status.Text = "检测中…";
            var th = new Thread(delegate ()
            {
                string r = "";
                try { r = Probe.Report(); } catch (Exception ex) { r = "检测失败: " + ex.Message; }
                try { BeginInvoke((MethodInvoker)delegate { _log.Text = r; _status.Text = "检测完成"; }); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void RunCheck()
        {
            var th = new Thread(delegate ()
            {
                List<Checker.Item> items = null;
                try { items = Checker.Collect(); } catch { }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _checks.Items.Clear();
                        if (items == null) { _status.Text = "检查失败"; return; }
                        foreach (var it in items)
                            _checks.Items.Add((it.Ok ? "✔  " : "✘  ") + it.Name + "　→　" + it.Detail);
                        int bad = items.Count(x => !x.Ok);
                        _status.Text = bad == 0 ? "全部正常" : (bad + " 项需要修复");
                    });
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void RunFix()
        {
            if (_busy) return;
            _busy = true;
            _status.Text = "修复中…";
            var th = new Thread(delegate ()
            {
                string report = "";
                try { report = Checker.FixAll(); } catch (Exception ex) { report = "修复异常: " + ex.Message; }
                LastFixReport = report;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _log.Text = report;
                        _tabs.SelectedIndex = 0;
                        _status.Text = "修复完成，详见「设备诊断」页或保存报告";
                        _busy = false;
                    });
                    Thread.Sleep(300);
                    BeginInvoke((MethodInvoker)delegate { RunCheck(); });
                }
                catch { _busy = false; }
            });
            th.IsBackground = true;
            th.Start();
        }

        void RunPkg()
        {
            _status.Text = "扫描中…";
            var th = new Thread(delegate ()
            {
                string r = "";
                try { r = Packages.List(); } catch (Exception ex) { r = "扫描失败: " + ex.Message; }
                try { BeginInvoke((MethodInvoker)delegate { _log.Text = r; _status.Text = "扫描完成"; }); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void LoadModels()
        {
            _status.Text = "读取云端机型清单…";
            var th = new Thread(delegate ()
            {
                var list = new List<string>();
                string err = null;
                var sw = Stopwatch.StartNew();
                try { var ms = Repo.LoadModels(); foreach (var m in ms) list.Add(m.Code); }
                catch (Exception ex) { err = ex.Message; }
                sw.Stop();
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _cbModel.Items.Clear();
                        foreach (var c in list) _cbModel.Items.Add(c);
                        if (_cbModel.Items.Count > 0) _cbModel.SelectedIndex = 0;
                        if (_logDl != null)
                        {
                            _logDl.Text = (err != null)
                                ? ("读取清单失败: " + err)
                                : ("云端机型数: " + list.Count + "（耗时 " + sw.ElapsedMilliseconds + " ms）\r\n" +
                                   string.Join("  ", list.ToArray()));
                        }
                        _status.Text = err != null ? "清单读取失败" : ("清单就绪，共 " + list.Count + " 个机型");
                    });
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void FetchOne()
        {
            if (_cbModel.SelectedItem == null) { _status.Text = "请先选择机型"; return; }
            string code = _cbModel.SelectedItem.ToString();
            _status.Text = "下载中: " + code;
            var th = new Thread(delegate ()
            {
                string r = "";
                try
                {
                    r = Repo.FetchModel(code,
                        delegate (string s) { try { BeginInvoke((MethodInvoker)delegate { _logDl.AppendText("\r\n" + s); }); } catch { } },
                        delegate (long d, long t)
                        {
                            if (t > 0)
                            {
                                int pct = (int)(d * 100 / t);
                                try { BeginInvoke((MethodInvoker)delegate { _status.Text = code + "  " + pct + "%  " + (d / 1048576) + "/" + (t / 1048576) + " MB"; }); } catch { }
                            }
                        });
                }
                catch (Exception ex) { r = "异常: " + ex.Message; }
                string final = r;
                try { BeginInvoke((MethodInvoker)delegate { _logDl.AppendText("\r\n结果: " + final + "\r\n"); _status.Text = final == "OK" ? (code + " 下载完成") : ("失败: " + final); }); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void FetchAll()
        {
            var codes = new List<string>();
            foreach (var it in _cbModel.Items) codes.Add(it.ToString());
            if (codes.Count == 0) { _status.Text = "清单为空"; return; }

            var th = new Thread(delegate ()
            {
                int ok = 0, fail = 0;
                foreach (var c in codes)
                {
                    string r = "";
                    try { r = Repo.FetchModel(c, delegate (string s) { }, null); } catch (Exception ex) { r = ex.Message; }
                    if (r == "OK") ok++; else fail++;
                    string line = c + " → " + r;
                    try { BeginInvoke((MethodInvoker)delegate { _logDl.AppendText(line + "\r\n"); _status.Text = "进度 " + (ok + fail) + "/" + codes.Count; }); } catch { }
                }
                try { BeginInvoke((MethodInvoker)delegate { _logDl.AppendText("\r\n全部完成: 成功 " + ok + "，失败 " + fail + "\r\n"); _status.Text = "全部完成"; }); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void CheckSelf()
        {
            _status.Text = "检查更新…";
            var th = new Thread(delegate ()
            {
                string r = "";
                try
                {
                    var info = Repo.CheckUpdate();
                    if (info == null) r = "无法读取 tools.json";
                    else if (info.Version == Program.Ver) r = "已是最新版本 " + Program.Ver + "\r\n" + info.Notes;
                    else
                    {
                        string dst = Path.Combine(Program.BaseDir, "YzdDevice.new.exe");
                        bool ok = Repo.Download(info.Exe, dst, null);
                        r = ok ? ("已下载新版 " + info.Version + " → " + dst + "\r\n" + info.Notes) : ("下载 " + info.Version + " 失败");
                    }
                }
                catch (Exception ex) { r = "异常: " + ex.Message; }
                string final = r;
                try { BeginInvoke((MethodInvoker)delegate { _logDl.AppendText("\r\n" + final + "\r\n"); _status.Text = "更新检查完成"; }); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void RunPack()
        {
            _status.Text = "正在生成诊断包…";
            var th = new Thread(delegate ()
            {
                string r = "";
                try { r = "已生成: " + Diag.Build(); }
                catch (Exception ex) { r = "生成失败: " + ex.Message; }
                try { BeginInvoke((MethodInvoker)delegate { _log.Text = r; _status.Text = r; }); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }
    }
}

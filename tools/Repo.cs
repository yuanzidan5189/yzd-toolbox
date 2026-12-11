using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace YzdDevice
{
    // ============================================================
    //  我们的云端仓库访问层（GitHub 为主，镜像为辅）
    //    - tools.json    维护助手自身的版本信息（自更新）
    //    - models.json   27 机型的小包 / ABL 清单（下载源）
    //  全部走我们自己的仓库，不碰原作者任何地址
    // ============================================================
    static class Repo
    {
        public const string Owner = "yuanzidan5189";
        public const string Name = "yzd-toolbox";

        public static readonly string[] ManifestHosts = new string[]
        {
            "https://api.github.com/repos/" + Owner + "/" + Name + "/contents/{0}",
            "https://gh-proxy.org/https://raw.githubusercontent.com/" + Owner + "/" + Name + "/main/{0}",
            "https://ghproxy.net/https://raw.githubusercontent.com/" + Owner + "/" + Name + "/main/{0}",
            "https://raw.githubusercontent.com/" + Owner + "/" + Name + "/main/{0}",
            "https://gh-proxy.org/https://raw.githubusercontent.com/" + Owner + "/" + Name + "/main/{0}"
        };

        public class Item
        {
            public string Name = "";
            public long Size;
            public string Md5 = "";
            public string[] Urls = new string[0];
        }

        public class Model
        {
            public string Code = "";
            public Item Package = new Item();
            public Item Abl = new Item();
        }

        // ---------- 清单读取 ----------
        public static string GetJson(string file)
        {
            foreach (var host in ManifestHosts)
            {
                try
                {
                    string url = string.Format(host, file) + (host.Contains("api.github.com") ? "?t=" + DateTime.Now.Ticks : "");
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Timeout = 15000;
                    req.UserAgent = "YzdDevice/" + Program.Ver;
                    req.KeepAlive = false;
                    if (host.Contains("api.github.com")) req.Accept = "application/vnd.github+json";

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string body = sr.ReadToEnd();
                        if (host.Contains("api.github.com"))
                        {
                            string b64 = Regex.Match(body, "\"content\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
                            if (b64.Length > 0)
                            {
                                b64 = b64.Replace("\\n", "").Replace("\\r", "").Replace("\n", "").Replace("\r", "").Replace(" ", "");
                                string txt = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                                if (txt.Contains("{")) return txt;
                            }
                        }
                        else if (body.Contains("{")) return body;
                    }
                }
                catch { }
            }
            return null;
        }

        // ---------- 下载 ----------
        public static bool Download(Item item, string targetPath, Action<long, long> progress)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath));

            if (File.Exists(targetPath))
            {
                var fi = new FileInfo(targetPath);
                if ((item.Size <= 0 || fi.Length == item.Size) &&
                    (item.Md5.Length == 0 || Md5File(targetPath) == item.Md5))
                    return true;
                try { File.Delete(targetPath); } catch { }
            }

            foreach (var url in item.Urls)
            {
                string tmp = targetPath + ".part";
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 30000;
                    req.UserAgent = "YzdDevice/" + Program.Ver;
                    req.AllowAutoRedirect = true;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var s = resp.GetResponseStream())
                    using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                    {
                        byte[] buf = new byte[1 << 16];
                        long done = 0; int n;
                        long total = item.Size > 0 ? item.Size : (resp.ContentLength > 0 ? resp.ContentLength : 0);
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            fs.Write(buf, 0, n);
                            done += n;
                            if (progress != null) progress(done, total);
                        }
                    }

                    if (File.Exists(targetPath)) File.Delete(targetPath);
                    File.Move(tmp, targetPath);

                    if (item.Size > 0 && new FileInfo(targetPath).Length != item.Size) continue;
                    if (item.Md5.Length > 0 && Md5File(targetPath) != item.Md5) continue;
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
                byte[] h = md5.ComputeHash(fs);
                var sb = new StringBuilder();
                foreach (var b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // ---------- 解析 models.json ----------
        public static List<Model> LoadModels()
        {
            string json = GetJson("models.json");
            var list = new List<Model>();
            if (string.IsNullOrEmpty(json)) return list;

            foreach (Match m in Regex.Matches(json, "\"([a-z0-9_]+)\"\\s*:\\s*\\{(.*?)\\}", RegexOptions.Singleline))
            {
                var mo = new Model();
                mo.Code = m.Groups[1].Value;
                string body = m.Groups[2].Value;

                mo.Package.Name = mo.Code + "_DowngradePackage.7z";
                mo.Package.Size = Num(body, "pkgSize");
                mo.Package.Md5 = Str(body, "pkgMd5");
                mo.Package.Urls = Urls(body, "pkgUrls");

                mo.Abl.Name = mo.Code + "_abl.elf";
                mo.Abl.Size = Num(body, "ablSize");
                mo.Abl.Md5 = Str(body, "ablMd5");
                mo.Abl.Urls = Urls(body, "ablUrls");

                if (mo.Package.Urls.Length > 0) list.Add(mo);
            }
            return list;
        }

        static string Str(string body, string key)
        {
            var m = Regex.Match(body, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : "";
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

        // ---------- 下载某机型的小包 + ABL ----------
        public static string FetchModel(string code, Action<string> log, Action<long, long> progress)
        {
            var models = LoadModels();
            if (models.Count == 0) return "拉取 models.json 失败（检查网络或仓库）";

            var mo = models.FirstOrDefault(x => x.Code == code);
            if (mo == null) return "清单里没有机型 " + code;

            string cloud = Path.Combine(Program.CloudDir, code);
            string ablDir = Path.Combine(Program.DataDir, "abl");
            Directory.CreateDirectory(cloud);
            Directory.CreateDirectory(ablDir);

            log("小包: " + mo.Package.Name + "（" + (mo.Package.Size / 1048576) + " MB）");
            if (!Download(mo.Package, Path.Combine(cloud, "DowngradePackage.7z"), progress))
                return "小包下载或校验失败";
            log("小包完成，MD5 校验通过");

            log("工厂 ABL: " + mo.Abl.Name + "（" + mo.Abl.Size + " 字节）");
            if (!Download(mo.Abl, Path.Combine(ablDir, mo.Abl.Name), null))
                return "ABL 下载或校验失败";
            log("ABL 完成，MD5 校验通过");

            return "OK";
        }

        // ---------- 自身更新 ----------
        public class UpdateInfo
        {
            public string Version = "";
            public string Notes = "";
            public Item Exe = new Item();
        }

        public static UpdateInfo CheckUpdate()
        {
            string json = GetJson("tools.json");
            if (string.IsNullOrEmpty(json)) return null;

            var info = new UpdateInfo();
            info.Version = Str(json, "version");
            info.Notes = Str(json, "notes");
            info.Exe.Name = Str(json, "fileName");
            info.Exe.Size = Num(json, "size");
            info.Exe.Md5 = Str(json, "md5");
            info.Exe.Urls = Urls(json, "urls");
            return info;
        }
    }
}

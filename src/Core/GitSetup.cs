using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace RJWModManager
{
    /// <summary>
    /// Windows: downloads portable Git (MinGit, the official minimal build from git-for-windows on GitHub) into the
    /// program's data folder, so no separate Git install is needed. Other systems use their package manager's git.
    /// </summary>
    public static class GitSetup
    {
        public static bool Supported { get { return Platform.IsWin; } }
        public static string Dir { get { return Path.Combine(Settings.DataDir, "git"); } }
        public static string Exe { get { return Path.Combine(Dir, "cmd", "git.exe"); } }
        const string Api = "https://api.github.com/repos/git-for-windows/git/releases/latest";

        public class Asset { public string Name, Url, Sha256, Tag; public long Size; }

        /// <summary>Picks the MinGit zip for this machine from the latest release (not the busybox variant).</summary>
        public static Asset Find(out string error)
        {
            error = null;
            var r = Http.Get(Api, 30000);
            if (r.Error != null) { error = "GitHub: " + r.Error; return null; }
            return Pick(r.Body, RuntimeInformation.OSArchitecture == Architecture.Arm64, out error);
        }
        /// <summary>Separate from Find so it can be tested on a saved API answer.</summary>
        public static Asset Pick(string json, bool arm64, out string error)
        {
            error = null;
            var d = Json.Obj(Json.Parse(json));
            var tag = Json.Str(d, "tag_name");
            var want = new Regex(@"^MinGit-[\d.]+(\.windows\.\d+)?-" + (arm64 ? "arm64" : "64-bit") + @"\.zip$", RegexOptions.IgnoreCase);
            foreach (var o in Json.Arr(Json.Get(d, "assets")))
            {
                var a = Json.Obj(o); var name = Json.Str(a, "name") ?? "";
                if (!want.IsMatch(name)) continue;
                long size; long.TryParse(Json.Str(a, "size"), out size);
                var dig = Json.Str(a, "digest");      // "sha256:…" — GitHub publishes it for release assets
                return new Asset
                {
                    Name = name, Url = Json.Str(a, "browser_download_url"), Size = size, Tag = tag,
                    Sha256 = dig != null && dig.StartsWith("sha256:") ? dig.Substring(7).ToLowerInvariant() : null,
                };
            }
            if (arm64) return Pick(json, false, out error);      // x64 git runs on Windows on ARM too
            error = L.T("в последнем выпуске Git for Windows нет архива MinGit");
            return null;
        }

        /// <summary>Downloads, checks the SHA-256 and unpacks into Dir. Returns null on success, else the error.</summary>
        public static string Install(Action<string> progress)
        {
            string err;
            progress(L.T("Ищу последнюю версию Git for Windows…"));
            var a = Find(out err);
            if (a == null) return err;
            if (a.Url == null || !a.Url.StartsWith("https://github.com/git-for-windows/")) return L.T("неожиданный адрес загрузки: ") + a.Url;
            var tmp = Path.Combine(Settings.DataDir, "git-download");
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
            Directory.CreateDirectory(tmp);
            try
            {
                var zip = Path.Combine(tmp, a.Name);
                long last = 0;
                err = Http.Download(a.Url, zip, 1800000, (got, total) =>
                {
                    if (got - last < 1024 * 1024 && got != total) return; last = got;
                    progress(L.T("Скачиваю ") + a.Name + ": " + got / (1024 * 1024) + (total > 0 ? " / " + total / (1024 * 1024) : "") + L.T(" МБ"));
                });
                if (err != null) return err;
                if (a.Sha256 != null)
                {
                    string have;
                    using (var s = File.OpenRead(zip)) have = Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
                    if (have != a.Sha256) return L.T("контрольная сумма не совпала — файл повреждён, попробуйте ещё раз");
                    Log.W("MinGit: SHA-256 совпала (" + have + ")");
                }
                else Log.Warn("MinGit: GitHub не дал контрольную сумму — проверка пропущена");
                progress(L.T("Распаковываю Git…"));
                var x = Path.Combine(tmp, "x");
                ZipFile.ExtractToDirectory(zip, x);
                if (!File.Exists(Path.Combine(x, "cmd", "git.exe"))) return L.T("в архиве нет cmd\\git.exe");
                if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
                Directory.Move(x, Dir);
                Log.W("MinGit " + a.Tag + " установлен: " + Dir);
                return null;
            }
            catch (Exception ex) { Log.E("Установка MinGit", ex); return ex.Message; }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }
}

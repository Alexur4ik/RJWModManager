using System;
using System.IO;
using System.Text.RegularExpressions;

namespace RJWModManager
{
    /// <summary>Looks at the latest GitHub release of the program (at most twice a day).</summary>
    public static class UpdateCheck
    {
        public const string Repo = "Alexur4ik/RJWModManager";
        public static string ReleasesUrl { get { return "https://github.com/" + Repo + "/releases/latest"; } }
        static string StampFile { get { return Path.Combine(Settings.DataDir, "cache", "app_update.json"); } }

        public class Info { public Version Latest; public string Tag, Url; public bool Newer; }

        /// <summary>null when the check is not due, failed or there is nothing to report.</summary>
        public static Info Check(Version current, bool force)
        {
            try
            {
                if (!force && File.Exists(StampFile) && (DateTime.Now - File.GetLastWriteTime(StampFile)).TotalHours < 12)
                {
                    var c = Json.Obj(Json.Parse(File.ReadAllText(StampFile)));
                    return Make(Json.Str(c, "tag"), Json.Str(c, "url"), current);
                }
                var r = Http.Get("https://api.github.com/repos/" + Repo + "/releases/latest", 15000);
                if (r.Error != null) { Log.D("Проверка новой версии: " + r.Error); return null; }
                var d = Json.Obj(Json.Parse(r.Body));
                var tag = Json.Str(d, "tag_name"); var url = Json.Str(d, "html_url");
                Directory.CreateDirectory(Path.GetDirectoryName(StampFile));
                File.WriteAllText(StampFile, Json.Write(new System.Collections.Generic.Dictionary<string, object> { { "tag", tag ?? "" }, { "url", url ?? "" } }));
                return Make(tag, url, current);
            }
            catch (Exception ex) { Log.D("Проверка новой версии: " + ex.Message); return null; }
        }
        static Info Make(string tag, string url, Version current)
        {
            var m = Regex.Match(tag ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return null;
            var v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
            var cur = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
            return new Info { Latest = v, Tag = tag, Url = string.IsNullOrEmpty(url) ? ReleasesUrl : url, Newer = v > cur };
        }
    }
}

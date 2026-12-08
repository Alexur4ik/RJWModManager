using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace RJWModManager
{
    /// <summary>
    /// Writing the game's ModsConfig.xml (list and order of enabled mods). Every write is preceded by a backup
    /// in &lt;data&gt;/backups; the game must be closed, because RimWorld rewrites the file when it exits.
    /// </summary>
    public static class ModList
    {
        public static string BackupDir { get { return Path.Combine(Settings.DataDir, "backups"); } }
        public static string ProfileDir { get { return Path.Combine(Settings.DataDir, "profiles"); } }
        const int KeepBackups = 40;

        public static string ConfigPath(string configDir) { return Path.Combine(configDir ?? "", "ModsConfig.xml"); }

        /// <summary>RimWorld processes currently running (native builds, or the Windows build under Proton).</summary>
        public static List<string> GameProcesses()
        {
            var r = new List<string>();
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    string n; try { n = p.ProcessName; } catch { continue; }
                    if (n.StartsWith("RimWorldWin", StringComparison.OrdinalIgnoreCase) || n.StartsWith("RimWorldLinux", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith("RimWorldMac", StringComparison.OrdinalIgnoreCase))
                        r.Add(n + " (" + p.Id + ")");
                }
            }
            catch { }
            return r;
        }
        public static bool GameRunning { get { return GameProcesses().Count > 0; } }

        /// <summary>The ids exactly as written in the file (lower case, "_steam" suffix kept).</summary>
        public static List<string> ReadActive(string configDir)
        {
            var res = new List<string>();
            var p = ConfigPath(configDir);
            if (!File.Exists(p)) return res;
            var doc = new XmlDocument(); doc.Load(p);
            foreach (XmlNode li in doc.SelectNodes("/ModsConfigData/activeMods/li")) { var t = li.InnerText.Trim(); if (t != "") res.Add(t); }
            return res;
        }

        /// <summary>The id the game expects for this mod. A Workshop copy of a mod that also exists locally gets "_steam".</summary>
        public static string IdFor(Mod m, ModDb db)
        {
            if (!string.IsNullOrEmpty(m.ActiveId)) return m.ActiveId;
            var id = (m.PackageId ?? "").ToLowerInvariant();
            List<Mod> same;
            if (m.Source == "Workshop" && db.ById.TryGetValue(m.PackageId ?? "", out same) && same.Any(x => x != m && x.Source != "Workshop")) id += "_steam";
            return id;
        }

        /// <summary>Backs up the current file, then replaces activeMods with the given ids. Everything else in the file is
        /// kept as it was. Returns null or the error text.</summary>
        public static string Write(string configDir, List<string> ids, string why)
        {
            if (GameRunning) return L.T("RimWorld запущен — закройте игру: при выходе она перезапишет список модов.");
            var p = ConfigPath(configDir);
            try
            {
                XmlDocument doc = new XmlDocument();
                if (File.Exists(p)) { doc.PreserveWhitespace = false; doc.Load(p); }
                else doc.LoadXml("<ModsConfigData><version></version><activeMods></activeMods><knownExpansions></knownExpansions></ModsConfigData>");
                var root = doc.SelectSingleNode("/ModsConfigData") as XmlElement;
                if (root == null) return L.T("ModsConfig.xml повреждён: нет ModsConfigData");
                var am = root.SelectSingleNode("activeMods") as XmlElement;
                if (am == null) { am = doc.CreateElement("activeMods"); root.AppendChild(am); }
                am.RemoveAll();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var id in ids)
                {
                    if (string.IsNullOrWhiteSpace(id) || !seen.Add(id.Trim())) continue;
                    var li = doc.CreateElement("li"); li.InnerText = id.Trim().ToLowerInvariant(); am.AppendChild(li);
                }
                var b = Backup(configDir, why);
                if (b != null) Log.W("Резервная копия ModsConfig.xml: " + b);
                var tmp = p + ".rjwmm-tmp";
                var ws = new XmlWriterSettings { Indent = true, IndentChars = "  ", Encoding = new UTF8Encoding(false), NewLineChars = "\n" };
                using (var w = XmlWriter.Create(tmp, ws)) doc.Save(w);
                File.Move(tmp, p, true);
                Log.W("ModsConfig.xml записан (" + why + "): модов " + seen.Count);
                return null;
            }
            catch (Exception ex) { Log.E("Запись ModsConfig.xml", ex); return ex.Message; }
        }

        // ---------------- backups ----------------
        public class BackupInfo { public string Path, Why; public DateTime Time; public int Count; }

        public static string Backup(string configDir, string why)
        {
            var p = ConfigPath(configDir);
            if (!File.Exists(p)) return null;
            Directory.CreateDirectory(BackupDir);
            var name = "ModsConfig_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") + "_" + U.SafeName(why ?? "").Replace(' ', '_') + ".xml";
            var dst = Path.Combine(BackupDir, name.Length > 120 ? name.Substring(0, 116) + ".xml" : name);
            File.Copy(p, dst, true);
            foreach (var old in Backups().Skip(KeepBackups)) try { File.Delete(old.Path); } catch { }
            return dst;
        }
        public static List<BackupInfo> Backups()
        {
            var r = new List<BackupInfo>();
            if (!Directory.Exists(BackupDir)) return r;
            foreach (var f in new DirectoryInfo(BackupDir).GetFiles("ModsConfig_*.xml"))
            {
                var parts = Path.GetFileNameWithoutExtension(f.Name).Split(new[] { '_' }, 4);
                int n = 0; try { var d = new XmlDocument(); d.Load(f.FullName); n = d.SelectNodes("/ModsConfigData/activeMods/li").Count; } catch { }
                // the time is in the name: a copied file keeps the original's modification time
                DateTime t;
                if (parts.Length < 3 || !DateTime.TryParseExact(parts[1] + " " + parts[2], "yyyy-MM-dd HH-mm-ss-fff", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t)) t = f.CreationTime;
                r.Add(new BackupInfo { Path = f.FullName, Time = t, Count = n, Why = parts.Length > 3 ? parts[3].Replace('_', ' ') : "" });
            }
            return r.OrderByDescending(x => x.Time).ToList();
        }
        /// <summary>Puts a backup back (the current state is backed up first, so this can be undone too).</summary>
        public static string Restore(string configDir, string backupPath)
        {
            if (GameRunning) return L.T("RimWorld запущен — закройте игру: при выходе она перезапишет список модов.");
            try
            {
                Backup(configDir, "откат");
                File.Copy(backupPath, ConfigPath(configDir), true);
                Log.W("ModsConfig.xml восстановлен из " + backupPath);
                return null;
            }
            catch (Exception ex) { Log.E("Откат ModsConfig.xml", ex); return ex.Message; }
        }

        // ---------------- profiles ----------------
        public class Profile { public string Name, Path, GameVersion; public DateTime Saved; public List<string> Ids = new List<string>(); }

        public static List<Profile> Profiles()
        {
            var r = new List<Profile>();
            if (!Directory.Exists(ProfileDir)) return r;
            foreach (var f in Directory.GetFiles(ProfileDir, "*.json"))
            {
                try
                {
                    var d = Json.Obj(Json.Parse(File.ReadAllText(f)));
                    DateTime t; DateTime.TryParse(Json.Str(d, "saved"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out t);
                    r.Add(new Profile { Name = Json.Str(d, "name") ?? Path.GetFileNameWithoutExtension(f), Path = f, GameVersion = Json.Str(d, "gameVersion"), Saved = t, Ids = Json.StrList(Json.Get(d, "active")) });
                }
                catch (Exception ex) { Log.Warn("Профиль не читается: " + f + " — " + ex.Message); }
            }
            return r.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        public static string SaveProfile(string name, List<string> ids, string gameVersion)
        {
            Directory.CreateDirectory(ProfileDir);
            var path = Path.Combine(ProfileDir, U.SafeName(name) + ".json");
            var d = new Dictionary<string, object> { { "name", name }, { "saved", DateTime.Now.ToString("o") }, { "gameVersion", gameVersion ?? "" }, { "active", ids.ToArray() } };
            File.WriteAllText(path, Json.Write(d), new UTF8Encoding(false));
            Log.W("Профиль сохранён: " + name + " (" + ids.Count + " модов) → " + path);
            return path;
        }
    }
}

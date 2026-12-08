using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RJWModManager
{
    /// <summary>
    /// Program log. Every session writes logs\session_yyyy-MM-dd_HH-mm-ss.log (UTF-8).
    /// W = info (also shown on the «Журнал» page), D = details (file only, when verbose), E = error with stack trace.
    /// Time("…") measures an operation and marks it [МЕДЛЕННО] above its threshold.
    /// </summary>
    public static class Log
    {
        public static event Action<string> Line;
        static readonly object lk = new object();
        static StreamWriter file;
        public static bool Verbose = true;
        public static string Dir, SessionFile;
        public static int Errors, Slow;

        public static void Init(string dataDir)
        {
            try
            {
                Dir = Path.Combine(dataDir, "logs");
                Directory.CreateDirectory(Dir);
                SessionFile = Path.Combine(Dir, "session_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".log");
                file = new StreamWriter(SessionFile, false, new UTF8Encoding(true)); file.AutoFlush = true;
                Cleanup("session_*.log", 30); Cleanup("filter_*.txt", 30); Cleanup("compat_*.txt", 20);
                file.WriteLine("RJW Mod Manager " + (System.Reflection.Assembly.GetEntryAssembly() ?? System.Reflection.Assembly.GetExecutingAssembly()).GetName().Version +
                               " | " + Environment.OSVersion + " | .NET " + Environment.Version + " | " + (Environment.Is64BitProcess ? "x64" : "x86") +
                               L.T(" | ядер ") + Environment.ProcessorCount + " | " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch { }
        }
        static void Cleanup(string mask, int keep)
        {
            try { foreach (var f in new DirectoryInfo(Dir).GetFiles(mask).OrderByDescending(x => x.LastWriteTime).Skip(keep)) f.Delete(); } catch { }
        }
        static void Write(string lvl, string s, bool ui)
        {
            string l = DateTime.Now.ToString("HH:mm:ss.fff") + " " + lvl + " [" + Thread.CurrentThread.ManagedThreadId.ToString("00") + "] " + s;
            lock (lk) { if (file != null) try { file.WriteLine(l); } catch { } }
            if (ui) { var h = Line; if (h != null) try { h(DateTime.Now.ToString("HH:mm:ss") + "  " + s); } catch { } }
        }
        public static void W(string s) { Write("INFO ", s, true); }
        public static void D(string s) { if (Verbose) Write("DEBUG", s, false); }
        public static void Warn(string s) { Write("WARN ", s, true); }
        public static void E(string where, Exception ex)
        {
            Interlocked.Increment(ref Errors);
            Write("ERROR", where + ": " + (ex == null ? "" : ex.GetType().Name + ": " + ex.Message), true);
            if (ex != null) Write("ERROR", ex.ToString().Replace("\n", "\n        "), false);
        }
        public static IDisposable Time(string what, int slowMs = 3000) { return new Timer(what, slowMs); }
        class Timer : IDisposable
        {
            readonly string what; readonly int slow; readonly Stopwatch sw = Stopwatch.StartNew();
            public Timer(string w, int s) { what = w; slow = s; D("▶ " + w); }
            public void Dispose()
            {
                sw.Stop();
                bool isSlow = sw.ElapsedMilliseconds > slow;
                if (isSlow) Interlocked.Increment(ref Slow);
                Write(isSlow ? "SLOW " : "TIME ", "⏱ " + what + ": " + Ms(sw.ElapsedMilliseconds) + (isSlow ? L.T("  [МЕДЛЕННО, порог ") + Ms(slow) + "]" : ""), isSlow);
            }
        }
        public static string Ms(long ms) { return ms < 1000 ? ms + L.T(" мс") : (ms / 1000.0).ToString("0.0") + L.T(" с"); }
    }

    /// <summary>Loose JSON: objects become Dictionary&lt;string, object&gt;, arrays List&lt;object&gt;, numbers long/double, plus string/bool/null.</summary>
    public static class Json
    {
        static readonly System.Text.Json.JsonDocumentOptions ReadOpts = new System.Text.Json.JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = System.Text.Json.JsonCommentHandling.Skip, MaxDepth = 256 };
        static readonly System.Text.Json.JsonSerializerOptions WriteOpts = new System.Text.Json.JsonSerializerOptions
        { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        static readonly System.Text.Json.JsonSerializerOptions CompactOpts = new System.Text.Json.JsonSerializerOptions
        { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public static object Parse(string s)
        {
            using (var d = System.Text.Json.JsonDocument.Parse(s, ReadOpts)) return Conv(d.RootElement);
        }
        static object Conv(System.Text.Json.JsonElement e)
        {
            switch (e.ValueKind)
            {
                case System.Text.Json.JsonValueKind.Object:
                    var o = new Dictionary<string, object>();
                    foreach (var p in e.EnumerateObject()) o[p.Name] = Conv(p.Value);
                    return o;
                case System.Text.Json.JsonValueKind.Array:
                    var l = new List<object>();
                    foreach (var x in e.EnumerateArray()) l.Add(Conv(x));
                    return l;
                case System.Text.Json.JsonValueKind.String: return e.GetString();
                case System.Text.Json.JsonValueKind.Number: long n; return e.TryGetInt64(out n) ? (object)n : e.GetDouble();
                case System.Text.Json.JsonValueKind.True: return true;
                case System.Text.Json.JsonValueKind.False: return false;
                default: return null;
            }
        }
        public static string Write(object o) { return System.Text.Json.JsonSerializer.Serialize(o, o == null ? typeof(object) : o.GetType(), WriteOpts); }
        public static string Compact(object o) { return System.Text.Json.JsonSerializer.Serialize(o, o == null ? typeof(object) : o.GetType(), CompactOpts); }
        public static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }
        public static IEnumerable<object> Arr(object o)
        {
            var l = o as List<object>; if (l != null) return l;
            var a = o as object[]; if (a != null) return a;
            return new object[0];
        }
        public static string Str(Dictionary<string, object> d, string k)
        {
            if (d == null) return null; object v; if (!d.TryGetValue(k, out v) || v == null) return null;
            if (v is bool) return (bool)v ? "true" : "false";
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }
        public static object Get(Dictionary<string, object> d, string k)
        {
            if (d == null) return null; object v; return d.TryGetValue(k, out v) ? v : null;
        }
        public static List<string> StrList(object o)
        {
            var r = new List<string>();
            foreach (var x in Arr(o)) if (x != null) r.Add(Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture));
            return r;
        }
    }

    public class HttpResult
    {
        public int Code; public string Body; public string Error;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>One shared HttpClient: connections are reused between the many search requests.</summary>
    public static class Http
    {
        static readonly System.Net.Http.HttpClient client = new System.Net.Http.HttpClient(new System.Net.Http.SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            MaxConnectionsPerServer = 16,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
        }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        public static string GitHubToken;
        public const string UserAgent = "RJWModManager/2.0 (+RimWorld mod manager)";

        public static HttpResult Get(string url, int timeoutMs = 30000)
        {
            var sw = Stopwatch.StartNew();
            var r = GetInner(url, timeoutMs);
            sw.Stop();
            if (r.Error != null && r.Code != 404) Log.Warn("HTTP " + (r.Code > 0 ? r.Code.ToString() : "ошибка") + " за " + Log.Ms(sw.ElapsedMilliseconds) + ": " + url + (r.Code == 0 ? " — " + r.Error : ""));
            else Log.D("HTTP " + r.Code + " " + Log.Ms(sw.ElapsedMilliseconds) + " " + (r.Body != null ? r.Body.Length : 0) + " б " + url);
            if (sw.ElapsedMilliseconds > 15000) Log.Warn("Медленный HTTP-запрос (" + Log.Ms(sw.ElapsedMilliseconds) + "): " + url);
            return r;
        }
        static System.Net.Http.HttpRequestMessage Req(string url)
        {
            var m = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
            m.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            if (url.Contains("api.github.com"))
            {
                m.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                if (!string.IsNullOrEmpty(GitHubToken)) m.Headers.TryAddWithoutValidation("Authorization", "Bearer " + GitHubToken.Trim());
            }
            return m;
        }

        /// <summary>Downloads a binary file. Returns null on 404 or error, or when it is larger than maxBytes.</summary>
        public static byte[] GetBytes(string url, out int code, int timeoutMs = 30000, long maxBytes = 8 * 1024 * 1024)
        {
            code = 0;
            try
            {
                using (var cts = new CancellationTokenSource(timeoutMs))
                using (var resp = client.SendAsync(Req(url), System.Net.Http.HttpCompletionOption.ResponseHeadersRead, cts.Token).GetAwaiter().GetResult())
                {
                    code = (int)resp.StatusCode;
                    if (!resp.IsSuccessStatusCode) { if (code != 404) Log.Warn("Файл не загрузился (" + code + "): " + url); return null; }
                    using (var st = resp.Content.ReadAsStreamAsync(cts.Token).GetAwaiter().GetResult())
                    using (var ms = new MemoryStream())
                    {
                        var buf = new byte[65536]; int n;
                        while ((n = st.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > maxBytes) return null; }
                        Log.D("HTTP " + code + " файл " + ms.Length / 1024 + " КБ " + url);
                        return ms.ToArray();
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Файл не загрузился: " + ex.Message + " " + url); return null; }
        }

        /// <summary>Streams a (possibly large) file to disk. Returns null on success, else the error text.</summary>
        public static string Download(string url, string path, int timeoutMs = 3600000, Action<long, long> progress = null)
        {
            try
            {
                using (var cts = new CancellationTokenSource(timeoutMs))
                using (var resp = client.SendAsync(Req(url), System.Net.Http.HttpCompletionOption.ResponseHeadersRead, cts.Token).GetAwaiter().GetResult())
                {
                    if (!resp.IsSuccessStatusCode) return "HTTP " + (int)resp.StatusCode;
                    long total = resp.Content.Headers.ContentLength ?? -1, got = 0;
                    using (var st = resp.Content.ReadAsStreamAsync(cts.Token).GetAwaiter().GetResult())
                    using (var fs = File.Create(path))
                    {
                        var buf = new byte[1 << 16]; int n;
                        while ((n = st.Read(buf, 0, buf.Length)) > 0) { fs.Write(buf, 0, n); got += n; if (progress != null) progress(got, total); }
                    }
                }
                Log.D("Скачано: " + url + " → " + path);
                return null;
            }
            catch (Exception ex) { Log.Warn("Скачивание не удалось: " + url + " — " + ex.Message); return ex.Message; }
        }

        static HttpResult GetInner(string url, int timeoutMs)
        {
            var r = new HttpResult();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (var cts = new CancellationTokenSource(timeoutMs))
                    using (var resp = client.SendAsync(Req(url), cts.Token).GetAwaiter().GetResult())
                    {
                        r.Code = (int)resp.StatusCode;
                        r.Headers.Clear();
                        foreach (var h in resp.Headers) r.Headers[h.Key] = string.Join(", ", h.Value);
                        foreach (var h in resp.Content.Headers) r.Headers[h.Key] = string.Join(", ", h.Value);
                        r.Body = resp.Content.ReadAsStringAsync(cts.Token).GetAwaiter().GetResult();
                        if (resp.IsSuccessStatusCode) { r.Error = null; return r; }
                        r.Error = "HTTP " + r.Code;
                        if (r.Code == 404 || r.Code == 403 || r.Code == 401 || r.Code == 422 || r.Code == 429) return r;
                    }
                }
                catch (OperationCanceledException) { r.Code = 0; r.Error = L.T("таймаут"); }
                catch (Exception ex) { r.Code = 0; r.Error = (ex.InnerException ?? ex).Message; }
                Thread.Sleep(1500);
            }
            return r;
        }
    }

    public class ProcResult { public int Exit; public string Out; public string Err; }

    public static class Proc
    {
        public static ProcResult Run(string exe, string args, string cwd, int timeoutMs = 300000)
        {
            var sw = Stopwatch.StartNew();
            var res = RunInner(exe, args, cwd, timeoutMs);
            sw.Stop();
            var cmd = Path.GetFileName(exe) + " " + args + (cwd != null ? L.T("   (в ") + cwd + ")" : "");
            if (res.Exit != 0) Log.D("Процесс завершился с кодом " + res.Exit + " за " + Log.Ms(sw.ElapsedMilliseconds) + ": " + cmd + " → " + U.Short((res.Err ?? "") + " " + (res.Out ?? ""), 400));
            else Log.D("Процесс OK " + Log.Ms(sw.ElapsedMilliseconds) + ": " + cmd);
            if (sw.ElapsedMilliseconds > 60000) Log.Warn("Долгий процесс (" + Log.Ms(sw.ElapsedMilliseconds) + "): " + cmd);
            return res;
        }
        static ProcResult RunInner(string exe, string args, string cwd, int timeoutMs)
        {
            var res = new ProcResult();
            try
            {
                var psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.Latin1; psi.StandardErrorEncoding = Encoding.Latin1;   // byte-preserving; decoded in Dec()
                if (cwd != null) psi.WorkingDirectory = cwd;
                psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
                psi.EnvironmentVariables["GCM_INTERACTIVE"] = "never";
                psi.EnvironmentVariables["LC_ALL"] = "C";
                using (var p = Process.Start(psi))
                {
                    var so = new StringBuilder(); var se = new StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (so) so.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (se) se.AppendLine(e.Data); };
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } res.Exit = -2; res.Err = L.T("таймаут"); return res; }
                    p.WaitForExit();
                    res.Exit = p.ExitCode; res.Out = Dec(so.ToString()); res.Err = Dec(se.ToString());
                }
            }
            catch (Exception ex) { res.Exit = -1; res.Err = ex.Message; }
            return res;
        }
        static readonly UTF8Encoding strictUtf8 = new UTF8Encoding(false, true);
        static Encoding[] local;
        /// <summary>Text read as Latin-1 (1 char = 1 byte) → UTF-8; if it isn't valid UTF-8 (Windows system messages),
        /// the local OEM or ANSI code page, whichever reads more like real words.</summary>
        static string Dec(string latin1)
        {
            if (string.IsNullOrEmpty(latin1)) return latin1;
            var b = Encoding.Latin1.GetBytes(latin1);
            try { return strictUtf8.GetString(b); }
            catch (DecoderFallbackException) { }
            try
            {
                if (local == null)
                {
                    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                    var ti = System.Globalization.CultureInfo.CurrentCulture.TextInfo;
                    local = new[] { ti.OEMCodePage, ti.ANSICodePage }.Distinct().Select(cp => { try { return Encoding.GetEncoding(cp); } catch { return null; } }).Where(e => e != null).ToArray();
                }
                string best = null; int bestScore = -1;
                foreach (var e in local)
                {
                    var s = e.GetString(b);
                    int score = s.Count(c => char.IsLetter(c) && c > 127 && char.IsLower(c) && "оеаинтсрвлкмдпуяыьгзбчйхжшюцщэфёõéèàáíóúäöüçñ".IndexOf(c) >= 0);
                    if (score > bestScore) { best = s; bestScore = score; }
                }
                if (best != null) return best;
            }
            catch { }
            return Encoding.UTF8.GetString(b);
        }
        public static string Q(string s) { return "\"" + s.Replace("\"", "\\\"") + "\""; }
    }

    public static class U
    {
        public static string Norm(string s) { return (s ?? "").Trim().ToLowerInvariant(); }
        /// <summary>"1.7" / "v1.7" -> 107, else -1</summary>
        public static int VerKey(string s)
        {
            if (s == null) return -1;
            var m = Regex.Match(s.Trim(), @"^v?(\d+)\.(\d+)$", RegexOptions.IgnoreCase);
            if (!m.Success) return -1;
            return int.Parse(m.Groups[1].Value) * 100 + int.Parse(m.Groups[2].Value);
        }
        public static string NormUrl(string u)
        {
            if (string.IsNullOrEmpty(u)) return "";
            u = u.Trim().ToLowerInvariant();
            u = Regex.Replace(u, @"^git@([^:]+):", "https://$1/");
            u = Regex.Replace(u, @"^(https?://)[^@/]+@", "$1");
            u = u.Replace("http://", "https://").Replace("ssh.gitgud.io", "gitgud.io").Replace("www.github.com", "github.com");
            u = u.TrimEnd('/');
            if (u.EndsWith(".git")) u = u.Substring(0, u.Length - 4);
            u = Regex.Replace(u, @"/-/tree/.*$", "");
            u = Regex.Replace(u, @"/tree/.*$", "");
            return u;
        }
        public static bool WildMatch(string pattern, string value)
        {
            pattern = Norm(pattern); value = Norm(value);
            if (pattern == value) return true;
            if (!pattern.Contains("*")) return false;
            return Regex.IsMatch(value, "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$");
        }
        public static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Trim().Trim('.');
        }

        // Core filter: content that sexualises minors is never shown (cannot be disabled).
        // Ordinary words like "child"/"children"/"kids" (Biotech, pregnancy mods) are NOT in it.
        static readonly Regex Minor = new Regex(
            @"(\b|_|-)(loli|lolis|lolicon|shota|shotas|shotacon|cub|cubs|underage|under-age|preteen|pre-teen|teen|teens|teenager|young\s*pawns?)(\b|_|-)|ロリ|ショタ|萝莉|正太",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        public static List<string> ExtraBlock = new List<string>();   // user's own words (settings)
        public static bool IsMinorContent(params string[] texts)
        {
            foreach (var t in texts) if (!string.IsNullOrEmpty(t) && Minor.IsMatch(t)) return true;
            return false;
        }
        /// <summary>Returns the user's word that matched, or null.</summary>
        public static string UserBlockWord(params string[] texts)
        {
            foreach (var w in ExtraBlock)
            {
                if (string.IsNullOrWhiteSpace(w)) continue;
                var rx = new Regex(@"(\b|_|-)" + Regex.Escape(w.Trim()) + @"(\b|_|-)", RegexOptions.IgnoreCase);
                foreach (var t in texts) if (!string.IsNullOrEmpty(t) && rx.IsMatch(t)) return w.Trim();
            }
            return null;
        }
        public static string Short(string s, int n)
        {
            if (s == null) return "";
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length <= n ? s : s.Substring(0, n - 1) + "…";
        }
        public static string AppDir
        {
            get { return AppContext.BaseDirectory.TrimEnd('/', '\\'); }      // works for single-file builds too
        }
    }
}

namespace RJWModManager
{
    /// <summary>
    /// Finds out what freezes the window: Op() marks what the UI thread is doing, the watchdog pings the UI thread
    /// every 250 ms from a background thread and logs a WARN if it did not answer for more than 1.5 s.
    /// </summary>
    public static class Ui
    {
        static volatile string current = "ожидание";
        static long pongTicks = DateTime.UtcNow.Ticks;
        static int pending;

        class OpScope : IDisposable
        {
            readonly string prev, name; readonly Stopwatch sw = Stopwatch.StartNew();
            public OpScope(string n, string p) { name = n; prev = p; }
            public void Dispose()
            {
                current = prev;
                if (sw.ElapsedMilliseconds > 300) Log.Warn("Интерфейс: «" + name + "» заняло " + Log.Ms(sw.ElapsedMilliseconds) + " (окно в это время не отвечает)");
                else Log.D("Интерфейс: «" + name + "» " + Log.Ms(sw.ElapsedMilliseconds));
            }
        }
        public static IDisposable Op(string name) { var prev = current; current = name; return new OpScope(name, prev); }

        /// <summary>post = a way to run an action on the UI thread; alive = false once the window is gone.</summary>
        public static void StartWatchdog(Action<Action> post, Func<bool> alive)
        {
            var t = new Thread(() =>
            {
                long stallStart = 0; string stallOp = null;
                while (true)
                {
                    Thread.Sleep(250);
                    try
                    {
                        if (!alive()) return;
                        if (Interlocked.CompareExchange(ref pending, 1, 0) == 0)
                            post(() => { Interlocked.Exchange(ref pongTicks, DateTime.UtcNow.Ticks); Interlocked.Exchange(ref pending, 0); });
                        var lag = (DateTime.UtcNow.Ticks - Interlocked.Read(ref pongTicks)) / TimeSpan.TicksPerMillisecond;
                        if (lag > 1500 && stallStart == 0) { stallStart = DateTime.UtcNow.Ticks - lag * TimeSpan.TicksPerMillisecond; stallOp = current; Log.Warn("Окно не отвечает уже " + Log.Ms(lag) + "; в интерфейсе выполняется: " + stallOp); }
                        else if (lag < 500 && stallStart != 0)
                        {
                            Log.Warn("Окно снова отвечает; зависание длилось " + Log.Ms((DateTime.UtcNow.Ticks - stallStart) / TimeSpan.TicksPerMillisecond) + " (" + stallOp + ")");
                            stallStart = 0;
                        }
                    }
                    catch (ObjectDisposedException) { return; }
                    catch (InvalidOperationException) { }
                }
            });
            t.IsBackground = true; t.Name = "UI watchdog"; t.Start();
        }
    }
}

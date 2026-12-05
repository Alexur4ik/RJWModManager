using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RJWModManager
{
    /// <summary>
    /// Localization. The Russian text in the code is the key; L.T(text) returns it in the chosen language.
    /// Translations live in LangTable.cs (one row per phrase: ru, en, zh, ja, ko).
    /// Leading/trailing spaces and punctuation of a fragment are kept, so pieces of concatenated sentences translate too.
    /// Missing phrases fall back to English, then to Russian.
    /// </summary>
    public static class L
    {
        public static string Lang = "ru";                       // ru, en, zh, ja, ko
        public static readonly string[] Codes = { "en", "ru", "zh", "ja", "ko" };
        public static readonly string[] Names = { "English", "Русский", "中文（简体）", "日本語", "한국어" };
        public static bool IsAsian { get { return Lang == "zh" || Lang == "ja" || Lang == "ko"; } }

        /// <summary>Shown wherever an Asian translation is used.</summary>
        public static string AiNote(string code)
        {
            switch (code)
            {
                case "zh": return "此翻译由 AI 完成，可能有错误。";
                case "ja": return "この翻訳は AI によるもので、誤りを含む可能性があります。";
                case "ko": return "이 번역은 AI로 작성되었으며 오류가 있을 수 있습니다.";
                default: return null;
            }
        }

        static Dictionary<string, string[]> map;
        static readonly HashSet<string> missing = new HashSet<string>();
        static readonly Regex Edge = new Regex(@"^([\s\.,:;·—\-\(\)\[\]«»""'|/+…→←↕✖✗⚠⧉ℹ✓•└▶▼]*)(.*?)([\s\.,:;·—\-\(\)\[\]«»""'|/+…→←↕✖✗⚠⧉ℹ✓•]*)$", RegexOptions.Singleline | RegexOptions.Compiled);

        static void Load()
        {
            if (map != null) return;
            map = new Dictionary<string, string[]>();
            foreach (var row in LangTable.Rows)
            {
                if (row.Length < 2) continue;
                var k = Norm(row[0]);
                if (!map.ContainsKey(k)) map[k] = row;
            }
        }
        static string Norm(string s) { return s.Trim(); }

        public static string T(string ru)
        {
            if (string.IsNullOrEmpty(ru) || Lang == "ru") return ru;
            if (!Regex.IsMatch(ru, "[А-Яа-яЁё]")) return ru;          // nothing Russian to translate
            Load();
            string[] row;
            if (map.TryGetValue(Norm(ru), out row)) return Pick(row, ru);
            // keep surrounding spaces/punctuation, translate the core
            var m = Edge.Match(ru);
            if (m.Success && m.Groups[2].Value.Length > 0 && map.TryGetValue(m.Groups[2].Value, out row))
                return m.Groups[1].Value + Pick(row, m.Groups[2].Value) + m.Groups[3].Value;
            lock (missing) if (missing.Add(ru)) Log.D("Нет перевода [" + Lang + "]: " + ru);
            return ru;
        }
        static string Pick(string[] row, string ru)
        {
            int i = Lang == "en" ? 1 : Lang == "zh" ? 2 : Lang == "ja" ? 3 : Lang == "ko" ? 4 : 0;
            string res = i < row.Length && !string.IsNullOrEmpty(row[i]) ? row[i] : (row.Length > 1 && !string.IsNullOrEmpty(row[1]) ? row[1] : ru);
            // a row may be written without the edge spaces of the key: restore them
            var lead = ru.Length - ru.TrimStart().Length; var trail = ru.Length - ru.TrimEnd().Length;
            const string wide = "：，、。（）「」！？；";   // full-width punctuation already carries its own spacing
            if (lead > 0 && res.Length > 0 && !char.IsWhiteSpace(res[0]) && wide.IndexOf(res[0]) < 0) res = ru.Substring(0, lead) + res;
            if (trail > 0 && res.Length > 0 && !char.IsWhiteSpace(res[res.Length - 1]) && wide.IndexOf(res[res.Length - 1]) < 0) res = res + ru.Substring(ru.Length - trail);
            return res;
        }
        public static string F(string ru, params object[] a) { return string.Format(T(ru), a); }

        /// <summary>Kinds like "Несовместимость (вики RJW)": both parts are translated.</summary>
        public static string Kind(string k)
        {
            if (string.IsNullOrEmpty(k) || Lang == "ru") return k;
            var m = Regex.Match(k, @"^(.*?) \((.*)\)$");
            if (m.Success) return T(m.Groups[1].Value) + " (" + T(m.Groups[2].Value) + ")";
            return T(k);
        }
        /// <summary>"LL:extra, Вики Ed86/rjw, GitGud" — translates the word Вики.</summary>
        public static string Sources(string s) { return Lang == "ru" || s == null ? s : s.Replace("Вики ", T("Вики") + " "); }

        public static string FontFor(string lang)
        {
            switch (lang)
            {
                case "zh": return "Microsoft YaHei UI";
                case "ja": return "Yu Gothic UI";
                case "ko": return "Malgun Gothic";
                default: return "Segoe UI";
            }
        }
    }
}

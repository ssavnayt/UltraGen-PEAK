using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using UnityEngine;

namespace UltraGen
{
    /// <summary>
    /// Zero-dependency JSON localization loader synced with PEAK's active language
    /// (LocalizedText.CURRENT_LANGUAGE via reflection, with Application.systemLanguage fallback).
    /// Reads embedded lang/{code}.json resources and allows optional disk overrides in
    /// BepInEx/plugins/UltraGen/lang/{code}.json.
    /// </summary>
    public static class Loc
    {
        private static readonly Dictionary<string, Dictionary<string, string>> _tables =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private static string _lang = "en";
        private static bool _initialized;
        private static float _nextSyncTime;
        private static int _version = 1;

        private static bool _reflectionChecked;
        private static FieldInfo _fiCurrentLang;
        private static PropertyInfo _piCurrentLang;

        public static string CurrentLanguage
        {
            get
            {
                EnsureInit();
                return _lang;
            }
        }

        /// <summary>Increments whenever the active language changes so UIs can refresh cached labels.</summary>
        public static int Version
        {
            get
            {
                EnsureInit();
                return _version;
            }
        }

        public static void EnsureInit()
        {
            if (_initialized) return;
            _initialized = true;
            LoadLanguage("ru");
            LoadLanguage("en");
            LoadLanguage("es");
            SetLanguage(DetectGameLanguage());
        }

        /// <summary>Call periodically from Update() to live-sync with PEAK's language setting.</summary>
        public static void SyncWithGameLanguage()
        {
            EnsureInit();
            float now = Time.unscaledTime;
            if (now < _nextSyncTime) return;
            _nextSyncTime = now + 1.0f;
            string detected = DetectGameLanguage();
            if (!string.Equals(detected, _lang, StringComparison.OrdinalIgnoreCase))
            {
                SetLanguage(detected);
            }
        }

        public static void SetLanguage(string code)
        {
            code = NormalizeCode(code);
            if (!_tables.ContainsKey(code)) LoadLanguage(code);
            if (!_tables.ContainsKey(code)) code = "en";
            if (!string.Equals(_lang, code, StringComparison.OrdinalIgnoreCase))
            {
                _lang = code;
                _version++;
            }
        }

        public static string T(string key)
        {
            EnsureInit();
            if (string.IsNullOrEmpty(key)) return "";
            Dictionary<string, string> dict;
            string val;
            if (_tables.TryGetValue(_lang, out dict) && dict.TryGetValue(key, out val)) return val;
            if (_tables.TryGetValue("en", out dict) && dict.TryGetValue(key, out val)) return val;
            if (_tables.TryGetValue("ru", out dict) && dict.TryGetValue(key, out val)) return val;
            return key;
        }

        public static string F(string key, params object[] args)
        {
            string fmt = T(key);
            if (args == null || args.Length == 0) return fmt;
            try { return string.Format(fmt, args); }
            catch { return fmt; }
        }

        private static string NormalizeCode(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "en";
            string s = raw.Trim().ToLowerInvariant();
            if (s.StartsWith("ru") || s.Contains("russian") || s.Contains("рус")) return "ru";
            if (s.StartsWith("es") || s.Contains("spanish") || s.Contains("español") || s.Contains("espanol")) return "es";
            if (s.StartsWith("en") || s.Contains("english") || s.Contains("англ")) return "en";
            return "en";
        }

        private static string DetectGameLanguage()
        {
            // 1) Try PEAK's LocalizedText.CURRENT_LANGUAGE (static field or property)
            try
            {
                if (!_reflectionChecked)
                {
                    _reflectionChecked = true;
                    const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                    Type lt = Type.GetType("LocalizedText, Assembly-CSharp");
                    if (lt == null)
                    {
                        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            try
                            {
                                lt = asm.GetType("LocalizedText", false);
                                if (lt != null) break;
                            }
                            catch { }
                        }
                    }
                    if (lt != null)
                    {
                        _fiCurrentLang = lt.GetField("CURRENT_LANGUAGE", flags);
                        if (_fiCurrentLang == null)
                            _piCurrentLang = lt.GetProperty("CURRENT_LANGUAGE", flags);
                    }
                }

                object raw = null;
                if (_fiCurrentLang != null) raw = _fiCurrentLang.GetValue(null);
                else if (_piCurrentLang != null) raw = _piCurrentLang.GetValue(null, null);

                if (raw != null)
                {
                    string name = raw.ToString();
                    if (!string.IsNullOrEmpty(name)) return NormalizeCode(name);
                }
            }
            catch { }

            // 2) Fallback: Unity system language
            try
            {
                var sys = Application.systemLanguage;
                if (sys == SystemLanguage.Russian) return "ru";
                if (sys == SystemLanguage.Spanish) return "es";
            }
            catch { }

            return "en";
        }

        private static void LoadLanguage(string code)
        {
            code = NormalizeCode(code);
            string json = null;

            // Optional disk override: BepInEx/plugins/UltraGen/lang/{code}.json
            try
            {
                string diskPath = Path.Combine(Paths.PluginPath, "UltraGen", "lang", code + ".json");
                if (File.Exists(diskPath)) json = File.ReadAllText(diskPath, Encoding.UTF8);
            }
            catch { }

            // Embedded resource fallback: UltraGen.lang.{code}.json
            if (string.IsNullOrEmpty(json))
            {
                try
                {
                    var asm = typeof(Loc).Assembly;
                    string resName = "UltraGen.lang." + code + ".json";
                    using (var s = asm.GetManifestResourceStream(resName))
                    {
                        if (s != null)
                        {
                            using (var sr = new StreamReader(s, Encoding.UTF8))
                                json = sr.ReadToEnd();
                        }
                    }
                }
                catch (Exception e)
                {
                    Plugin.Log?.LogWarning("[UltraGen] Loc load " + code + ": " + e.Message);
                }
            }

            if (string.IsNullOrEmpty(json)) return;
            var dict = ParseFlatJson(json);
            if (dict.Count > 0) _tables[code] = dict;
        }

        // Minimal RFC-8259 flat object parser: { "key": "value", ... }
        private static Dictionary<string, string> ParseFlatJson(string json)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(json)) return dict;
            int i = 0, n = json.Length;

            SkipWs(json, ref i, n);
            if (i >= n || json[i] != '{') return dict;
            i++;

            while (i < n)
            {
                SkipWs(json, ref i, n);
                if (i >= n || json[i] == '}') break;
                if (json[i] == ',') { i++; continue; }

                string key = ReadString(json, ref i, n);
                if (key == null) break;

                SkipWs(json, ref i, n);
                if (i >= n || json[i] != ':') break;
                i++;

                SkipWs(json, ref i, n);
                string val = ReadString(json, ref i, n);
                if (val == null) break;

                dict[key] = val;
            }
            return dict;
        }

        private static void SkipWs(string s, ref int i, int n)
        {
            while (i < n)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF') i++;
                else break;
            }
        }

        private static string ReadString(string s, ref int i, int n)
        {
            if (i >= n || s[i] != '"') return null;
            i++;
            var sb = new StringBuilder();
            while (i < n)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i < n)
                {
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 <= n)
                            {
                                string hex = s.Substring(i, 4);
                                int code;
                                if (int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out code))
                                    sb.Append((char)code);
                                i += 4;
                            }
                            break;
                        default: sb.Append(e); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return null;
        }
    }
}

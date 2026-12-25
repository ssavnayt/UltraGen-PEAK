using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace UltraGen
{
    /// <summary>
    /// Lightweight geometry recorder: every Kit.Prim call is dumped to JSON after a stage is built.
    /// Used by tools/render_geo.py to render Blender previews of the exact arena geometry.
    /// </summary>
    public static class GeoDump
    {
        private class Entry
        {
            public string kind, name, mat;
            public string[] faceMats;
            public Vector3 pos, scale, euler;
            public Color color;
            public bool collider, trigger, antiClimb;
        }

        private static readonly List<Entry> _entries = new List<Entry>();
        private static readonly Dictionary<int, int> _byInstance = new Dictionary<int, int>();
        private static string _stage = "unknown";
        private static bool _active;
        private static bool _warned;

        public static void Begin(string stage)
        {
            _entries.Clear();
            _byInstance.Clear();
            _stage = string.IsNullOrEmpty(stage) ? "unknown" : stage;
            _active = true;
        }

        public static void Record(string kind, string name, Vector3 pos, Vector3 scale, Quaternion rot, Material mat, bool collider, bool trigger,
            string[] faceMats = null, bool antiClimb = false)
        {
            if (!_active) return;
            try
            {
                var e = new Entry
                {
                    kind = kind, name = name, pos = pos, scale = scale, euler = rot.eulerAngles,
                    collider = collider, trigger = trigger, faceMats = faceMats, antiClimb = antiClimb
                };
                if (mat != null)
                {
                    e.mat = mat.name;
                    e.color = mat.HasProperty("_Color") ? mat.color : Color.white;
                }
                else
                {
                    e.mat = "none";
                    e.color = Color.white;
                }
                _entries.Add(e);
            }
            catch { }
        }

        /// <summary>Associates a created GameObject with the most recently recorded entry so later helpers can annotate it.</summary>
        public static void Bind(GameObject go)
        {
            if (!_active || go == null || _entries.Count == 0) return;
            try { _byInstance[go.GetInstanceID()] = _entries.Count - 1; } catch { }
        }

        public static void MarkAntiClimb(GameObject go)
        {
            if (!_active || go == null) return;
            try
            {
                int idx;
                if (_byInstance.TryGetValue(go.GetInstanceID(), out idx) && idx >= 0 && idx < _entries.Count)
                    _entries[idx].antiClimb = true;
            }
            catch { }
        }

        public static void End()
        {
            if (!_active) return;
            _active = false;
            try { Write(); }
            catch (Exception e)
            {
                if (!_warned) { _warned = true; Plugin.Log?.LogWarning("[GeoDump] " + e.Message); }
            }
        }

        private static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        private static string Dir()
        {
            try
            {
                string env = Environment.GetEnvironmentVariable("ULTRAGEN_GEO_DIR");
                if (!string.IsNullOrEmpty(env)) return env;
            }
            catch { }
            string[] cands = { "Z:\\home\\alobab\\UltraGen\\geo_dump", "/home/alobab/UltraGen/geo_dump" };
            foreach (string c in cands)
            {
                try { Directory.CreateDirectory(c); return c; }
                catch { }
            }
            return null;
        }

        private static void Write()
        {
            string dir = Dir();
            if (dir == null) return;
            string safe = _stage.Replace(' ', '_');
            var sb = new StringBuilder(1 << 18);
            sb.Append("{\"stage\":\"").Append(safe).Append("\",\"objs\":[");
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"k\":\"").Append(e.kind).Append("\",\"n\":\"");
                AppendEscaped(sb, e.name);
                sb.Append("\",\"p\":[").Append(F(e.pos.x)).Append(',').Append(F(e.pos.y)).Append(',').Append(F(e.pos.z));
                sb.Append("],\"s\":[").Append(F(e.scale.x)).Append(',').Append(F(e.scale.y)).Append(',').Append(F(e.scale.z));
                sb.Append("],\"r\":[").Append(F(e.euler.x)).Append(',').Append(F(e.euler.y)).Append(',').Append(F(e.euler.z));
                sb.Append("],\"c\":[").Append(F(e.color.r)).Append(',').Append(F(e.color.g)).Append(',').Append(F(e.color.b)).Append(',').Append(F(e.color.a));
                sb.Append("],\"m\":\"");
                AppendEscaped(sb, e.mat ?? "none");
                sb.Append("\",\"col\":").Append(e.collider ? "1" : "0").Append(",\"tr\":").Append(e.trigger ? "1" : "0");
                if (e.antiClimb) sb.Append(",\"ac\":1");
                if (e.faceMats != null && e.faceMats.Length > 0)
                {
                    sb.Append(",\"fm\":[");
                    for (int f = 0; f < e.faceMats.Length; f++)
                    {
                        if (f > 0) sb.Append(',');
                        sb.Append('"');
                        AppendEscaped(sb, e.faceMats[f] ?? "none");
                        sb.Append('"');
                    }
                    sb.Append(']');
                }
                sb.Append('}');
            }
            sb.Append("]}");
            string path = Path.Combine(dir, safe + ".json");
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        private static void AppendEscaped(StringBuilder sb, string s)
        {
            if (s == null) return;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n' || c == '\r' || c == '\t') sb.Append(' ');
                else if (c >= 32) sb.Append(c);
            }
        }
    }
}

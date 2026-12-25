using UnityEngine;

namespace UltraGen
{
    /// <summary>Short-lived emissive particle burst (crate loot, checkpoints, stage entry, finales).</summary>
    public class UltraBurstFx : MonoBehaviour
    {
        private struct P { public Transform t; public Vector3 vel; public float spin; }
        private P[] _p;
        private float _age, _dur = 0.9f;

        public static void Spawn(Vector3 pos, Color color, int count, float radius, float duration = 0.9f)
        {
            if (count <= 0) return;
            var go = new GameObject("UltraBurstFx");
            go.transform.position = pos;
            var fx = go.AddComponent<UltraBurstFx>();
            fx.Build(pos, color, count, radius, duration);
        }

        private void Build(Vector3 pos, Color color, int count, float radius, float duration)
        {
            _dur = Mathf.Max(0.2f, duration);
            _p = new P[count];
            var mat = Kit.Emissive("fx_burst_" + ColorUtility.ToHtmlStringRGB(color), color, 2.8f);
            for (int i = 0; i < count; i++)
            {
                float a = (i / (float)count) * 360f + Random.value * 35f;
                float up = Random.Range(0.35f, 1.15f);
                var go = Kit.Box(transform, "Spark", pos, Vector3.one * Random.Range(0.06f, 0.14f), mat, null, false);
                var p = new P { t = go.transform };
                float hs = radius * Random.Range(0.55f, 1.35f);
                p.vel = new Vector3(Mathf.Cos(a * Mathf.Deg2Rad) * hs, up * radius * 1.5f, Mathf.Sin(a * Mathf.Deg2Rad) * hs);
                p.spin = Random.Range(-360f, 360f);
                _p[i] = p;
            }
        }

        private void Update()
        {
            _age += Time.deltaTime;
            float k = Mathf.Clamp01(_age / _dur);
            if (_p != null)
            {
                for (int i = 0; i < _p.Length; i++)
                {
                    var t = _p[i].t;
                    if (t == null) continue;
                    _p[i].vel += Vector3.down * (5.5f * Time.deltaTime);
                    t.position += _p[i].vel * Time.deltaTime;
                    t.Rotate(Vector3.one, _p[i].spin * Time.deltaTime, Space.Self);
                    float s = Mathf.Max(0.001f, 1f - k);
                    t.localScale = Vector3.one * s * 0.12f;
                }
            }
            if (k >= 1f) Destroy(gameObject);
        }
    }

    /// <summary>Cheap drifting glow motes/fireflies confined to a box; persists for the stage lifetime.</summary>
    public class UltraAmbientFx : MonoBehaviour
    {
        private Transform[] _motes;
        private Vector3[] _base;
        private float[] _phase;
        private float _t;

        public static UltraAmbientFx Spawn(Transform parent, string name, Vector3 center, Vector3 size, Color color, int count)
        {
            if (count <= 0) return null;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            var fx = go.AddComponent<UltraAmbientFx>();
            fx.Build(center, size, color, count);
            return fx;
        }

        private void Build(Vector3 center, Vector3 size, Color color, int count)
        {
            _motes = new Transform[count];
            _base = new Vector3[count];
            _phase = new float[count];
            var mat = Kit.Emissive("fx_amb_" + ColorUtility.ToHtmlStringRGB(color), color, 1.9f);
            for (int i = 0; i < count; i++)
            {
                Vector3 p = center + new Vector3(Random.Range(-0.5f, 0.5f) * size.x, Random.Range(-0.5f, 0.5f) * size.y, Random.Range(-0.5f, 0.5f) * size.z);
                var go = Kit.Box(transform, "Mote", p, Vector3.one * Random.Range(0.06f, 0.13f), mat, null, false);
                _motes[i] = go.transform;
                _base[i] = p;
                _phase[i] = Random.Range(0f, 6.28f);
            }
        }

        private void Update()
        {
            if (_motes == null) return;
            _t += Time.deltaTime;
            for (int i = 0; i < _motes.Length; i++)
            {
                var t = _motes[i];
                if (t == null) continue;
                float ph = _phase[i];
                t.position = _base[i] + new Vector3(Mathf.Sin(_t * 0.6f + ph) * 0.6f, Mathf.Sin(_t * 0.9f + ph * 1.7f) * 0.45f, Mathf.Cos(_t * 0.5f + ph) * 0.6f);
                float pulse = 0.65f + 0.35f * Mathf.Sin(_t * 2.2f + ph * 3.1f);
                t.localScale = Vector3.one * (0.09f * pulse);
                t.Rotate(Vector3.up, 40f * Time.deltaTime, Space.Self);
            }
        }
    }

    public static class UltraVfx
    {
        public static void Burst(Vector3 pos, Color color, int count = 20, float radius = 2.6f, float duration = 0.9f)
        {
            UltraBurstFx.Spawn(pos, color, count, radius, duration);
        }

        public static void Ambient(Transform parent, string name, Vector3 center, Vector3 size, Color color, int count)
        {
            UltraAmbientFx.Spawn(parent, name, center, size, color, count);
        }

        /// <summary>Common stage-entry effect: sparkling spawn column, campfire embers and a small burst ring.</summary>
        public static void StageIntroFx(Transform root, Vector3 spawn, Vector3 finish, Color accent)
        {
            try
            {
                Ambient(root, "FxSpawnMotes", spawn + Vector3.up * 2.2f, new Vector3(7f, 3.6f, 7f), Color.Lerp(accent, Color.white, 0.35f), 16);
                Ambient(root, "FxFinishMotes", finish + Vector3.up * 1.8f, new Vector3(8f, 3.0f, 8f), new Color(1f, 0.72f, 0.32f), 14);
                Burst(spawn + Vector3.up * 1.0f, accent, 22, 3.0f, 1.1f);
            }
            catch { }
        }
    }
}

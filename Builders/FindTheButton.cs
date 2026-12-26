using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;

namespace UltraGen
{
    /// <summary>Runtime logic for the Find The Button stage.</summary>
    public class FindButtonRuntime : UltraStageRuntime
    {
        public GameObject gate;
        public GameObject openFx;
        public UltraButton[] byId;
        public Renderer[] halos;
        public Material haloOffMat;
        public Material haloWrongMat;
        public Material haloRightMat;
        public int correctId;
        public bool opened;
        private float _lastRemoteWrongToastAt = -99f;

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            opened = false;
        }

        private void ApplyHalo(int id, int state)
        {
            if (halos == null || id < 0 || id >= halos.Length) return;
            var r = halos[id];
            if (r == null) return;
            r.sharedMaterial = state == 2 ? haloRightMat : (state == 1 ? haloWrongMat : haloOffMat);
        }

        private static Vector3 FxPos(UltraButton b)
        {
            return b.transform.position + b.transform.forward * 0.3f;
        }

        /// <summary>Host-only authoritative press resolution. Only this single correct button opens the exit.</summary>
        public override void OnButtonPressed(UltraButton b, Character c)
        {
            if (b == null || b.pressed || opened)
            {
                if (b != null) b.ClearPending();
                return;
            }
            if (controller == null || !controller.IsHostAuthority)
            {
                b.ClearPending();
                return;
            }
            ResolveButtonHost(b);
        }

        /// <summary>Host-only: handles a remote client's press request (event 16).</summary>
        public override void OnButtonRequest(int buttonId)
        {
            if (controller == null || !controller.IsHostAuthority) return;
            UltraButton b = (byId != null && buttonId >= 0 && buttonId < byId.Length) ? byId[buttonId] : null;
            if (b == null || b.pressed || opened)
            {
                controller.NetStageEvent(1, 0, buttonId);
                return;
            }
            ResolveButtonHost(b);
        }

        private void ResolveButtonHost(UltraButton b)
        {
            if (b == null || b.pressed || opened)
            {
                if (b != null) b.ClearPending();
                return;
            }
            bool ok = b.id == correctId;
            b.MarkPressed(ok);
            Vector3 p = FxPos(b);
            if (!ok)
            {
                ApplyHalo(b.id, 1);
                UltraVfx.Burst(p, new Color(1f, 0.2f, 0.15f), 14, 2.0f, 0.85f);
                try { AssetLib.Play("action_jump_land", p, 0.7f, 0.82f); } catch { }
                if (controller != null)
                {
                    controller.Toast("Не та кнопка! Она стала красной — ищи дальше.", new Color(1f, 0.42f, 0.36f));
                    controller.NetStageEvent(1, 1, b.id);
                }
                Plugin.Log.LogInfo($"[FindTheButton] host resolved button #{b.id}: WRONG");
                return;
            }
            ApplyHalo(b.id, 2);
            UltraVfx.Burst(p, new Color(0.25f, 1f, 0.45f), 28, 3.2f, 1.1f);
            try { AssetLib.Play("action_get_up", p, 0.85f, 1.0f); } catch { }
            OpenGate();
            if (controller != null) controller.NetStageEvent(1, 2, b.id);
            Plugin.Log.LogInfo($"[FindTheButton] host resolved button #{b.id}: CORRECT");
        }

        public override void OnNetEvent(byte type, int a, int b)
        {
            if (type != 1) return;
            UltraButton btn = (byId != null && b >= 0 && b < byId.Length) ? byId[b] : null;
            if (a == 0)
            {
                // Host rejected the request (already pressed / exit already open) — release the local lock.
                if (btn != null) btn.ClearPending();
                return;
            }
            if (a == 1)
            {
                if (btn != null) btn.MarkPressed(false);
                ApplyHalo(b, 1);
                if (btn != null)
                {
                    Vector3 p = FxPos(btn);
                    UltraVfx.Burst(p, new Color(1f, 0.2f, 0.15f), 14, 2.0f, 0.85f);
                    try { AssetLib.Play("action_jump_land", p, 0.7f, 0.82f); } catch { }
                }
                if (Time.time - _lastRemoteWrongToastAt > 2.0f)
                {
                    _lastRemoteWrongToastAt = Time.time;
                    try { if (controller != null) controller.Toast("Кто-то нажал не ту кнопку!", new Color(1f, 0.45f, 0.38f)); } catch { }
                }
            }
            else if (a == 2)
            {
                if (btn != null) btn.MarkPressed(true);
                ApplyHalo(b, 2);
                if (btn != null)
                {
                    Vector3 p = FxPos(btn);
                    UltraVfx.Burst(p, new Color(0.25f, 1f, 0.45f), 28, 3.2f, 1.1f);
                    try { AssetLib.Play("action_get_up", p, 0.85f, 1.0f); } catch { }
                }
                OpenGate();
            }
        }

        private void OpenGate()
        {
            if (opened) return;
            opened = true;
            if (gate != null) gate.SetActive(false);
            if (openFx != null) openFx.SetActive(true);
            if (byId != null)
                for (int i = 0; i < byId.Length; i++)
                    if (byId[i] != null) byId[i].LockAfterOpen();
            UltraVfx.Burst(new Vector3(0f, 2.7f, 31.8f), new Color(0.3f, 1f, 0.5f), 34, 4.0f, 1.3f);
            if (controller != null) controller.Toast("Верная кнопка! Выход открыт — беги к костру!", new Color(0.4f, 1f, 0.55f));
            try { GUIManager.instance.Quicksave(); } catch { }
            Plugin.Log.LogInfo("[FindTheButton] correct button pressed, exit opened (all other buttons locked)!");
        }
    }

    public static class FindTheButtonStage
    {
        private struct Slot
        {
            public Vector3 pos;
            public Vector3 normal;
        }

        private struct Box2
        {
            public float minX, maxX, minZ, maxZ;
        }

        private struct CratePlan
        {
            public float x, z, dx, dz;
        }

        // Button rows span the full interior height (ceiling bottom at y = 16.2):
        // low 1.4..5.8 (4 rows), mid 5.0..9.5 (4 rows), upper 8.8..13.0 (4 rows), high 12.0..15.3 (3 rows).
        private static readonly float[] WallRows = { 1.55f, 2.85f, 4.15f, 5.45f, 6.80f, 8.05f, 9.30f, 10.55f, 11.70f, 12.85f, 13.95f, 14.95f };
        // Pillars have base trim up to 0.7 and a wider cap starting at 15.25.
        private static readonly float[] PillarRows = { 1.55f, 2.85f, 4.15f, 5.45f, 6.80f, 8.05f, 9.30f, 10.55f, 11.70f, 12.85f, 13.95f };

        private static Box2 MakeBox(float cx, float cz, float halfX, float halfZ)
        {
            return new Box2 { minX = cx - halfX, maxX = cx + halfX, minZ = cz - halfZ, maxZ = cz + halfZ };
        }

        private static Box2 CrateCorridor(float x, float z, float dx, float dz, float pad)
        {
            const float half = 1.0f;
            float x0 = Mathf.Min(x, x + dx), x1 = Mathf.Max(x, x + dx);
            float z0 = Mathf.Min(z, z + dz), z1 = Mathf.Max(z, z + dz);
            return new Box2 { minX = x0 - half - pad, maxX = x1 + half + pad, minZ = z0 - half - pad, maxZ = z1 + half + pad };
        }

        private static bool BoxesOverlap(Box2 a, Box2 b)
        {
            return a.minX < b.maxX && a.maxX > b.minX && a.minZ < b.maxZ && a.maxZ > b.minZ;
        }

        private static bool PathClearOfPoint(float x, float z, float dx, float dz, float px, float pz, float r)
        {
            for (int i = 0; i <= 2; i++)
            {
                float t = i * 0.5f;
                float qx = x + dx * t - px;
                float qz = z + dz * t - pz;
                if (qx * qx + qz * qz < r * r) return false;
            }
            return true;
        }

        private static bool NearBeam(float t)
        {
            // Ceiling beams run along x and z at multiples of 8.8 m, bottom at y = 15.35.
            return Mathf.Abs(t - Mathf.Round(t / 8.8f) * 8.8f) < 1.05f;
        }

        private static void AddWallSlots(List<Slot> slots, Vector3 facePoint, Vector3 normal, Vector3 along, float from, float to, float step,
            float[] heights, float skipCenter, System.Func<float, float, bool> allow)
        {
            float len = to - from;
            int n = Mathf.FloorToInt(len / step + 0.0001f);
            for (int i = 0; i <= n; i++)
            {
                float t = from + i * step;
                if (skipCenter > 0f && Mathf.Abs(t) < skipCenter) continue;
                foreach (float y in heights)
                {
                    if (allow != null && !allow(t, y)) continue;
                    // Low rows sit on the wainscot (7 cm thick), all other rows are flush with the wall face.
                    float off = y < 2.25f ? 0.075f : 0f;
                    Vector3 p = facePoint + normal * off + along * t;
                    p.y = y;
                    slots.Add(new Slot { pos = p, normal = normal });
                }
            }
        }

        private static void AddPillarSlots(List<Slot> slots, Vector3 center, float width, float[] ys)
        {
            Vector3[] normals = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
            float o = width * 0.5f + 0.02f;
            foreach (float y in ys)
            {
                foreach (var n in normals)
                {
                    slots.Add(new Slot
                    {
                        pos = new Vector3(center.x + n.x * o, y, center.z + n.z * o),
                        normal = n
                    });
                }
            }
        }

        private static void HintBoard(Transform root, string name, Vector3 pos, float yaw, float width, float height, Material bg, string text, Color color, float charSize)
        {
            if (Kit.HideAllWorldText) return;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            Kit.Box(root, name + "_bg", pos, new Vector3(width, height, 0.16f), bg, rot, false);
            Vector3 fwd = rot * Vector3.forward;
            // Font front faces local -Z, so the two copies sit on opposite sides facing outwards.
            Kit.Text(root, name + "_front", text, pos - fwd * 0.095f, rot, charSize, color, 64);
            Kit.Text(root, name + "_back", text, pos + fwd * 0.095f, rot * Quaternion.Euler(0f, 180f, 0f), charSize, color, 64);
        }

        public static StageResult Build(Transform root, RunPlan plan, int stageIndex, int seed)
        {
            var rng = new System.Random(seed + 777);
            var env = new StageEnv
            {
                ambient = new Color(0.52f, 0.47f, 0.40f),
                fog = true,
                fogExponential = false,
                fogColor = new Color(0.20f, 0.17f, 0.15f),
                fogStart = 26f,
                fogEnd = 125f,
                sunColor = new Color(1f, 0.92f, 0.8f),
                sunIntensity = 0.55f,
                sunEnabled = false,
                moonEnabled = false,
                skyTop = new Color(0.10f, 0.09f, 0.12f),
                skyMid = new Color(0.20f, 0.17f, 0.2f),
                skyBottom = new Color(0.30f, 0.26f, 0.25f),
                timeOfDay = 12f,
                solidBackground = true,
                backgroundColor = new Color(0.05f, 0.045f, 0.05f)
            };
            var res = new StageResult { env = env };

            // ---------- materials ----------
            var floorMat = Kit.Lit("ftb_floor", new Color(0.86f, 0.82f, 0.74f), Kit.TexChecker(StageEnv.Hex("#c9c0ad"), StageEnv.Hex("#8f8879"), 8), 0.15f, 0f, null, new Vector2(17f, 17f));
            var wallMat = Kit.Lit("ftb_wall", new Color(0.80f, 0.74f, 0.63f), Kit.TexConcrete(), 0.08f, 0f, null, new Vector2(16f, 4f));
            var wainscot = Kit.Lit("ftb_wainscot", new Color(0.30f, 0.21f, 0.14f), Kit.TexMetalPlate(), 0.2f, 0.05f, null, new Vector2(24f, 2f));
            var ceilingMat = Kit.Lit("ftb_ceiling", new Color(0.24f, 0.22f, 0.22f), Kit.TexConcrete(), 0.05f, 0f, null, new Vector2(14f, 14f));
            var pillarMat = Kit.Lit("ftb_pillar", new Color(0.78f, 0.75f, 0.68f), Kit.TexConcrete(), 0.12f, 0f, null, new Vector2(2f, 10f));
            var balconyMat = Kit.Lit("ftb_balcony", new Color(0.42f, 0.30f, 0.18f), Kit.TexMetalPlate(), 0.22f, 0.05f, null, new Vector2(8f, 2f));
            var gateMat = Kit.Lit("ftb_gate", new Color(0.26f, 0.27f, 0.31f), Kit.TexMetalPlate(), 0.35f, 0.55f, null, new Vector2(4f, 3f));
            var gateGlow = Kit.Emissive("ftb_gate_red", new Color(1f, 0.16f, 0.1f), 2.2f);
            var lampMat = Kit.Emissive("ftb_lamp", new Color(1f, 0.88f, 0.65f), 2.0f);
            var railMat = Kit.Solid("ftb_rail", "#2c2016", 0.25f, 0.2f);
            var woodMat = Kit.Lit("ftb_radio_table", new Color(0.45f, 0.31f, 0.18f), Kit.TexCrateWood(), 0.2f, 0f, null, new Vector2(1f, 1f));
            var boardBg = Kit.Solid("ftb_board_bg", "#13243a", 0.2f);
            var boardTrim = Kit.Emissive("ftb_board_trim", new Color(0.2f, 0.75f, 1f), 1.6f);

            // ---------- hall shell ----------
            // interior: x,z in [-31.6, 31.6], floor top y=0, ceiling bottom y=16.2
            Kit.Box(root, "Floor", new Vector3(0f, -0.5f, 0f), new Vector3(67.2f, 1f, 67.2f), floorMat);
            Kit.Box(root, "Ceiling", new Vector3(0f, 16.7f, 0f), new Vector3(67.2f, 1f, 67.2f), ceilingMat);
            // south wall (-z)
            Kit.Box(root, "WallS", new Vector3(0f, 8.2f, -32.4f), new Vector3(67.2f, 16.4f, 1.6f), wallMat);
            // east / west walls
            Kit.Box(root, "WallE", new Vector3(32.4f, 8.2f, 0f), new Vector3(1.6f, 16.4f, 67.2f), wallMat);
            Kit.Box(root, "WallW", new Vector3(-32.4f, 8.2f, 0f), new Vector3(1.6f, 16.4f, 67.2f), wallMat);
            // north wall (+z) with doorway x in [-4,4], y in [0,5.4]
            Kit.Box(root, "WallN_L", new Vector3(-18.6f, 8.2f, 32.4f), new Vector3(29.2f, 16.4f, 1.6f), wallMat);
            Kit.Box(root, "WallN_R", new Vector3(18.6f, 8.2f, 32.4f), new Vector3(29.2f, 16.4f, 1.6f), wallMat);
            Kit.Box(root, "WallN_Top", new Vector3(0f, 10.9f, 32.4f), new Vector3(8f, 11f, 1.6f), wallMat);
            // wainscot strips (visual only)
            Kit.Box(root, "WainscotS", new Vector3(0f, 1.1f, -31.57f), new Vector3(63.2f, 2.2f, 0.08f), wainscot, null, false);
            Kit.Box(root, "WainscotE", new Vector3(31.57f, 1.1f, 0f), new Vector3(0.08f, 2.2f, 63.2f), wainscot, null, false);
            Kit.Box(root, "WainscotW", new Vector3(-31.57f, 1.1f, 0f), new Vector3(0.08f, 2.2f, 63.2f), wainscot, null, false);
            Kit.Box(root, "WainscotN_L", new Vector3(-18.6f, 1.1f, 31.57f), new Vector3(26.0f, 2.2f, 0.08f), wainscot, null, false);
            Kit.Box(root, "WainscotN_R", new Vector3(18.6f, 1.1f, 31.57f), new Vector3(26.0f, 2.2f, 0.08f), wainscot, null, false);

            // ---------- ceiling beams + lights ----------
            for (int i = -3; i <= 3; i++)
            {
                Kit.Box(root, "BeamX", new Vector3(0f, 15.7f, i * 8.8f), new Vector3(63.2f, 0.7f, 0.6f), railMat, null, false);
                Kit.Box(root, "BeamZ", new Vector3(i * 8.8f, 15.7f, 0f), new Vector3(0.6f, 0.7f, 63.2f), railMat, null, false);
            }
            int lightIdx = 0;
            for (int ix = -2; ix <= 2; ix++)
            {
                for (int iz = -2; iz <= 2; iz++)
                {
                    Vector3 c = new Vector3(ix * 12.4f, 16.05f, iz * 12.4f);
                    Kit.Box(root, "LampPanel", c + new Vector3(0f, -0.06f, 0f), new Vector3(3.8f, 0.1f, 3.8f), lampMat, null, false);
                    Kit.Box(root, "LampFrame", c + new Vector3(0f, 0.02f, 0f), new Vector3(4.3f, 0.12f, 4.3f), railMat, null, false);
                    Kit.PointLight(root, c + new Vector3(0f, -1.3f, 0f), new Color(1f, 0.88f, 0.68f), 1.45f, 22f, "HallLight" + (lightIdx++));
                }
            }

            // ---------- pillars ----------
            Vector3[] pillarPos =
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(-14f, 0f, -12f), new Vector3(14f, 0f, -12f),
                new Vector3(-14f, 0f, 0f), new Vector3(14f, 0f, 0f),
                new Vector3(-14f, 0f, 12f), new Vector3(14f, 0f, 12f)
            };
            float[] pillarW = { 2.6f, 1.7f, 1.7f, 1.7f, 1.7f, 1.7f, 1.7f, 1.7f };
            for (int i = 0; i < pillarPos.Length; i++)
            {
                float w = pillarW[i];
                Kit.Box(root, "Pillar" + i, new Vector3(pillarPos[i].x, 8.1f, pillarPos[i].z), new Vector3(w, 16.2f, w), pillarMat);
                Kit.Box(root, "PillarBase" + i, new Vector3(pillarPos[i].x, 0.35f, pillarPos[i].z), new Vector3(w + 0.45f, 0.7f, w + 0.45f), wainscot);
                Kit.Box(root, "PillarCap" + i, new Vector3(pillarPos[i].x, 15.55f, pillarPos[i].z), new Vector3(w + 0.5f, 0.6f, w + 0.5f), pillarMat, null, false);
            }

            // ---------- side balconies (top y = 5.2) ----------
            foreach (float s in new[] { -1f, 1f })
            {
                // platform x in [25.8,31.6] -> center 28.7 width 5.8; z in [-20.5,20.5]
                Kit.Box(root, "Balcony", new Vector3(s * 28.7f, 4.95f, 0f), new Vector3(5.8f, 0.5f, 41f), balconyMat);
                for (int k = -2; k <= 2; k++)
                {
                    Kit.Box(root, "BalconyCol", new Vector3(s * 26.25f, 2.35f, k * 8.4f), new Vector3(0.6f, 4.7f, 0.6f), pillarMat);
                }
                // railing (visual only)
                Kit.Box(root, "RailTop", new Vector3(s * 25.95f, 6.15f, 0f), new Vector3(0.14f, 0.14f, 41f), railMat, null, false);
                for (int k = -6; k <= 6; k++)
                    Kit.Box(root, "RailPost", new Vector3(s * 25.95f, 5.65f, k * 3.2f), new Vector3(0.1f, 0.95f, 0.1f), railMat, null, false);
                // ground ramps to balcony: at z in [-31.2,-20.5] and [20.5,31.2]
                Kit.Ramp(root, "BalconyRampS", new Vector3(s * 28.4f, 0.02f, -31.2f), new Vector3(s * 28.4f, 5.2f, -20.5f), 4.4f, 0.5f, balconyMat);
                Kit.Ramp(root, "BalconyRampN", new Vector3(s * 28.4f, 0.02f, 31.2f), new Vector3(s * 28.4f, 5.2f, 20.5f), 4.4f, 0.5f, balconyMat);
            }

            // ---------- high balcony on the east wall (top y = 10.2) ----------
            // platform x in [27.7, 31.6] -> center 29.65 width 3.9; z in [-10, 10]
            Kit.Box(root, "HighBalcony", new Vector3(29.65f, 9.975f, 0f), new Vector3(3.9f, 0.45f, 20f), balconyMat);
            Kit.Box(root, "HighRailTop", new Vector3(27.8f, 11.15f, 0f), new Vector3(0.14f, 0.14f, 20f), railMat, null, false);
            for (int k = -3; k <= 3; k++)
                Kit.Box(root, "HighRailPost", new Vector3(27.8f, 10.65f, k * 3.1f), new Vector3(0.1f, 0.95f, 0.1f), railMat, null, false);
            // ramp from main right balcony (z=20, y=5.2) up to high balcony edge (z=10, y=10.2)
            Kit.Ramp(root, "HighBalconyRamp", new Vector3(29.65f, 5.2f, 20.0f), new Vector3(29.65f, 10.2f, 10.0f), 3.1f, 0.42f, balconyMat);
            Kit.PointLight(root, new Vector3(29.4f, 13.2f, 0f), new Color(0.85f, 0.9f, 1f), 1.2f, 16f, "HighBalconyLight");

            // ---------- radio table + radio near spawn ----------
            float radioX = 4.2f, radioZ = -22.8f, tableTop = 0.84f, radioYaw = -118f;
            Kit.Box(root, "RadioTableTop", new Vector3(radioX, tableTop - 0.06f, radioZ), new Vector3(1.6f, 0.12f, 1.15f), woodMat, null, false);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Kit.Box(root, "RadioTableLeg", new Vector3(radioX + sx * 0.68f, 0.39f, radioZ + sz * 0.45f), new Vector3(0.12f, 0.78f, 0.12f), railMat, null, false);
            int embeddedCount = UltraRadio.EmbeddedTrackCount;
            var radio = UltraRadio.Create(root, new Vector3(radioX, tableTop, radioZ), radioYaw, seed % Mathf.Max(1, embeddedCount));
            if (radio != null) radio.gameObject.layer = Kit.MapLayer;
            HintBoard(root, "RadioSign", new Vector3(radioX, 2.62f, radioZ), 0f, 4.6f, 1.35f, boardBg,
                "РАДИО · E — вкл/выкл\nF7 — следующий трек\nВстроенных песен в DLL: " + embeddedCount, new Color(0.62f, 0.92f, 1f), 0.04f);
            Kit.Box(root, "RadioSignTrimT", new Vector3(radioX, 3.32f, radioZ - 0.09f), new Vector3(4.6f, 0.06f, 0.05f), boardTrim, null, false);
            Kit.Box(root, "RadioSignTrimB", new Vector3(radioX, 1.92f, radioZ - 0.09f), new Vector3(4.6f, 0.06f, 0.05f), boardTrim, null, false);
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(root, "RadioSignPost", new Vector3(radioX + s * 2.0f, 0.97f, radioZ), new Vector3(0.14f, 1.94f, 0.14f), railMat, null, false);

            // ---------- spawn arch + start pad ----------
            Kit.Box(root, "StartPad", new Vector3(0f, 0.02f, -25f), new Vector3(4.6f, 0.06f, 4.6f), Kit.Lit("ftb_startpad", Color.white, Kit.TexChecker(StageEnv.Hex("#b8362e"), StageEnv.Hex("#e8dfcc"), 8), 0.2f, 0f, null, new Vector2(2f, 2f)), null, false);
            Kit.Box(root, "StartArchL", new Vector3(-5.2f, 2.4f, -29.5f), new Vector3(0.6f, 4.8f, 0.6f), pillarMat);
            Kit.Box(root, "StartArchR", new Vector3(5.2f, 2.4f, -29.5f), new Vector3(0.6f, 4.8f, 0.6f), pillarMat);
            Kit.Box(root, "StartArchTop", new Vector3(0f, 5.0f, -29.5f), new Vector3(11f, 1.0f, 0.6f), railMat);
            Kit.Text(root, "StartTitle", "FIND THE BUTTON", new Vector3(0f, 5.02f, -29.15f), Quaternion.Euler(0f, 180f, 0f), 0.075f, new Color(1f, 0.85f, 0.45f), 64);
            Kit.Text(root, "StartHint", "Кнопок мало: одна рабочая, остальные краснеют. Ищи по всей высоте зала!\\nЯщики: E 30 с — припасы.", new Vector3(0f, 3.5f, -29.15f), Quaternion.Euler(0f, 180f, 0f), 0.034f, Color.white, 64);
            Kit.PointLight(root, new Vector3(0f, 4.2f, -25f), new Color(1f, 0.8f, 0.55f), 1.5f, 18f, "SpawnLight");

            // ---------- hint banner in front of spawn ----------
            float bannerZ = -21.8f, bannerPostZ = bannerZ + 0.4f;
            for (int s = -1; s <= 1; s += 2)
            {
                Kit.Box(root, "HintBannerPost", new Vector3(s * 7.8f, 2.7f, bannerPostZ), new Vector3(0.42f, 5.4f, 0.42f), railMat);
                Kit.Box(root, "HintBannerPostCap", new Vector3(s * 7.8f, 5.5f, bannerPostZ), new Vector3(0.56f, 0.2f, 0.56f), railMat, null, false);
            }

            // ---------- pushable crates with loot underneath ----------
            var obstacles = new List<Box2>();
            for (int i = 0; i < pillarPos.Length; i++)
                obstacles.Add(MakeBox(pillarPos[i].x, pillarPos[i].z, pillarW[i] * 0.5f + 0.25f, pillarW[i] * 0.5f + 0.25f));
            obstacles.Add(MakeBox(7.8f, bannerPostZ, 0.24f, 0.24f));
            obstacles.Add(MakeBox(-7.8f, bannerPostZ, 0.24f, 0.24f));

            const float crateCenterY = 0.94f; // CrateKit collider is 1.88 tall -> rests flush on the floor
            int crateTarget = 32;
            var cratePlans = new List<CratePlan>();
            var crateRects = new List<Box2>();
            int crateTries = 0;
            while (cratePlans.Count < crateTarget && crateTries < 12000)
            {
                crateTries++;
                float x = -22f + (float)rng.NextDouble() * 44f;
                float z = -22f + (float)rng.NextDouble() * 44f;
                int dirIdx = rng.Next(4);
                float len = 2.3f + (float)rng.NextDouble() * 0.5f;
                float dx = dirIdx == 0 ? len : (dirIdx == 1 ? -len : 0f);
                float dz = dirIdx == 2 ? len : (dirIdx == 3 ? -len : 0f);
                float ex = x + dx, ez = z + dz;
                // initial and destination footprints stay well clear of walls, balconies, ramps and cols
                if (Mathf.Abs(x) > 22.2f || Mathf.Abs(z) > 22.2f || Mathf.Abs(ex) > 22.2f || Mathf.Abs(ez) > 22.2f) continue;
                // keep the spawn plaza (start pad, radio, hint banner) open
                if (!PathClearOfPoint(x, z, dx, dz, 0f, -25f, 8.2f)) continue;
                Box2 cr = CrateCorridor(x, z, dx, dz, 0.35f);
                bool ok = true;
                for (int i = 0; i < obstacles.Count; i++)
                    if (BoxesOverlap(cr, obstacles[i])) { ok = false; break; }
                if (!ok) continue;
                for (int i = 0; i < crateRects.Count; i++)
                    if (BoxesOverlap(cr, crateRects[i])) { ok = false; break; }
                if (!ok) continue;
                cratePlans.Add(new CratePlan { x = x, z = z, dx = dx, dz = dz });
                crateRects.Add(cr);
            }
            for (int ci = 0; ci < cratePlans.Count; ci++)
            {
                var cp = cratePlans[ci];
                Transform lidPivot;
                Renderer lidRenderer;
                float yaw = rng.Next(4) * 90f;
                var crateGo = CrateKit.Create(root, "PushCrate_" + ci, new Vector3(cp.x, crateCenterY, cp.z), 2f, yaw, false, out lidPivot, out lidRenderer);
                crateGo.layer = Kit.MapLayer;
                var pc = crateGo.AddComponent<UltraPushCrate>();
                pc.holdSeconds = 30f;
                pc.lootKind = LootKind.AnySupply;
                pc.label = "Сдвинуть ящик";
                pc.Bind(ci + 1, new Vector3(cp.dx, 0f, cp.dz), new Vector3(0f, -0.56f, 0f));
            }

            // ---------- collect button slots over walls and pillars (full height) ----------
            var slots = new List<Slot>();
            // south wall: face z=-31.6, normal +Z, along X, full width
            AddWallSlots(slots, new Vector3(0f, 0f, -31.6f), Vector3.forward, Vector3.right, -29.4f, 29.4f, 1.2f, WallRows, 0f,
                (t, y) => !(y > 14.3f && NearBeam(t)));
            // north wall: face z=31.6, normal -Z, skip doorway/gate area |x|<5.3
            AddWallSlots(slots, new Vector3(0f, 0f, 31.6f), Vector3.back, Vector3.right, -29.4f, 29.4f, 1.2f, WallRows, 5.3f,
                (t, y) => !(y > 14.3f && NearBeam(t)));
            // east wall: face x=31.6, normal -X, along Z; skip main balcony slab, high balcony slab, high balcony ramp and ceiling beams
            AddWallSlots(slots, new Vector3(31.6f, 0f, 0f), Vector3.left, Vector3.forward, -29.4f, 29.4f, 1.2f, WallRows, 0f,
                (z, y) =>
                {
                    if (y > 14.3f && NearBeam(z)) return false;
                    if (Mathf.Abs(z) < 21.1f && y > 4.05f && y < 5.85f) return false; // main balcony slab y 4.7..5.2
                    if (Mathf.Abs(z) < 10.65f && y > 9.1f && y < 10.9f) return false; // high balcony slab y 9.75..10.2
                    if (z > 9.35f && z < 20.65f)
                    {
                        float rampY = 15.2f - 0.5f * z; // high balcony ramp: y=10.2 at z=10 -> y=5.2 at z=20
                        if (y > rampY - 0.95f && y < rampY + 0.95f) return false;
                    }
                    return true;
                });
            // west wall: face x=-31.6, normal +X, along Z; skip main balcony slab and ceiling beams
            AddWallSlots(slots, new Vector3(-31.6f, 0f, 0f), Vector3.right, Vector3.forward, -29.4f, 29.4f, 1.2f, WallRows, 0f,
                (z, y) =>
                {
                    if (y > 14.3f && NearBeam(z)) return false;
                    if (Mathf.Abs(z) < 21.1f && y > 4.05f && y < 5.85f) return false;
                    return true;
                });
            // pillars: four faces each, full usable height between base (top 0.7) and cap (bottom 15.25)
            for (int i = 0; i < pillarPos.Length; i++)
                AddPillarSlots(slots, pillarPos[i], pillarW[i], PillarRows);

            // shuffle slots
            for (int i = slots.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                var t = slots[i]; slots[i] = slots[j]; slots[j] = t;
            }

            int players = plan != null ? Mathf.Clamp(plan.Players, 1, 20) : 1;
            if (plan == null)
            {
                try { if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null) players = Mathf.Max(1, PhotonNetwork.CurrentRoom.PlayerCount); } catch { }
            }
            // Exact 150 buttons per player (e.g. 1p=150, 2p=300, ...), bounded only by available slots.
            int perPlayer = 150;
            int wanted = perPlayer * players;
            int count = Mathf.Min(wanted, slots.Count);
            if (count < 1) count = 1;
            int correctId = rng.Next(count);

            // rules board (shows the actual button count for this lobby)
            Kit.Box(root, "StartRulesBg", new Vector3(0f, 4.15f, bannerZ), new Vector3(15f, 2.6f, 0.16f), boardBg, null, false);
            Kit.Box(root, "StartRulesTrimT", new Vector3(0f, 5.42f, bannerZ), new Vector3(15.1f, 0.08f, 0.2f), boardTrim, null, false);
            Kit.Box(root, "StartRulesTrimB", new Vector3(0f, 2.88f, bannerZ), new Vector3(15.1f, 0.08f, 0.2f), boardTrim, null, false);
            string rulesText =
                "FIND THE BUTTON · кнопок: " + count + " (рабочая одна) — ищи по всей высоте зала!\n" +
                "Удерживай кнопку 1 с: неверная краснеет, верная зеленеет и открывает выход.\n" +
                "Ящики: удерживай E 30 с — сдвинь ящик, под ним всегда 1–2 припаса.\n" +
                "Найди рабочую кнопку и зажги костёр.";
            Kit.Text(root, "StartRulesFront", rulesText, new Vector3(0f, 4.15f, bannerZ - 0.095f), Quaternion.identity, 0.046f, new Color(1f, 0.95f, 0.78f), 64);
            Kit.Text(root, "StartRulesBack", rulesText, new Vector3(0f, 4.15f, bannerZ + 0.095f), Quaternion.Euler(0f, 180f, 0f), 0.046f, new Color(1f, 0.95f, 0.78f), 64);

            // ---------- shared button materials + build buttons ----------
            var offCapMat = Kit.Emissive("ftb_btn_cap_off", new Color(0.22f, 0.50f, 0.62f), 0.65f, 0.3f);
            var wrongCapMat = Kit.Emissive("ftb_btn_cap_wrong", new Color(1f, 0.12f, 0.1f), 3.6f, 0.25f);
            var rightCapMat = Kit.Emissive("ftb_btn_cap_right", new Color(0.1f, 1f, 0.34f), 4.0f, 0.25f);
            // Unpressed = muted grey-blue (visible at distance but clearly inert); wrong = red, right = green.
            var offHaloMat = Kit.Unlit("ftb_btn_halo_off", new Color(0.32f, 0.39f, 0.46f), 0.62f);
            var wrongHaloMat = Kit.Unlit("ftb_btn_halo_wrong", new Color(1f, 0.12f, 0.08f), 2.2f);
            var rightHaloMat = Kit.Unlit("ftb_btn_halo_right", new Color(0.1f, 1f, 0.36f), 2.4f);
            var plateMat = Kit.Lit("btn_plate", new Color(0.24f, 0.25f, 0.28f), Kit.TexMetalPlate(), 0.35f, 0.5f, null, new Vector2(1f, 1f));
            var byId = new UltraButton[count];
            var haloRenderers = new Renderer[count];
            for (int i = 0; i < count; i++)
            {
                var s = slots[i];
                Vector3 normal = s.normal.normalized;
                Quaternion rot = Quaternion.LookRotation(normal, Vector3.up);
                var bRoot = new GameObject("Button_" + i);
                bRoot.transform.SetParent(root, false);
                bRoot.transform.position = s.pos;
                bRoot.transform.rotation = rot;
                bRoot.layer = Kit.MapLayer;
                var col = bRoot.AddComponent<BoxCollider>();
                col.size = new Vector3(0.9f, 0.9f, 0.34f);
                col.center = new Vector3(0f, 0f, 0.13f);
                // mounting plate behind the halo
                Kit.Box(bRoot.transform, "Plate", s.pos + normal * 0.05f, new Vector3(0.8f, 0.8f, 0.10f), plateMat, rot, false);
                Quaternion discRot = rot * Quaternion.Euler(90f, 0f, 0f);
                // large unlit glowing halo disc (radius 0.38, fits 1 m button pitch without overlap) so states read from across the hall
                var halo = Kit.Cylinder(bRoot.transform, "Halo", s.pos + normal * 0.115f, 0.38f, 0.03f, offHaloMat, discRot, false);
                var haloR = halo.GetComponent<MeshRenderer>();
                if (haloR != null)
                {
                    haloR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    haloR.receiveShadows = false;
                }
                // bright HDR neon cap
                var cap = Kit.Cylinder(bRoot.transform, "Cap", s.pos + normal * 0.195f, 0.235f, 0.13f, offCapMat, discRot, false);
                var capR = cap.GetComponent<MeshRenderer>();
                if (capR != null)
                {
                    capR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    capR.receiveShadows = false;
                }
                var ub = bRoot.AddComponent<UltraButton>();
                ub.Setup(i, capR, cap.transform, offCapMat, wrongCapMat, rightCapMat);
                byId[i] = ub;
                haloRenderers[i] = haloR;
            }

            // ---------- exit gate + corridor ----------
            // Hall floor top is y=0 and spans z up to +33.6. The corridor floor starts exactly at
            // z=33.6 (flush, zero overlap -> no z-fighting) and runs to the end wall. Corridor
            // interior width 8 m matches the north doorway; walls start at the north wall outer
            // face z=33.2, ceiling bottom y=5.4 matches the doorway lintel top.
            Kit.Box(root, "CorridorFloor", new Vector3(0f, -0.25f, 41.0f), new Vector3(10.4f, 0.5f, 14.8f), floorMat);
            Kit.Box(root, "CorridorWallE", new Vector3(4.6f, 2.9f, 40.5f), new Vector3(1.2f, 5.8f, 14.6f), wallMat);
            Kit.Box(root, "CorridorWallW", new Vector3(-4.6f, 2.9f, 40.5f), new Vector3(1.2f, 5.8f, 14.6f), wallMat);
            Kit.Box(root, "CorridorCeil", new Vector3(0f, 5.8f, 40.8f), new Vector3(10.4f, 0.8f, 15.2f), ceilingMat);
            Kit.Box(root, "CorridorEnd", new Vector3(0f, 2.9f, 48.4f), new Vector3(10.4f, 5.8f, 1.2f), wallMat);
            Kit.Box(root, "CorridorLamp", new Vector3(0f, 5.32f, 39.5f), new Vector3(1.4f, 0.1f, 3.2f), Kit.Emissive("ftb_corridor_lamp", new Color(0.45f, 1f, 0.55f), 2.0f), null, false);
            Kit.PointLight(root, new Vector3(0f, 4.4f, 40f), new Color(0.6f, 1f, 0.68f), 1.5f, 18f, "CorridorLight");
            // gate root (active until opened)
            var gate = new GameObject("ExitGate");
            gate.transform.SetParent(root, false);
            gate.transform.position = new Vector3(0f, 2.7f, 32.3f);
            gate.layer = Kit.MapLayer;
            var gCol = gate.AddComponent<BoxCollider>();
            gCol.size = new Vector3(8f, 5.4f, 0.55f);
            Kit.Box(gate.transform, "GateSlab", new Vector3(0f, 2.7f, 32.3f), new Vector3(8f, 5.4f, 0.36f), gateMat, null, false);
            for (int i = -3; i <= 3; i++)
                Kit.Box(gate.transform, "GateBar", new Vector3(i * 1.05f, 2.7f, 32.08f), new Vector3(0.16f, 5.3f, 0.16f), gateGlow, null, false);
            Kit.Box(gate.transform, "GateLock", new Vector3(0f, 2.9f, 32.02f), new Vector3(1.5f, 1.5f, 0.16f), gateGlow, null, false);
            Kit.Sign(gate.transform, "GateSign", new Vector3(0f, 6.2f, 31.38f), 180f, 7.6f, 1.15f, Kit.Solid("ftb_gatesign_bg", "#2a0a08", 0.2f), "ВЫХОД ЗАКРЫТ · НАЙДИ КНОПКУ", new Color(1f, 0.3f, 0.22f), 0.07f, 0.16f);
            // open feedback visuals (inactive until correct press)
            var openFx = new GameObject("ExitOpenFx");
            openFx.transform.SetParent(root, false);
            Kit.Box(openFx.transform, "OpenSignBg", new Vector3(0f, 6.2f, 31.38f), new Vector3(7.6f, 1.15f, 0.18f), Kit.Solid("ftb_opensign_bg", "#06240f", 0.2f), null, false);
            Kit.Text(openFx.transform, "OpenSignText", "ВЫХОД ОТКРЫТ!", new Vector3(0f, 6.2f, 31.28f), Quaternion.identity, 0.085f, new Color(0.35f, 1f, 0.5f), 64);
            Kit.Box(openFx.transform, "OpenGlowL", new Vector3(-4.1f, 2.7f, 31.9f), new Vector3(0.3f, 5.4f, 0.3f), Kit.Emissive("ftb_open_green", new Color(0.2f, 1f, 0.45f), 2.6f), null, false);
            Kit.Box(openFx.transform, "OpenGlowR", new Vector3(4.1f, 2.7f, 31.9f), new Vector3(0.3f, 5.4f, 0.3f), Kit.Emissive("ftb_open_green", new Color(0.2f, 1f, 0.45f), 2.6f), null, false);
            Kit.PointLight(openFx.transform, new Vector3(0f, 4.2f, 30.5f), new Color(0.3f, 1f, 0.5f), 1.8f, 16f, "OpenLight");
            openFx.SetActive(false);

            // ---------- ambient VFX: hall dust, cool motes + colored neon ceiling beam accents ----------
            UltraVfx.Ambient(root, "HallDust", new Vector3(0f, 7.5f, 0f), new Vector3(58f, 12f, 58f), new Color(1f, 0.86f, 0.55f), 26);
            UltraVfx.Ambient(root, "HallCoolMotes", new Vector3(0f, 8.5f, 0f), new Vector3(54f, 10f, 44f), new Color(0.35f, 0.85f, 1f), 18);
            var beamCyan = Kit.Emissive("ftb_beam_cyan", new Color(0.1f, 0.85f, 1f), 2.2f);
            var beamMagenta = Kit.Emissive("ftb_beam_magenta", new Color(1f, 0.2f, 0.75f), 2.2f);
            var beamAmber = Kit.Emissive("ftb_beam_amber", new Color(1f, 0.62f, 0.15f), 2.2f);
            Kit.Box(root, "BeamTubeCyan", new Vector3(24.7f, 15.14f, 0f), new Vector3(0.16f, 0.16f, 34f), beamCyan, null, false);
            Kit.Box(root, "BeamTubeMagenta", new Vector3(-24.7f, 15.14f, 0f), new Vector3(0.16f, 0.16f, 34f), beamMagenta, null, false);
            Kit.Box(root, "BeamTubeAmberN", new Vector3(0f, 15.14f, 24.6f), new Vector3(34f, 0.16f, 0.16f), beamAmber, null, false);
            Kit.Box(root, "BeamTubeAmberS", new Vector3(0f, 15.14f, -24.6f), new Vector3(34f, 0.16f, 0.16f), beamAmber, null, false);
            Kit.PointLight(root, new Vector3(23f, 12.5f, -8f), new Color(0.25f, 0.8f, 1f), 1.1f, 22f, "HallBeamLightCyan");
            Kit.PointLight(root, new Vector3(-23f, 12.5f, 8f), new Color(1f, 0.3f, 0.75f), 1.1f, 22f, "HallBeamLightMagenta");

            // ---------- runtime ----------
            var rtGo = new GameObject("FindButtonRuntime");
            rtGo.transform.SetParent(root, false);
            var rt = rtGo.AddComponent<FindButtonRuntime>();
            rt.gate = gate;
            rt.openFx = openFx;
            rt.byId = byId;
            rt.halos = haloRenderers;
            rt.haloOffMat = offHaloMat;
            rt.haloWrongMat = wrongHaloMat;
            rt.haloRightMat = rightHaloMat;
            rt.correctId = correctId;

            res.spawnPoint = new Vector3(0f, 0.15f, -25f);
            res.spawnYaw = 0f;
            res.checkpointPoint = res.spawnPoint;
            res.checkpointYaw = 0f;
            res.campfirePoint = new Vector3(0f, 0.02f, 43.5f);
            Kit.AncientStatue(root, "CampfireAncientStatue", new Vector3(-2.85f, 0f, 43.5f), 0.9f, 90f);
            res.runtime = rt;
            Plugin.Log.LogInfo($"[FindTheButton] built buttons={count} wanted={wanted} perPlayer={perPlayer} players={players} slots={slots.Count} correct={correctId} crates={cratePlans.Count} radio={radio != null} rows={WallRows.Length} ancientStatue=campfire seed={seed}");
            return res;
        }
    }
}

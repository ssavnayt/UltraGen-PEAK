using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Rendering;

namespace UltraGen
{
    /// <summary>Minefield runtime: opens each gate only after its checkpoint is reached and syncs gate opening to clients.</summary>
    public class MinefieldRuntime : UltraStageRuntime
    {
        public GameObject[] gates = new GameObject[0];
        public Vector3[] checkpointPositions = new Vector3[0];
        public Vector3[] gatePoints = new Vector3[0];
        public float checkpointMatchRadius = 10f;
        public bool[] opened = new bool[0];

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            int n = gates != null ? gates.Length : 0;
            opened = new bool[n];
            for (int i = 0; i < n; i++)
            {
                opened[i] = false;
                if (gates[i] != null) gates[i].SetActive(true);
            }
        }

        private void Update()
        {
            if (checkpointPositions == null || gates == null || controller == null || !controller.IsHostAuthority) return;
            var chars = Character.AllCharacters;
            if (chars == null || chars.Count == 0) return;
            float rSq = checkpointMatchRadius * checkpointMatchRadius;
            for (int i = 0; i < checkpointPositions.Length && i < gates.Length; i++)
            {
                if (opened != null && i < opened.Length && opened[i]) continue;
                Vector3 c = checkpointPositions[i];
                for (int p = 0; p < chars.Count; p++)
                {
                    var ch = chars[p];
                    if (!HazardUtil.IsRealPlayer(ch) || ch.data == null || ch.data.dead) continue;
                    Vector3 pp = ch.Center;
                    float dx = pp.x - c.x, dz = pp.z - c.z;
                    if (dx * dx + dz * dz <= rSq)
                    {
                        OpenGate(i, true);
                        break;
                    }
                }
            }
        }

        public override void OnCheckpointReached(Vector3 pos, string label)
        {
            if (checkpointPositions == null || gates == null) return;
            float px = pos.x, pz = pos.z;
            for (int i = 0; i < checkpointPositions.Length && i < gates.Length; i++)
            {
                if (opened != null && i < opened.Length && opened[i]) continue;
                Vector3 c = checkpointPositions[i];
                float dx = px - c.x, dz = pz - c.z;
                if (dx * dx + dz * dz <= checkpointMatchRadius * checkpointMatchRadius)
                    OpenGate(i, true);
            }
        }

        public override void OnNetEvent(byte type, int a, int b)
        {
            if (type == 23)
            {
                if (controller != null && controller.IsHostAuthority && gates != null && a >= 0 && a < gates.Length)
                    OpenGate(a, true);
                return;
            }
            if (type != 1) return;
            if (gates == null || a < 0 || a >= gates.Length) return;
            OpenGate(a, false);
        }

        private void OpenGate(int idx, bool broadcast)
        {
            if (gates == null || idx < 0 || idx >= gates.Length) return;
            if (opened != null && idx < opened.Length)
            {
                if (opened[idx]) return;
                opened[idx] = true;
            }
            try
            {
                if (gatePoints != null && idx < gatePoints.Length)
                    UltraVfx.Burst(gatePoints[idx] + Vector3.up * 2.6f, new Color(1f, 0.85f, 0.35f), 22, 3.4f, 1.0f);
            }
            catch { }
            if (gates[idx] != null) gates[idx].SetActive(false);
            if (broadcast && controller != null)
            {
                try { controller.NetStageEvent((byte)(controller.IsHostAuthority ? 1 : 23), idx, 0); } catch { }
            }
        }
    }

    /// <summary>Minefield: a huge grass-covered field seeded with hidden anti-personnel mines, gated checkpoints and supplies.</summary>
    public static class MinefieldStage
    {
        private const float BaseHalfX = 112f;
        private const float BaseZMin = -12f;
        private const float BaseLen = 1520f;         // extended for 10 checkpoints (z from -12 to 1508)
        private const float FinMargin = 8f;
        private const int CheckpointCount = 10;
        // 1-player spacing; scales with field so total tuft count stays bounded on the 3x field
        private const float BaseGrassSpacing = 0.44f;
        private const float BaseChunkSize = 36f;

        private struct SupplySpec
        {
            public Vector3 pos;
            public int kind; // 0 = rescue, 1 = food, 2 = bandage
        }

        private sealed class GrassChunk
        {
            public readonly List<Vector3> va = new List<Vector3>();
            public readonly List<int> ta = new List<int>();
            public readonly List<Vector3> vb = new List<Vector3>();
            public readonly List<int> tb = new List<int>();
        }

        private static bool SupplyNear(List<SupplySpec> supplies, float x, float z, float r)
        {
            if (supplies == null) return false;
            float r2 = r * r;
            for (int i = 0; i < supplies.Count; i++)
            {
                float dx = x - supplies[i].pos.x, dz = z - supplies[i].pos.z;
                if (dx * dx + dz * dz < r2) return true;
            }
            return false;
        }

        private static bool GrassExcluded(float x, float z, float finZ, Vector3[] cps, float[] gateZ, List<SupplySpec> supplies)
        {
            // start pad, board and sign clearing
            if (Mathf.Abs(x) < 9.5f && z > -5.5f && z < 5.8f) return true;
            // finish pad, flags, banner and campfire
            if (Mathf.Abs(x) < 10.5f && z > finZ - 7.8f && z < finZ + 7.8f) return true;
            // checkpoint pads, flags and tall beacons
            if (cps != null)
            {
                for (int i = 0; i < cps.Length; i++)
                    if (Mathf.Abs(x - cps[i].x) < 6.5f && Mathf.Abs(z - cps[i].z) < 6.0f) return true;
            }
            // cleared strip under each gate barrier (full width so beams and signs stay readable)
            if (gateZ != null)
            {
                for (int i = 0; i < gateZ.Length; i++)
                    if (Mathf.Abs(z - gateZ[i]) < 1.25f) return true;
            }
            // supply pads
            if (SupplyNear(supplies, x, z, 2.1f)) return true;
            return false;
        }

        private static bool MineExcluded(float x, float z, float halfX, Vector3[] cps, float[] gateZ, float finZ, List<SupplySpec> supplies)
        {
            if (z < 13.5f || z > finZ - 9.5f) return true;      // start/finish safe zones
            if (Mathf.Abs(x) > halfX - 5.0f) return true;       // inside the fence
            if (cps != null)
            {
                for (int i = 0; i < cps.Length; i++)
                {
                    float dx = x - cps[i].x, dz = z - cps[i].z;
                    if (dx * dx + dz * dz < 11.5f * 11.5f) return true; // checkpoint safe zone
                }
            }
            if (gateZ != null)
            {
                for (int i = 0; i < gateZ.Length; i++)
                    if (Mathf.Abs(z - gateZ[i]) < 3.5f) return true; // gate clearance
            }
            if (SupplyNear(supplies, x, z, 3.3f)) return true;  // supply cache safe zone
            return false;
        }

        private static void AddBlade(List<Vector3> v, List<int> t, float x, float z, float h, float w, float leanX, float leanZ, Vector3 dir)
        {
            int b = v.Count;
            Vector3 bc = new Vector3(x, 0f, z);
            Vector3 tc = new Vector3(x + leanX, h, z + leanZ);
            v.Add(bc - dir * (w * 0.5f));
            v.Add(bc + dir * (w * 0.5f));
            v.Add(tc + dir * (w * 0.30f));
            v.Add(tc - dir * (w * 0.30f));
            t.Add(b); t.Add(b + 1); t.Add(b + 2);
            t.Add(b); t.Add(b + 2); t.Add(b + 3);
        }

        private static void AddTuft(GrassChunk c, bool second, float x, float z, float h, float w, float yaw, float leanX, float leanZ)
        {
            var v = second ? c.vb : c.va;
            var t = second ? c.tb : c.ta;
            Vector3 d1 = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
            Vector3 d2 = new Vector3(-d1.z, 0f, d1.x);
            AddBlade(v, t, x, z, h, w, leanX, leanZ, d1);
            AddBlade(v, t, x, z, h * 0.94f, w * 0.9f, -leanX, -leanZ, d2);
        }

        private static Material BladeMat(string key, Color col)
        {
            var m = Kit.Lit(key, col, null, 0.02f, 0f);
            if (m != null && m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f); // double-sided
            return m;
        }

        private static void BuildGrassMesh(Transform root, string name, GrassChunk c, Material matA, Material matB)
        {
            int na = c.va.Count;
            int nb = c.vb.Count;
            var verts = new Vector3[na + nb];
            for (int i = 0; i < na; i++) verts[i] = c.va[i];
            for (int i = 0; i < nb; i++) verts[na + i] = c.vb[i];
            var trisA = c.ta.ToArray();
            var trisB = new int[c.tb.Count];
            for (int i = 0; i < c.tb.Count; i++) trisB[i] = c.tb[i] + na;
            var mesh = new Mesh { name = name };
            mesh.vertices = verts;
            mesh.subMeshCount = 2;
            mesh.SetTriangles(trisA, 0);
            mesh.SetTriangles(trisB, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.position = Vector3.zero;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new Material[] { matA, matB };
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static readonly Color[] CheckpointColors =
        {
            new Color(0.45f, 1f, 0.62f),
            new Color(0.45f, 0.82f, 1f),
            new Color(1f, 0.86f, 0.42f),
            new Color(0.92f, 0.62f, 1f),
            new Color(0.45f, 1f, 0.92f),
            new Color(1f, 0.66f, 0.48f)
        };

        private static void BuildCheckpoint(Transform root, int idx, int total, Vector3 pos, Material poleMat, Material padMat)
        {
            float x = pos.x, z = pos.z;
            Color cpColor = CheckpointColors[idx % CheckpointColors.Length];
            var flagMat = Kit.Emissive("mine_cp_flag_" + idx, cpColor, 1.9f);
            var edgeMat = Kit.Emissive("mine_cp_edge_" + idx, cpColor, 1.3f);
            // 3.2 m radius checker pad (6.4 m square) with glowing inlay border
            Kit.Box(root, "CheckpointPad_" + idx, new Vector3(x, 0.035f, z), new Vector3(6.4f, 0.07f, 6.4f), padMat, null, false);
            Kit.Box(root, "CheckpointEdgeX_" + idx + "A", new Vector3(x, 0.079f, z - 3.08f), new Vector3(6.22f, 0.028f, 0.12f), edgeMat, null, false);
            Kit.Box(root, "CheckpointEdgeX_" + idx + "B", new Vector3(x, 0.079f, z + 3.08f), new Vector3(6.22f, 0.028f, 0.12f), edgeMat, null, false);
            Kit.Box(root, "CheckpointEdgeZ_" + idx + "A", new Vector3(x - 3.08f, 0.079f, z), new Vector3(0.12f, 0.028f, 6.22f), edgeMat, null, false);
            Kit.Box(root, "CheckpointEdgeZ_" + idx + "B", new Vector3(x + 3.08f, 0.079f, z), new Vector3(0.12f, 0.028f, 6.22f), edgeMat, null, false);
            // tall central flag/beacon
            Kit.Cylinder(root, "CheckpointPole_" + idx, new Vector3(x, 3.35f, z), 0.09f, 6.7f, poleMat, null, false);
            Kit.Sphere(root, "CheckpointBeacon_" + idx, new Vector3(x, 6.82f, z), 0.58f, flagMat, null, false);
            Kit.Box(root, "CheckpointFlag_" + idx, new Vector3(x + 1.25f, 6.0f, z), new Vector3(2.3f, 1.2f, 0.06f), flagMat, null, false);
            // side flags
            for (int s = -1; s <= 1; s += 2)
            {
                float sx = x + s * 3.0f;
                Kit.Cylinder(root, "CheckpointSidePole_" + idx, new Vector3(sx, 2.5f, z), 0.07f, 5.0f, poleMat, null, false);
                Kit.Sphere(root, "CheckpointSideBeacon_" + idx, new Vector3(sx, 5.08f, z), 0.34f, flagMat, null, false);
                Kit.Box(root, "CheckpointSideFlag_" + idx, new Vector3(sx + s * 0.62f, 4.45f, z), new Vector3(1.15f, 0.62f, 0.05f), flagMat, null, false);
            }
            var trig = Kit.TriggerBox(root, "CheckpointTrigger_" + idx, new Vector3(x, 1.6f, z), new Vector3(9f, 3.2f, 9f));
            var cp = trig.AddComponent<UltraCheckpoint>();
            cp.respawnPoint = new Vector3(x, 0.15f, z);
            cp.yaw = 0f;
            cp.label = "Чекпоинт " + (idx + 1) + "/" + total;
            cp.giveBandage = true;
            Kit.PointLight(root, new Vector3(x, 4.1f, z), cpColor, 1.15f, 15f, "CheckpointLight_" + idx);
        }

        private static GameObject BuildGate(Transform root, int idx, int total, float gateZ, float halfX, Material metalMat, Material redMat, Material signBgMat)
        {
            var gate = new GameObject("MineGate_" + (idx + 1));
            gate.transform.SetParent(root, false);
            gate.transform.position = new Vector3(0f, 0f, gateZ);
            gate.layer = Kit.MapLayer;
            var col = gate.AddComponent<BoxCollider>();
            col.size = new Vector3(halfX * 2f + 8f, 14f, 1.0f);
            col.center = new Vector3(0f, 7f, 0f);
            col.isTrigger = false;
            Kit.NoClimb(gate);

            float barrierW = halfX * 2f - 1.4f;
            float[] beamY = { 0.95f, 2.15f, 3.35f, 4.35f };
            for (int i = 0; i < beamY.Length; i++)
            {
                Kit.Box(gate.transform, "GateBeamDark", new Vector3(0f, beamY[i], gateZ), new Vector3(barrierW, 0.28f, 0.10f), metalMat, null, false);
                Kit.Box(gate.transform, "GateBeamRed", new Vector3(0f, beamY[i], gateZ - 0.07f), new Vector3(barrierW - 0.2f, 0.14f, 0.12f), redMat, null, false);
            }
            int posts = Mathf.Max(2, Mathf.CeilToInt((halfX * 2f) / 11f));
            for (int i = 0; i <= posts; i++)
            {
                float t = posts > 0 ? i / (float)posts : 0.5f;
                float px = Mathf.Lerp(-halfX + 2.2f, halfX - 2.2f, t);
                Kit.Box(gate.transform, "GatePost", new Vector3(px, 2.35f, gateZ + 0.04f), new Vector3(0.22f, 4.7f, 0.22f), metalMat, null, false);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                float sx = s * (halfX - 0.55f);
                Kit.Box(gate.transform, "GatePylon", new Vector3(sx, 3.0f, gateZ), new Vector3(0.68f, 6.0f, 0.68f), metalMat, null, false);
                Kit.Box(gate.transform, "GatePylonBeacon", new Vector3(sx, 6.22f, gateZ), new Vector3(0.86f, 0.34f, 0.86f), redMat, null, false);
                Kit.Box(gate.transform, "GateSignPost", new Vector3(s * 4.2f, 4.47f, gateZ + 0.02f), new Vector3(0.14f, 1.15f, 0.14f), metalMat, null, false);
            }
            Kit.Sign(gate.transform, "GateSign", new Vector3(0f, 5.4f, gateZ), 0f, 9.8f, 1.15f, signBgMat,
                "Сначала дойди до чекпоинта " + (idx + 1) + "/" + total, new Color(1f, 0.52f, 0.4f), 0.072f, 0.18f);
            Kit.PointLight(gate.transform, new Vector3(0f, 4.5f, gateZ - 0.9f), new Color(1f, 0.28f, 0.18f), 1.25f, 18f, "GateLight");
            return gate;
        }

        private static MineType PickMineType(System.Random rng)
        {
            // HE 34%, Cluster 16%, Incendiary 17%, Concussion 15%, Fragmentation 18%
            int roll = rng.Next(100);
            if (roll < 34) return MineType.HE;
            if (roll < 50) return MineType.Cluster;
            if (roll < 67) return MineType.Incendiary;
            if (roll < 82) return MineType.Concussion;
            return MineType.Fragmentation;
        }

        private static void MineStats(MineType type, out float damage, out float radius, out float knockback)
        {
            switch (type)
            {
                case MineType.Cluster:       damage = 0.22f; radius = 5.6f; knockback = 18f; break;
                case MineType.Incendiary:    damage = 0.18f; radius = 6.2f; knockback = 16f; break;
                case MineType.Concussion:    damage = 0.24f; radius = 7.5f; knockback = 34f; break;
                case MineType.Fragmentation: damage = 0.34f; radius = 8.2f; knockback = 24f; break;
                default:                     damage = 0.28f; radius = 7.0f; knockback = 20f; break; // HE
            }
        }

        private static void MinePalette(MineType type, out Material body, out Material top, out Material seam, out Material camo, out Material accent)
        {
            Color bc, tc, sc, cc, ac;
            switch (type)
            {
                case MineType.Cluster:
                    bc = new Color(0.25f, 0.34f, 0.16f); tc = new Color(0.31f, 0.40f, 0.19f);
                    sc = new Color(0.17f, 0.22f, 0.10f); cc = new Color(0.28f, 0.42f, 0.17f);
                    ac = new Color(0.36f, 0.32f, 0.16f); break;
                case MineType.Incendiary:
                    bc = new Color(0.30f, 0.33f, 0.15f); tc = new Color(0.36f, 0.38f, 0.17f);
                    sc = new Color(0.19f, 0.21f, 0.10f); cc = new Color(0.31f, 0.42f, 0.17f);
                    ac = new Color(0.42f, 0.29f, 0.13f); break;
                case MineType.Concussion:
                    bc = new Color(0.23f, 0.32f, 0.17f); tc = new Color(0.28f, 0.38f, 0.20f);
                    sc = new Color(0.15f, 0.20f, 0.11f); cc = new Color(0.27f, 0.41f, 0.18f);
                    ac = new Color(0.33f, 0.38f, 0.27f); break;
                case MineType.Fragmentation:
                    bc = new Color(0.25f, 0.35f, 0.15f); tc = new Color(0.31f, 0.41f, 0.18f);
                    sc = new Color(0.17f, 0.22f, 0.10f); cc = new Color(0.29f, 0.44f, 0.17f);
                    ac = new Color(0.35f, 0.37f, 0.25f); break;
                default: // HE
                    bc = new Color(0.24f, 0.36f, 0.15f); tc = new Color(0.30f, 0.42f, 0.18f);
                    sc = new Color(0.17f, 0.24f, 0.10f); cc = new Color(0.28f, 0.45f, 0.17f);
                    ac = new Color(0.37f, 0.42f, 0.18f); break;
            }
            string k = ((int)type).ToString();
            // Low-sheen, low-metal paint so mines do not glint through the tall grass.
            body = Kit.Lit("mine_body_" + k, bc, null, 0.04f, 0.02f, null, new Vector2(1f, 1f));
            top = Kit.Lit("mine_top_" + k, tc, null, 0.05f, 0.02f);
            seam = Kit.Lit("mine_seam_" + k, sc, null, 0.06f, 0.03f);
            camo = Kit.Lit("mine_camo_" + k, cc, null, 0.02f, 0f);
            accent = Kit.Lit("mine_accent_" + k, ac, null, 0.06f, 0.04f);
        }

        private static void AddMineCamo(Transform vt, float x, float z, int count, System.Random rng, Material camoMat)
        {
            for (int k = 0; k < count; k++)
            {
                float a = (k / (float)count) * Mathf.PI * 2f + (float)rng.NextDouble() * 0.8f;
                float rr = 0.60f + (float)rng.NextDouble() * 0.34f;
                float h = 0.24f + (float)rng.NextDouble() * 0.22f;
                float tilt = 20f + (float)rng.NextDouble() * 30f;
                float roll = (float)rng.NextDouble() * 20f - 10f;
                Quaternion q = Quaternion.Euler(tilt, a * Mathf.Rad2Deg, roll);
                Vector3 basePos = new Vector3(x + Mathf.Cos(a) * rr, 0.012f, z + Mathf.Sin(a) * rr);
                Vector3 bp = basePos + q * Vector3.up * (h * 0.5f);
                Kit.Box(vt, "MineCamo", bp, new Vector3(0.15f, h, 0.035f), camoMat, q, false);
            }
            // Short grass tufts hugging the mine body so its silhouette merges with the field.
            int tufts = 3 + rng.Next(2);
            for (int k = 0; k < tufts; k++)
            {
                float a = (k / (float)tufts) * Mathf.PI * 2f + (float)rng.NextDouble() * 1.1f;
                float rr = 0.42f + (float)rng.NextDouble() * 0.38f;
                float h = 0.36f + (float)rng.NextDouble() * 0.28f;
                float tilt = 8f + (float)rng.NextDouble() * 22f;
                Quaternion q = Quaternion.Euler(tilt, a * Mathf.Rad2Deg + 90f, 0f);
                Vector3 basePos = new Vector3(x + Mathf.Cos(a) * rr, 0.008f, z + Mathf.Sin(a) * rr);
                Vector3 bp = basePos + Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f) * (q * Vector3.up) * (h * 0.5f);
                Kit.Box(vt, "MineTuft", bp, new Vector3(0.075f, h, 0.03f), camoMat, q, false);
                Quaternion q2 = Quaternion.Euler(-tilt * 0.6f, a * Mathf.Rad2Deg + 170f, 6f);
                Kit.Box(vt, "MineTuftB", bp + new Vector3(0.04f, 0.02f, -0.03f), new Vector3(0.06f, h * 0.82f, 0.025f), camoMat, q2, false);
            }
        }

        private static void BuildMine(Transform root, int id, float x, float z, MineType type, System.Random rng)
        {
            float damage, blastRadius, knockback;
            MineStats(type, out damage, out blastRadius, out knockback);
            Material bodyMat, topMat, seamMat, camoMat, accentMat;
            MinePalette(type, out bodyMat, out topMat, out seamMat, out camoMat, out accentMat);

            var go = new GameObject("Mine_" + id);
            go.transform.SetParent(root, false);
            go.transform.position = new Vector3(x, 0.01f, z);
            go.layer = Kit.MapLayer;
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.56f, 0f);
            col.size = new Vector3(2.08f, 1.12f, 2.08f);
            var mine = go.AddComponent<UltraMine>();
            mine.netId = id;
            mine.mineType = type;
            mine.damage = damage;
            mine.blastRadius = blastRadius;
            mine.knockback = knockback;

            var vis = new GameObject("Visual");
            vis.transform.SetParent(go.transform, false);
            vis.transform.position = new Vector3(x, 0.012f, z);
            Transform vt = vis.transform;

            // All types share a low dark base and grass-blending palette, but have distinct silhouettes.
            switch (type)
            {
                case MineType.Cluster:
                {
                    Kit.Cylinder(vt, "MineDisc", new Vector3(x, 0.060f, z), 0.62f, 0.10f, bodyMat, null, false);
                    Kit.Cylinder(vt, "MineSeam", new Vector3(x, 0.035f, z), 0.65f, 0.025f, seamMat, null, false);
                    Kit.Cylinder(vt, "MineTop", new Vector3(x, 0.120f, z), 0.30f, 0.05f, topMat, null, false);
                    Kit.Cylinder(vt, "MineHub", new Vector3(x, 0.155f, z), 0.13f, 0.045f, seamMat, null, false);
                    for (int k = 0; k < 4; k++)
                    {
                        float a = k * Mathf.PI * 0.5f + (float)rng.NextDouble() * 0.35f;
                        float px = x + Mathf.Cos(a) * 0.50f, pz = z + Mathf.Sin(a) * 0.50f;
                        Kit.Cylinder(vt, "ClusterPod", new Vector3(px, 0.105f, pz), 0.165f, 0.20f, bodyMat, null, false);
                        Kit.Cylinder(vt, "ClusterBand", new Vector3(px, 0.130f, pz), 0.180f, 0.040f, accentMat, null, false);
                        Kit.Cylinder(vt, "ClusterCap", new Vector3(px, 0.215f, pz), 0.120f, 0.050f, topMat, null, false);
                    }
                    AddMineCamo(vt, x, z, 7, rng, camoMat);
                    break;
                }
                case MineType.Incendiary:
                {
                    Kit.Cylinder(vt, "IncTray", new Vector3(x, 0.045f, z), 0.76f, 0.07f, seamMat, null, false);
                    float[] cxs = { -0.29f, 0.30f };
                    float[] czs = { 0.05f, -0.04f };
                    for (int c = 0; c < 2; c++)
                    {
                        float px = x + cxs[c], pz = z + czs[c];
                        Kit.Cylinder(vt, "IncTank", new Vector3(px, 0.155f, pz), 0.29f, 0.26f, bodyMat, null, false);
                        Kit.Cylinder(vt, "IncBand", new Vector3(px, 0.155f, pz), 0.305f, 0.050f, accentMat, null, false);
                        Kit.Cylinder(vt, "IncCap", new Vector3(px, 0.300f, pz), 0.150f, 0.060f, topMat, null, false);
                        Kit.Cylinder(vt, "IncValve", new Vector3(px, 0.355f, pz), 0.060f, 0.060f, seamMat, null, false);
                    }
                    Kit.Box(vt, "IncManifold", new Vector3(x + 0.01f, 0.170f, z), new Vector3(0.32f, 0.08f, 0.15f), seamMat, null, false);
                    Kit.Box(vt, "IncPipe", new Vector3(x + 0.01f, 0.225f, z + 0.02f), new Vector3(0.10f, 0.11f, 0.10f), accentMat, null, false);
                    AddMineCamo(vt, x, z, 6, rng, camoMat);
                    break;
                }
                case MineType.Concussion:
                {
                    Kit.Cylinder(vt, "ConcDish", new Vector3(x, 0.060f, z), 0.86f, 0.08f, bodyMat, null, false);
                    Kit.Cylinder(vt, "ConcSeam", new Vector3(x, 0.035f, z), 0.84f, 0.025f, seamMat, null, false);
                    Kit.Cylinder(vt, "ConcRing", new Vector3(x, 0.105f, z), 0.70f, 0.050f, topMat, null, false);
                    Kit.Cylinder(vt, "ConcCore", new Vector3(x, 0.175f, z), 0.36f, 0.090f, topMat, null, false);
                    Kit.Sphere(vt, "ConcHub", new Vector3(x, 0.255f, z), 0.24f, accentMat, null, false);
                    for (int k = 0; k < 8; k++)
                    {
                        float a = k * Mathf.PI * 0.25f;
                        float px = x + Mathf.Cos(a) * 0.60f, pz = z + Mathf.Sin(a) * 0.60f;
                        Quaternion q = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);
                        Kit.Box(vt, "ConcVane", new Vector3(px, 0.190f, pz), new Vector3(0.22f, 0.075f, 0.12f), accentMat, q, false);
                        Kit.Box(vt, "ConcPeg", new Vector3(x + Mathf.Cos(a + 0.39f) * 0.51f, 0.180f, z + Mathf.Sin(a + 0.39f) * 0.51f),
                            new Vector3(0.09f, 0.15f, 0.09f), seamMat, null, false);
                    }
                    AddMineCamo(vt, x, z, 6, rng, camoMat);
                    break;
                }
                case MineType.Fragmentation:
                {
                    Kit.Cylinder(vt, "FragDisc", new Vector3(x, 0.065f, z), 0.80f, 0.11f, bodyMat, null, false);
                    Kit.Cylinder(vt, "FragSeam", new Vector3(x, 0.035f, z), 0.82f, 0.028f, seamMat, null, false);
                    Kit.Cylinder(vt, "FragCore", new Vector3(x, 0.160f, z), 0.44f, 0.220f, bodyMat, null, false);
                    Kit.Cylinder(vt, "FragTop", new Vector3(x, 0.285f, z), 0.34f, 0.050f, topMat, null, false);
                    Kit.Cylinder(vt, "FragHub", new Vector3(x, 0.330f, z), 0.14f, 0.060f, seamMat, null, false);
                    for (int k = 0; k < 8; k++)
                    {
                        float a = k * Mathf.PI * 0.25f + (float)rng.NextDouble() * 0.22f;
                        float rr = 0.58f + (float)rng.NextDouble() * 0.12f;
                        float h = 0.20f + (float)rng.NextDouble() * 0.10f;
                        float px = x + Mathf.Cos(a) * rr, pz = z + Mathf.Sin(a) * rr;
                        Material pm = (k % 2 == 0) ? accentMat : topMat;
                        Kit.Cylinder(vt, "FragPeg", new Vector3(px, 0.09f + h * 0.5f, pz), 0.075f, h, pm, null, false);
                    }
                    AddMineCamo(vt, x, z, 7, rng, camoMat);
                    break;
                }
                default: // HE
                {
                    Kit.Cylinder(vt, "MineDisc", new Vector3(x, 0.065f, z), 0.84f, 0.11f, bodyMat, null, false);
                    Kit.Cylinder(vt, "MineSeam", new Vector3(x, 0.035f, z), 0.86f, 0.028f, seamMat, null, false);
                    Kit.Cylinder(vt, "MineTop", new Vector3(x, 0.135f, z), 0.58f, 0.040f, topMat, null, false);
                    Kit.Cylinder(vt, "MineHub", new Vector3(x, 0.165f, z), 0.15f, 0.055f, seamMat, null, false);
                    Kit.Cylinder(vt, "MineRing", new Vector3(x, 0.160f, z), 0.38f, 0.028f, accentMat, null, false);
                    AddMineCamo(vt, x, z, 7, rng, camoMat);
                    break;
                }
            }
            mine.visual = vis;
        }

        public static StageResult Build(Transform root, RunPlan plan, int stageIndex, int seed)
        {
            var rng = new System.Random(seed + 313);
            var env = StageEnv.Day("#3a86dc", "#8cc6f5", "#d9eccf", new Color(0.60f, 0.64f, 0.58f), 1.35f);
            env.fogStart = 120f; env.fogEnd = 900f;
            env.timeOfDay = 12f;
            var res = new StageResult { env = env };

            // ---------- dimensions: iteration 7 = 3x base field length, scaled further with co-op player count ----------
            // Use the player count captured in the host-synced plan (late joiners rebuild the same field size).
            int players = 1;
            if (plan != null) players = Mathf.Clamp(plan.Players, 1, 20);
            else
            {
                try
                {
                    if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
                        players = Mathf.Clamp((int)PhotonNetwork.CurrentRoom.PlayerCount, 1, 20);
                }
                catch { players = 1; }
            }
            // co-op scaling: +22% per extra player up to 5 players, +6% per extra player for 6..20
            // (bounded so 20-player lobbies stay performant: 20p -> 2.78x base field).
            float scale = 1f + 0.22f * Mathf.Min(players - 1, 4) + 0.06f * Mathf.Max(0, players - 5);
            float halfX = BaseHalfX * scale;
            float zMin = BaseZMin;
            float len = BaseLen * scale;
            float zMax = zMin + len;
            float finZ = zMax - FinMargin;
            float cz = (zMin + zMax) * 0.5f;

            // ---------- checkpoints & gates layout (6 checkpoints spread over the 3x field, alternating sides) ----------
            float[] cpFrac = { 0.08f, 0.17f, 0.26f, 0.35f, 0.44f, 0.53f, 0.62f, 0.71f, 0.80f, 0.90f };
            float cpFirstSide = rng.Next(2) == 0 ? -1f : 1f;
            float cpSpread = Mathf.Min(10f, halfX * 0.08f);
            var cpPos = new Vector3[CheckpointCount];
            var gateZ = new float[CheckpointCount];
            for (int i = 0; i < CheckpointCount; i++)
            {
                float side = (i % 2 == 0) ? cpFirstSide : -cpFirstSide;
                float cpZ = Mathf.Lerp(0f, finZ, cpFrac[i]);
                float cpX = side * (halfX * 0.48f + (float)rng.NextDouble() * cpSpread);
                cpPos[i] = new Vector3(cpX, 0f, cpZ);
                gateZ[i] = cpZ + 12f;
            }

            // ---------- field supplies (positions decided up-front so mines/grass avoid them) ----------
            int supplyTarget = Mathf.Min(360, 40 * Mathf.Max(1, players) + rng.Next(0, 6));
            var supplies = new List<SupplySpec>();
            int supplyTries = 0;
            while (supplies.Count < supplyTarget && supplyTries < supplyTarget * 90)
            {
                supplyTries++;
                float px = -halfX + 12f + (float)rng.NextDouble() * (halfX * 2f - 24f);
                float pz = 22f + (float)rng.NextDouble() * Mathf.Max(1f, finZ - 18f - 22f);
                bool ok = true;
                for (int i = 0; i < cpPos.Length; i++)
                {
                    float dx = px - cpPos[i].x, dz = pz - cpPos[i].z;
                    if (dx * dx + dz * dz < 14f * 14f) { ok = false; break; }
                }
                if (ok)
                    for (int i = 0; i < gateZ.Length; i++)
                        if (Mathf.Abs(pz - gateZ[i]) < 9f) { ok = false; break; }
                if (ok)
                    for (int i = 0; i < supplies.Count; i++)
                    {
                        float dx = px - supplies[i].pos.x, dz = pz - supplies[i].pos.z;
                        if (dx * dx + dz * dz < 10f * 10f) { ok = false; break; }
                    }
                if (!ok) continue;
                int roll = rng.Next(100);
                int kind = roll < 3 ? 0 : (roll < 52 ? 1 : 2); // 3% rescue, 49% food, 48% bandage
                supplies.Add(new SupplySpec { pos = new Vector3(px, 0f, pz), kind = kind });
            }

            // ---------- ground (covers field + outside trees/rocks) ----------
            float groundW = halfX * 2f + 40f;
            float groundLen = len + 40f;
            var grassMat = Kit.Lit("mine_grass", Color.white, Kit.TexGrassProc(), 0.05f, 0f, null, new Vector2(groundW / 4.5f, groundLen / 4.5f));
            Kit.Box(root, "Ground", new Vector3(0f, -0.5f, cz), new Vector3(groundW, 1f, groundLen), grassMat);

            // ---------- border fences (bright red, non-climbable) + invisible anti-climb walls ----------
            var fenceMat = Kit.Solid("mine_fence_red", "#b0261c", 0.22f);
            var fenceDark = Kit.Solid("mine_fence_dark", "#701610", 0.22f);
            var fenceGlow = Kit.Emissive("mine_fence_red_glow", new Color(0.92f, 0.12f, 0.08f), 0.9f);
            var invisibleMat = Kit.Unlit("mine_invisible", new Color(0f, 0f, 0f, 0f), 0f);
            float postStep = 4f * Mathf.Max(1f, scale * 0.8f);
            float[] bx = { -halfX, halfX };
            foreach (float x in bx)
            {
                Kit.Box(root, "FenceRailTop", new Vector3(x, 1.55f, cz), new Vector3(0.16f, 0.16f, len), fenceMat, null, false);
                Kit.Box(root, "FenceRailMid", new Vector3(x, 0.85f, cz), new Vector3(0.14f, 0.14f, len), fenceMat, null, false);
                Kit.Box(root, "FenceRailGlow", new Vector3(x - Mathf.Sign(x) * 0.09f, 1.55f, cz), new Vector3(0.04f, 0.10f, len), fenceGlow, null, false);
                var wall = Kit.Box(root, "SideWall", new Vector3(x, 5f, cz), new Vector3(0.6f, 10f, len), invisibleMat, null, true);
                var wmr = wall.GetComponent<MeshRenderer>();
                if (wmr != null) wmr.enabled = false;
                Kit.NoClimb(wall);
                for (float z = zMin; z <= zMax + 0.1f; z += postStep)
                    Kit.Box(root, "FencePost", new Vector3(x, 1.2f, z), new Vector3(0.22f, 2.4f, 0.22f), fenceDark, null, false);
            }
            float[] bz = { zMin, zMax };
            foreach (float z in bz)
            {
                float inz = z < (zMin + zMax) * 0.5f ? 1f : -1f;
                Kit.Box(root, "FenceRailTopZ", new Vector3(0f, 1.55f, z), new Vector3(halfX * 2f, 0.16f, 0.16f), fenceMat, null, false);
                Kit.Box(root, "FenceRailMidZ", new Vector3(0f, 0.85f, z), new Vector3(halfX * 2f, 0.16f, 0.16f), fenceMat, null, false);
                Kit.Box(root, "FenceRailGlowZ", new Vector3(0f, 1.55f, z + inz * 0.09f), new Vector3(halfX * 2f, 0.10f, 0.04f), fenceGlow, null, false);
                var wall = Kit.Box(root, "EndWall", new Vector3(0f, 5f, z), new Vector3(halfX * 2f, 10f, 0.6f), invisibleMat, null, true);
                var wmr = wall.GetComponent<MeshRenderer>();
                if (wmr != null) wmr.enabled = false;
                Kit.NoClimb(wall);
                for (float x = -halfX; x <= halfX + 0.1f; x += postStep)
                    Kit.Box(root, "FencePostZ", new Vector3(x, 1.2f, z), new Vector3(0.22f, 2.4f, 0.22f), fenceDark, null, false);
            }

            // ---------- grass field (restored dense tall grass; chunked custom mesh) ----------
            var grassMatA = BladeMat("mine_grass_a", new Color(0.30f, 0.47f, 0.17f));
            var grassMatB = BladeMat("mine_grass_b", new Color(0.44f, 0.58f, 0.24f));
            float grassStep = Mathf.Max(0.38f, BaseGrassSpacing * Mathf.Pow(scale, 0.85f));
            float chunkSize = BaseChunkSize * scale;
            var chunks = new Dictionary<long, GrassChunk>();
            float gxMax = halfX - 1.2f;
            float gzMin = zMin + 1.2f, gzMax = zMax - 1.2f;
            for (float gx = -gxMax; gx <= gxMax; gx += grassStep)
            {
                for (float gz = gzMin; gz <= gzMax; gz += grassStep)
                {
                    float jx = gx + ((float)rng.NextDouble() - 0.5f) * grassStep * 1.15f;
                    float jz = gz + ((float)rng.NextDouble() - 0.5f) * grassStep * 1.15f;
                    if (Mathf.Abs(jx) > gxMax || jz < gzMin || jz > gzMax) continue;
                    if (rng.NextDouble() < 0.08) continue;
                    if (GrassExcluded(jx, jz, finZ, cpPos, gateZ, supplies)) continue;
                    int cix = Mathf.FloorToInt(jx / chunkSize);
                    int ciz = Mathf.FloorToInt(jz / chunkSize);
                    long ck = ((long)(cix + 512) << 32) | (uint)(ciz + 512);
                    GrassChunk chunk;
                    if (!chunks.TryGetValue(ck, out chunk)) { chunk = new GrassChunk(); chunks[ck] = chunk; }
                    float h = 0.92f + (float)rng.NextDouble() * 0.54f;
                    float w = 0.24f + (float)rng.NextDouble() * 0.18f;
                    float yaw = (float)rng.NextDouble() * Mathf.PI;
                    float leanX = ((float)rng.NextDouble() - 0.5f) * 0.34f;
                    float leanZ = ((float)rng.NextDouble() - 0.5f) * 0.34f;
                    AddTuft(chunk, rng.NextDouble() < 0.42, jx, jz, h, w, yaw, leanX, leanZ);
                }
            }
            int chunkIdx = 0;
            foreach (var kv in chunks)
            {
                BuildGrassMesh(root, "Grass_" + (chunkIdx++), kv.Value, grassMatA, grassMatB);
            }

            // ---------- dug-in earth cover mounds (dark grass tone, blends into the tall grass) ----------
            var coverMat = Kit.Lit("mine_cover", new Color(0.42f, 0.55f, 0.26f), Kit.TexGrassProc(), 0.04f, 0f, null, new Vector2(2.4f, 2.4f));
            var covers = new List<Vector3>();
            int coverTarget = Mathf.Min(300, Mathf.RoundToInt((72f + players * 15f + rng.Next(0, 8)) * scale));
            int coverTries = 0;
            while (covers.Count < coverTarget && coverTries < coverTarget * 80)
            {
                coverTries++;
                float px = -halfX + 16f + (float)rng.NextDouble() * (halfX * 2f - 32f);
                float pz = 20f + (float)rng.NextDouble() * Mathf.Max(1f, finZ - 34f - 20f);
                bool ok = true;
                for (int i = 0; i < cpPos.Length; i++)
                {
                    float dx = px - cpPos[i].x, dz = pz - cpPos[i].z;
                    if (dx * dx + dz * dz < 15f * 15f) { ok = false; break; }
                }
                if (ok)
                    for (int i = 0; i < gateZ.Length; i++)
                        if (Mathf.Abs(pz - gateZ[i]) < 7f) { ok = false; break; }
                if (ok)
                    for (int i = 0; i < supplies.Count; i++)
                    {
                        float dx = px - supplies[i].pos.x, dz = pz - supplies[i].pos.z;
                        if (dx * dx + dz * dz < 7f * 7f) { ok = false; break; }
                    }
                if (ok)
                    for (int i = 0; i < covers.Count; i++)
                    {
                        float dx = px - covers[i].x, dz = pz - covers[i].z;
                        if (dx * dx + dz * dz < 10f * 10f) { ok = false; break; }
                    }
                if (!ok) continue;
                Vector3 cpos = new Vector3(px, 0f, pz);
                covers.Add(cpos);
                Quaternion cq = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                float moundW = 3.0f + (float)rng.NextDouble() * 1.1f;
                float moundH = 0.85f * 0.72f;
                float moundD = 2.1f + (float)rng.NextDouble() * 0.5f;
                Kit.Ellipsoid(root, "CoverMoundA", new Vector3(px, 0.05f, pz), new Vector3(moundW, moundH, moundD), coverMat, cq, true);
                Vector3 off = cq * new Vector3(1.0f, 0f, 0.3f);
                Kit.Ellipsoid(root, "CoverMoundB", new Vector3(px + off.x, 0.02f, pz + off.z), new Vector3(1.7f, 0.55f, 1.5f), coverMat, cq, true);
                if (rng.NextDouble() < 0.6)
                {
                    Vector3 off2 = cq * new Vector3(-1.2f, 0f, -0.35f);
                    Kit.Ellipsoid(root, "CoverRock", new Vector3(px + off2.x, 0.16f, pz + off2.z), new Vector3(0.9f, 0.5f, 0.75f), Kit.Lit("mine_rock", new Color(0.48f, 0.50f, 0.44f), null, 0.15f, 0.05f), cq, true);
                }
            }

            // ---------- mines (5 seeded types, low-profile silhouettes hidden in tall grass) ----------
            // Placement is rejection-sampled with a density ramp: sparse near the start, up to 3x denser near the finish.
            int mineTarget = Mathf.Min(2400, Mathf.RoundToInt((1350f + players * 240f) * scale));
            int mineCount = 0, mineTries = 0;
            int[] mineTypeCounts = new int[5];
            int[] bandMines = new int[3];
            float mineSpanLo = 16f, mineSpanHi = finZ - 16f;
            float mineSpanLen = Mathf.Max(1f, mineSpanHi - mineSpanLo);
            var minePositions = new List<Vector3>();
            while (mineCount < mineTarget && mineTries < mineTarget * 160)
            {
                mineTries++;
                float px = -halfX + 8f + (float)rng.NextDouble() * (halfX * 2f - 16f);
                float pz = mineSpanLo + (float)rng.NextDouble() * mineSpanLen;
                float prog = Mathf.Clamp01((pz - mineSpanLo) / mineSpanLen);
                // density ramp 0.55x .. 1.65x (3x ratio between start and finish)
                float dens = Mathf.Lerp(0.55f, 1.65f, prog);
                if ((float)rng.NextDouble() > dens / 1.65f) continue;
                if (MineExcluded(px, pz, halfX, cpPos, gateZ, finZ, supplies)) continue;
                bool ok = true;
                float minDist = Mathf.Lerp(4.2f, 2.8f, prog);
                float md2 = minDist * minDist;
                for (int i = 0; i < minePositions.Count; i++)
                {
                    float dx = px - minePositions[i].x, dz = pz - minePositions[i].z;
                    if (dx * dx + dz * dz < md2) { ok = false; break; }
                }
                if (ok)
                    for (int i = 0; i < covers.Count; i++)
                    {
                        float dx = px - covers[i].x, dz = pz - covers[i].z;
                        if (dx * dx + dz * dz < 4.2f * 4.2f) { ok = false; break; }
                    }
                if (!ok) continue;
                mineCount++;
                minePositions.Add(new Vector3(px, 0f, pz));
                int band = Mathf.Clamp(Mathf.FloorToInt(prog * 3f), 0, 2);
                bandMines[band]++;
                // First five mines guarantee all five types appear, then seeded weighted rolls.
                MineType mtype = mineCount <= 5 ? (MineType)(mineCount - 1) : PickMineType(rng);
                mineTypeCounts[(int)mtype]++;
                BuildMine(root, mineCount, px, pz, mtype, rng);
            }

            // ---------- checkpoints 1..6 (each grants one vanilla bandage on the ground per player) ----------
            var cpPoleMat = Kit.Lit("mine_cp_pole", new Color(0.62f, 0.64f, 0.66f), Kit.TexMetalPlate(), 0.35f, 0.55f, null, new Vector2(1f, 1f));
            var cpPadMat = Kit.Lit("mine_cp_pad", Color.white, Kit.TexChecker(StageEnv.Hex("#3fbf6f"), StageEnv.Hex("#e6f5ea"), 8), 0.1f, 0f, null, new Vector2(2f, 2f));
            for (int i = 0; i < CheckpointCount; i++)
                BuildCheckpoint(root, i, CheckpointCount, cpPos[i], cpPoleMat, cpPadMat);

            // ---------- checkpoint gates (closed until the matching checkpoint is reached) ----------
            var gateMetal = Kit.Lit("mine_gate_metal", new Color(0.42f, 0.44f, 0.46f), Kit.TexMetalPlate(), 0.3f, 0.55f, null, new Vector2(2f, 2f));
            var gateRed = Kit.Emissive("mine_gate_red", new Color(1f, 0.2f, 0.12f), 2.2f);
            var gateSignBg = Kit.Solid("mine_gate_signbg", "#2a0b08", 0.2f);
            var gates = new GameObject[CheckpointCount];
            var gatePoints = new Vector3[CheckpointCount];
            for (int i = 0; i < CheckpointCount; i++)
            {
                gates[i] = BuildGate(root, i, CheckpointCount, gateZ[i], halfX, gateMetal, gateRed, gateSignBg);
                gatePoints[i] = new Vector3(0f, 0.1f, gateZ[i]);
            }

            // ---------- supply caches: tarp pad + tall colored flag + vanilla item spawned on top ----------
            var tarpMat = Kit.Lit("mine_cache_tarp", new Color(0.42f, 0.38f, 0.26f), Kit.TexCrateWood(), 0.2f, 0f, null, new Vector2(1f, 1f));
            Material[] flagMats =
            {
                Kit.Emissive("mine_rescue_flag", new Color(1f, 0.55f, 0.12f), 2.0f),
                Kit.Emissive("mine_food_flag", new Color(0.35f, 1f, 0.45f), 2.0f),
                Kit.Emissive("mine_bandage_flag", new Color(1f, 0.32f, 0.32f), 2.0f)
            };
            for (int i = 0; i < supplies.Count; i++)
            {
                var sp = supplies[i];
                Vector3 basePos = sp.pos;
                Color fcol = supplies[i].kind == 0 ? new Color(1f, 0.6f, 0.18f) : (supplies[i].kind == 1 ? new Color(0.4f, 1f, 0.5f) : new Color(1f, 0.4f, 0.4f));
                Kit.Box(root, "SupplyPad_" + i, basePos + Vector3.up * 0.025f, new Vector3(1.9f, 0.05f, 1.9f), tarpMat, null, false);
                Kit.Box(root, "SupplyCrate_" + i, basePos + Vector3.up * 0.26f, new Vector3(0.72f, 0.42f, 0.55f), Kit.Lit("mine_cache_box", new Color(0.52f, 0.38f, 0.22f), Kit.TexCrateWood(), 0.15f, 0f, null, new Vector2(1f, 1f)), Quaternion.Euler(0f, (float)rng.NextDouble() * 60f, 0f), false);
                Kit.Cylinder(root, "SupplyPole_" + i, basePos + new Vector3(0.78f, 1.45f, 0.78f), 0.045f, 2.9f, cpPoleMat, null, false);
                Kit.Sphere(root, "SupplyBeacon_" + i, basePos + new Vector3(0.78f, 2.95f, 0.78f), 0.26f, flagMats[sp.kind], null, false);
                Kit.Box(root, "SupplyFlag_" + i, basePos + new Vector3(0.78f + 0.38f, 2.55f, 0.78f), new Vector3(0.76f, 0.48f, 0.04f), flagMats[sp.kind], null, false);
                UltraVfx.Ambient(root, "SupplyMotes_" + i, basePos + Vector3.up * 1.1f, new Vector3(3.2f, 1.8f, 3.2f), fcol, 7);
            }

            // ---------- outer decorations: trees & rocks beyond the fence ----------
            var trunkMat = Kit.Lit("mine_trunk", new Color(0.32f, 0.22f, 0.13f), null, 0.08f, 0.05f);
            var leafMatA = Kit.Lit("mine_leaf_a", new Color(0.16f, 0.36f, 0.14f), null, 0.03f, 0f);
            var leafMatB = Kit.Lit("mine_leaf_b", new Color(0.22f, 0.44f, 0.18f), null, 0.03f, 0f);
            var rockMat = Kit.Lit("mine_rock_big", new Color(0.42f, 0.43f, 0.38f), null, 0.14f, 0.04f);
            float ringX = halfX + 4f;
            float ringZmin = zMin - 3f, ringZmax = zMax + 3f;
            for (float z = zMin - 3f; z <= zMax + 3f; z += 15f)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    float tx = s * (ringX + (float)rng.NextDouble() * 11f);
                    float tz = z + ((float)rng.NextDouble() - 0.5f) * 6f;
                    float th = 2.2f + (float)rng.NextDouble() * 1.4f;
                    Kit.Cylinder(root, "TreeTrunk", new Vector3(tx, th * 0.5f, tz), 0.22f, th, trunkMat, null, false);
                    Material lm = rng.Next(2) == 0 ? leafMatA : leafMatB;
                    float r = 1.55f + (float)rng.NextDouble() * 0.8f;
                    Kit.Ellipsoid(root, "TreeLeafA", new Vector3(tx, th + r * 0.35f, tz), new Vector3(r * 2f, r * 1.7f, r * 2f), lm, null, false);
                    Kit.Ellipsoid(root, "TreeLeafB", new Vector3(tx + (float)rng.NextDouble() * 0.8f - 0.4f, th + r * 0.9f, tz + (float)rng.NextDouble() * 0.8f - 0.4f), new Vector3(r * 1.5f, r * 1.3f, r * 1.5f), lm, null, false);
                    if (rng.NextDouble() < 0.55)
                        Kit.Ellipsoid(root, "ForestRock", new Vector3(tx - s * (1.8f + (float)rng.NextDouble() * 2f), 0.35f, tz + (float)rng.NextDouble() * 2f - 1f), new Vector3(1.3f, 0.9f, 1.1f) * (0.7f + (float)rng.NextDouble() * 0.5f), rockMat, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), true);
                }
            }
            for (float x = -halfX - 2f; x <= halfX + 2f; x += 16f)
            {
                for (int e = -1; e <= 1; e += 2)
                {
                    float tz = (e < 0 ? ringZmin : ringZmax) + e * (3f + (float)rng.NextDouble() * 9f);
                    float tx = x + ((float)rng.NextDouble() - 0.5f) * 6f;
                    float th = 2.2f + (float)rng.NextDouble() * 1.2f;
                    Kit.Cylinder(root, "TreeTrunk", new Vector3(tx, th * 0.5f, tz), 0.2f, th, trunkMat, null, false);
                    Material lm = rng.Next(2) == 0 ? leafMatA : leafMatB;
                    float r = 1.5f + (float)rng.NextDouble() * 0.7f;
                    Kit.Ellipsoid(root, "TreeLeafA", new Vector3(tx, th + r * 0.35f, tz), new Vector3(r * 2f, r * 1.6f, r * 2f), lm, null, false);
                }
            }

            // ---------- start pad + double-sided rules board ----------
            var padMat = Kit.Lit("mine_startpad", Color.white, Kit.TexChecker(StageEnv.Hex("#d9b23a"), StageEnv.Hex("#2b3a1c"), 8), 0.2f, 0f, null, new Vector2(2f, 2f));
            Kit.Box(root, "StartPad", new Vector3(0f, 0.025f, 1.5f), new Vector3(7.5f, 0.05f, 8.5f), padMat, null, false);
            float boardZ = 7.2f;
            Kit.Box(root, "StartBoardBg", new Vector3(0f, 3.25f, boardZ), new Vector3(11.6f, 3.6f, 0.18f), signBgMatMine(), null, false);
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(root, "StartBoardPost", new Vector3(s * 5.0f, 1.5f, boardZ + 0.12f), new Vector3(0.22f, 3.0f, 0.22f), fenceDark, null, false);
            string startRules =
                "МИННОЕ ПОЛЕ · 3× ДЛИННЕЕ\n" +
                "Не наступай на мины! Брошенные предметы тоже подрывают мину.\n" +
                "Красный забор неприступен. Чем дальше — тем гуще мины.\n" +
                "Чекпоинтов 10: каждый даёт бинт на земле и открывает ворота.\n" +
                "Припасы лежат на земле у флажков: крюк, еда, бинты.\n" +
                "Дойди до финиша и зажги костёр!";
            Kit.Text(root, "StartBoardFront", startRules, new Vector3(0f, 3.25f, boardZ - 0.095f), Quaternion.identity, 0.040f, new Color(1f, 0.94f, 0.72f), 64);
            Kit.Text(root, "StartBoardBack", startRules, new Vector3(0f, 3.25f, boardZ + 0.095f), Quaternion.Euler(0f, 180f, 0f), 0.040f, new Color(1f, 0.94f, 0.72f), 64);
            Kit.PointLight(root, new Vector3(0f, 4.4f, 3f), new Color(1f, 0.9f, 0.7f), 1.1f, 16f, "StartLightMine");

            // ---------- finish: pad, campfire, arch with correctly oriented double-sided text ----------
            var finPadMat = Kit.Lit("mine_finpad", Color.white, Kit.TexChecker(StageEnv.Hex("#d9b23a"), StageEnv.Hex("#3a3427"), 8), 0.15f, 0f, null, new Vector2(3f, 3f));
            Kit.Box(root, "FinishPad", new Vector3(0f, 0.03f, finZ), new Vector3(11f, 0.06f, 11f), finPadMat, null, false);
            float archZ = finZ + 3.0f;
            Kit.Box(root, "FinishArchL", new Vector3(-4.6f, 2.1f, archZ), new Vector3(0.42f, 4.2f, 0.42f), fenceDark, null, true);
            Kit.Box(root, "FinishArchR", new Vector3(4.6f, 2.1f, archZ), new Vector3(0.42f, 4.2f, 0.42f), fenceDark, null, true);
            Kit.Box(root, "FinishArchTop", new Vector3(0f, 4.35f, archZ), new Vector3(10.2f, 0.82f, 0.36f), Kit.Emissive("mine_finishbar", new Color(1f, 0.76f, 0.22f), 1.5f), null, false);
            // Approach from lower Z: near face uses yaw 0 (identity); far face yaw 180 (was mirrored before).
            Kit.Text(root, "FinishTextFront", "ФИНИШ · ЗАЖГИ КОСТЁР", new Vector3(0f, 4.35f, archZ - 0.20f), Quaternion.identity, 0.052f, new Color(0.13f, 0.07f, 0.02f), 64);
            Kit.Text(root, "FinishTextBack", "ФИНИШ · ЗАЖГИ КОСТЁР", new Vector3(0f, 4.35f, archZ + 0.20f), Quaternion.Euler(0f, 180f, 0f), 0.052f, new Color(0.13f, 0.07f, 0.02f), 64);
            Kit.PointLight(root, new Vector3(0f, 3.6f, finZ), new Color(1f, 0.82f, 0.55f), 1.6f, 22f, "FinishLightMine");

            // ambient pollen near key spots
            UltraVfx.Ambient(root, "FxMineStart", new Vector3(0f, 1.8f, 2f), new Vector3(10f, 3.2f, 10f), new Color(1f, 0.9f, 0.55f), 16);
            for (int i = 0; i < CheckpointCount; i++)
            {
                Color cc = CheckpointColors[i % CheckpointColors.Length];
                UltraVfx.Ambient(root, "FxMineCp" + (i + 1), new Vector3(cpPos[i].x, 2.0f, cpPos[i].z), new Vector3(8f, 3.5f, 8f), cc, 14);
            }
            UltraVfx.Ambient(root, "FxMineFinish", new Vector3(0f, 2.2f, finZ), new Vector3(10f, 3.5f, 10f), new Color(1f, 0.82f, 0.5f), 18);

            // ---------- spawn the field supplies (host/offline only; vanilla item pickups) ----------
            int suppliesSpawned = 0;
            for (int i = 0; i < supplies.Count; i++)
            {
                var sp = supplies[i];
                LootKind lk = sp.kind == 0 ? LootKind.Rescue : (sp.kind == 1 ? LootKind.Food : LootKind.Bandage);
                Vector3 spawnPos = sp.pos + Vector3.up * 0.42f;
                var go = LootSpawner.Spawn(lk, rng, spawnPos, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                if (go != null) suppliesSpawned++;
            }

            // ---------- runtime: gates open when their checkpoint is reached (synced) ----------
            var rtGo = new GameObject("MinefieldRuntime");
            rtGo.transform.SetParent(root, false);
            var rt = rtGo.AddComponent<MinefieldRuntime>();
            rt.gates = gates;
            rt.checkpointPositions = cpPos;
            rt.gatePoints = gatePoints;
            rt.checkpointMatchRadius = 10f;

            Vector3 spawnPoint = new Vector3(0f, 0.15f, 0f);
            res.spawnPoint = spawnPoint;
            res.spawnYaw = 0f;
            res.checkpointPoint = spawnPoint;
            res.checkpointYaw = 0f;
            res.campfirePoint = new Vector3(0f, 0.04f, finZ);
            res.runtime = rt;
            var cpLog = new System.Text.StringBuilder();
            for (int i = 0; i < CheckpointCount; i++)
                cpLog.Append($"{(i > 0 ? " " : "")}cp{i + 1}=({cpPos[i].x:F0},{cpPos[i].z:F0}) gateZ={gateZ[i]:F0}");
            Plugin.Log.LogInfo($"[Minefield] players={players} scale={scale:F2} field={halfX * 2f:F0}x{len:F0}m checkpoints={CheckpointCount} [{cpLog}] finZ={finZ:F0} mines={mineCount}/{mineTarget} densityByThird=({bandMines[0]},{bandMines[1]},{bandMines[2]}) covers={covers.Count} supplies={supplies.Count}/{suppliesSpawned} grassChunks={chunks.Count} grassStep={grassStep:F2} fence=red/anticlimb seed={seed}");
            Plugin.Log.LogInfo($"[Minefield] mine types HE={mineTypeCounts[0]} cluster={mineTypeCounts[1]} incendiary={mineTypeCounts[2]} concussion={mineTypeCounts[3]} fragmentation={mineTypeCounts[4]}");
            return res;
        }

        private static Material _signBgMine;
        private static Material signBgMatMine()
        {
            if (_signBgMine == null) _signBgMine = Kit.Solid("mine_board_bg", "#1c2a12", 0.2f);
            return _signBgMine;
        }
    }
}

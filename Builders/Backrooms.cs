using System.Collections.Generic;
using UnityEngine;

namespace UltraGen
{
    /// <summary>Runtime for the Backrooms stage: keeps the entity out of the spawn safe ring, drives fluorescent flicker and synchronized blackouts.</summary>
    public class BackroomsRuntime : UltraStageRuntime
    {
        public BackroomsMonster monster;
        public StageEnv env;
        public Vector3 spawnPoint;
        public Vector3 exitPoint;
        public float spawnSafeRadius = 9f;
        public int blackoutSeed;
        // Maze cell graph for the monster's pathfinding (set by the builder before OnStageStart).
        public int navW = 17, navH = 17;
        public float navCell = 7f, navOriginX = -56f, navOriginZ = -56f;
        public bool[] navE;
        public bool[] navN;
        public Renderer[] flickerPanels = new Renderer[0];
        public Light[] flickerLights = new Light[0];
        public float[] flickerBase = new float[0];
        public float[] flickerPhase = new float[0];
        public Material[] flickerOn = new Material[0];
        public Material[] flickerOff = new Material[0];
        public byte[] flickerMode = new byte[0];
        // Every ceiling panel / hall lamp strip / hall neon strip, including cells without a point light.
        public Renderer[] roomPanels = new Renderer[0];
        public Material[] roomOn = new Material[0];
        public Material roomOffMat;

        private bool[] _off;
        private bool _roomOff;
        private float _t;
        private Color _baseAmbient = Color.white;
        private bool _hasBaseAmbient;
        private System.Random _blackoutRng;
        private float _nextBlackoutAt;
        private AudioSource _buzzAudio;
        private bool _warningActive;
        private float _warnUntil;
        private bool _blackoutActive;
        private float _blackoutEndAt;
        private float _pendingDuration;
        private bool _blackoutLogged;
        private bool _ended;

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            _ended = false;
            _t = 0f;
            if (env != null)
            {
                _baseAmbient = env.ambient;
                _hasBaseAmbient = true;
            }
            int n = flickerLights != null ? flickerLights.Length : 0;
            _off = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (flickerBase != null && i < flickerBase.Length && flickerLights[i] != null)
                    flickerLights[i].intensity = flickerBase[i];
                if (flickerPanels != null && i < flickerPanels.Length && flickerPanels[i] != null &&
                    flickerOn != null && i < flickerOn.Length && flickerOn[i] != null)
                    flickerPanels[i].sharedMaterial = flickerOn[i];
            }
            _roomOff = false;
            RestoreRoomPanels();
            _warningActive = false;
            _warnUntil = 0f;
            _blackoutActive = false;
            _blackoutEndAt = 0f;
            _pendingDuration = 0f;
            _blackoutLogged = false;
            if (monster != null)
            {
                monster.ConfigureNav(navW, navH, navCell, navOriginX, navOriginZ, navE, navN);
                monster.blackoutActive = false;
            }
            _blackoutRng = new System.Random(unchecked(blackoutSeed ^ 0x424B4F4F));
            // First blackout 9-18 s into the stage; later ones every 15-29 s.
            _nextBlackoutAt = Time.time + 9f + (float)_blackoutRng.NextDouble() * 9f;
            if (_buzzAudio == null) _buzzAudio = AssetLib.CreateLoop(gameObject, "sfx_fluorescent_buzz.wav", 0.14f);
            if (_buzzAudio != null && !_buzzAudio.isPlaying) _buzzAudio.Play();
        }

        public override void OnStageEnd()
        {
            base.OnStageEnd();
            _ended = true;
            if (_buzzAudio != null) { try { _buzzAudio.Stop(); } catch { } }
            ShutdownBlackout();
            if (env != null && _hasBaseAmbient) env.ambient = _baseAmbient;
        }

        private void OnDestroy()
        {
            ShutdownBlackout();
            if (env != null && _hasBaseAmbient) env.ambient = _baseAmbient;
        }

        private void ShutdownBlackout()
        {
            _warningActive = false;
            _blackoutActive = false;
            _blackoutEndAt = 0f;
            if (monster != null) monster.blackoutActive = false;
            _roomOff = false;
            RestoreRoomPanels();
            int lp = flickerPanels != null ? flickerPanels.Length : 0;
            for (int i = 0; i < lp; i++)
            {
                if (flickerPanels[i] != null && flickerOn != null && i < flickerOn.Length && flickerOn[i] != null)
                    flickerPanels[i].sharedMaterial = flickerOn[i];
            }
            int ln = flickerLights != null ? flickerLights.Length : 0;
            for (int i = 0; i < ln; i++)
            {
                if (flickerLights[i] != null && flickerBase != null && i < flickerBase.Length)
                    flickerLights[i].intensity = flickerBase[i];
            }
            if (_off != null)
                for (int i = 0; i < _off.Length; i++) _off[i] = false;
        }

        private void RestoreRoomPanels()
        {
            int n = roomPanels != null ? roomPanels.Length : 0;
            for (int j = 0; j < n; j++)
            {
                if (roomPanels[j] != null && roomOn != null && j < roomOn.Length && roomOn[j] != null)
                    roomPanels[j].sharedMaterial = roomOn[j];
            }
        }

        /// <summary>Network event 12: a=2 warning, a=1 blackout start (b = duration ms), a=0 blackout end.</summary>
        public override void OnNetEvent(byte type, int a, int b)
        {
            if (type == 21)
            {
                if (monster != null) monster.SetNetworkPosition(a / 100f, b / 100f);
                return;
            }
            if (type == 22)
            {
                // Host-authoritative catch notification: apply MonsterCatch only if a == local player's ActorNumber.
                var lc = Character.localCharacter;
                int localActor = (lc != null && lc.photonView != null) ? lc.photonView.OwnerActorNr : -1;
                if (lc != null && localActor > 0 && a == localActor)
                    controller?.MonsterCatch(lc, monster);
                return;
            }
            if (type != 12) return;
            float now = Time.time;
            if (a == 2)
            {
                if (_blackoutActive) return;
                _warningActive = true;
                _warnUntil = now + 1.15f; // client fallback if the start event is delayed
                NotifyWarning();
            }
            else if (a == 1)
            {
                float dur = Mathf.Clamp(b / 1000f, 0.5f, 15f);
                _warningActive = false;
                if (!_blackoutActive) NotifyBlackoutStart(dur);
                _blackoutActive = true;
                _blackoutEndAt = now + dur;
                if (monster != null) monster.blackoutActive = true;
            }
            else if (a == 0)
            {
                if (_blackoutActive) LogBlackoutEnd();
                _warningActive = false;
                _blackoutActive = false;
                _blackoutEndAt = 0f;
                if (monster != null) monster.blackoutActive = false;
            }
        }

        private void NotifyWarning()
        {
            Plugin.Log.LogInfo("[Backrooms] blackout warning");
            try { controller?.Toast("Свет мигает… сейчас погаснет!", new Color(1f, 0.9f, 0.55f)); } catch { }
        }

        private void NotifyBlackoutStart(float dur)
        {
            if (_buzzAudio != null) _buzzAudio.volume = 0f;
            Plugin.Log.LogInfo($"[Backrooms] blackout started (duration={dur:F2}s)");
            _blackoutLogged = true;
            try { controller?.Toast("Свет погас! Найди выход в темноте.", new Color(0.78f, 0.85f, 1f)); } catch { }
        }

        private void LogBlackoutEnd()
        {
            if (!_blackoutLogged) return;
            _blackoutLogged = false;
            if (_buzzAudio != null) _buzzAudio.volume = 0.14f;
            Plugin.Log.LogInfo("[Backrooms] blackout ended; lights restored");
        }

        private void UpdateBlackoutSchedule()
        {
            if (_ended || _blackoutRng == null) return;
            float now = Time.time;
            var ctl = controller;
            bool host = ctl != null && ctl.IsHostAuthority;

            if (_warningActive && now >= _warnUntil)
            {
                if (host && !_blackoutActive)
                {
                    float dur = Mathf.Clamp(_pendingDuration, 1f, 15f);
                    _warningActive = false;
                    _blackoutActive = true;
                    _blackoutEndAt = now + dur;
                    NotifyBlackoutStart(dur);
                    try { ctl.NetStageEvent(12, 1, Mathf.RoundToInt(dur * 1000f)); } catch { }
                }
                else _warningActive = false;
            }
            if (_blackoutActive && now >= _blackoutEndAt)
            {
                _blackoutActive = false;
                _blackoutEndAt = 0f;
                LogBlackoutEnd();
                if (host)
                {
                    _nextBlackoutAt = now + 15f + (float)_blackoutRng.NextDouble() * 14f;
                    try { ctl.NetStageEvent(12, 0, 0); } catch { }
                }
            }
            if (host && !_warningActive && !_blackoutActive && now >= _nextBlackoutAt)
            {
                _warningActive = true;
                _warnUntil = now + 0.85f;
                _pendingDuration = 3.5f + (float)_blackoutRng.NextDouble() * 2.8f;
                NotifyWarning();
                try { ctl.NetStageEvent(12, 2, 0); } catch { }
            }
        }

        public override void OnControllerUpdate()
        {
            _t += Time.deltaTime;
            UpdateBlackoutSchedule();
            if (monster != null) monster.blackoutActive = _blackoutActive && !_ended;

            // Keep the entity out of the spawn/checkpoint safe ring: no spawn camping.
            if (monster != null)
            {
                Vector3 mp = monster.transform.position;
                Vector3 d = mp - spawnPoint; d.y = 0f;
                float dist = d.magnitude;
                if (dist < spawnSafeRadius)
                {
                    Vector3 dir = dist > 0.05f ? d / dist : new Vector3(-spawnPoint.x, 0f, -spawnPoint.z);
                    if (dir.sqrMagnitude < 0.0001f) dir = Vector3.forward;
                    dir.Normalize();
                    Vector3 np = spawnPoint + dir * (spawnSafeRadius + 0.25f);
                    np.y = mp.y;
                    monster.transform.position = np;
                }
            }

            ApplyLighting();
        }

        private void ApplyLighting()
        {
            float now = Time.time;
            float pulse = Mathf.PerlinNoise(now * 1.55f, 5.37f);
            bool stutterOn = false;
            if (_blackoutActive && pulse > 0.60f)
            {
                float win = Mathf.Repeat(now * 3.6f, 1f);
                stutterOn = win < 0.28f;
            }
            bool warnDim = !_blackoutActive && _warningActive && Mathf.PerlinNoise(now * 19f, 2.17f) < 0.42f;
            bool forcedOff = _blackoutActive ? !stutterOn : warnDim;
            float globalMul = 1f;
            if (_blackoutActive) globalMul = stutterOn ? (0.42f + 0.35f * pulse) : 0.012f;
            else if (_warningActive) globalMul = warnDim ? 0.30f : 0.94f;

            // The controller re-applies the stage env every LateUpdate, so dim the ambient through env.ambient.
            if (env != null && _hasBaseAmbient)
            {
                float amb = _blackoutActive ? (stutterOn ? 0.55f : 0.26f) : (_warningActive ? (warnDim ? 0.62f : 0.95f) : 1f);
                env.ambient = new Color(_baseAmbient.r * amb, _baseAmbient.g * amb, _baseAmbient.b * amb, _baseAmbient.a);
            }

            if (forcedOff != _roomOff)
            {
                _roomOff = forcedOff;
                int rn = roomPanels != null ? roomPanels.Length : 0;
                for (int j = 0; j < rn; j++)
                {
                    if (roomPanels[j] == null) continue;
                    Material m = forcedOff ? roomOffMat : ((roomOn != null && j < roomOn.Length) ? roomOn[j] : null);
                    if (m != null) roomPanels[j].sharedMaterial = m;
                }
            }

            // Fluorescent hum for every registered light + hard stutter flicker on selected fixtures,
            // overlaid by the synchronized blackout / warning dip.
            int n = flickerLights != null ? flickerLights.Length : 0;
            for (int i = 0; i < n; i++)
            {
                var l = flickerLights[i];
                if (l == null) continue;
                float bi = (flickerBase != null && i < flickerBase.Length) ? flickerBase[i] : 1f;
                float ph = (flickerPhase != null && i < flickerPhase.Length) ? flickerPhase[i] : i * 1.7f;
                byte mode = (flickerMode != null && i < flickerMode.Length) ? flickerMode[i] : (byte)0;
                bool naturalOff = false;
                float localMul;
                if (mode == 1)
                {
                    float cyc = Mathf.Repeat(_t * 0.57f + ph * 0.41f, 4.6f);
                    float nz = Mathf.PerlinNoise(_t * 24f + ph, ph * 0.73f + 5.1f);
                    naturalOff = (cyc > 3.85f && nz > 0.38f) || (cyc > 3.55f && cyc < 3.7f);
                    localMul = naturalOff ? 0.06f : (0.84f + 0.18f * Mathf.PerlinNoise(_t * 9f + ph, 1.7f));
                }
                else
                {
                    localMul = Mathf.Lerp(0.82f, 1.03f, Mathf.PerlinNoise(_t * 0.9f + ph, ph * 0.53f + 2.3f));
                }
                bool off = naturalOff || forcedOff;
                l.intensity = bi * localMul * globalMul;
                if (_off != null && i < _off.Length && _off[i] != off)
                {
                    _off[i] = off;
                    if (flickerPanels != null && i < flickerPanels.Length && flickerPanels[i] != null &&
                        flickerOn != null && i < flickerOn.Length && flickerOn[i] != null &&
                        flickerOff != null && i < flickerOff.Length && flickerOff[i] != null)
                        flickerPanels[i].sharedMaterial = off ? flickerOff[i] : flickerOn[i];
                }
            }
        }
    }

    /// <summary>Backrooms Level 0: procedural yellow maze with grand halls, loot crates and a stalking entity.</summary>
    public static class BackroomsStage
    {
        private const int W = 17;
        private const int H = 17;
        private const float Cell = 7.0f;
        private const float WallH = 3.4f;
        private const float HallH = 6.4f;
        private const float WallT = 0.42f;
        private const float DoorW = 2.7f;
        private const float DoorH = 2.45f;

        private static Vector3 CellCenter(int cx, int cz)
        {
            return new Vector3((cx - (W - 1) * 0.5f) * Cell, 0f, (cz - (H - 1) * 0.5f) * Cell);
        }

        private static Material Wallpaper(float u, float v)
        {
            string key = "back_wall_" + u.ToString("0.0") + "_" + v.ToString("0.0");
            return Kit.Lit(key, Color.white, Kit.TexWallpaper(), 0.05f, 0f, null, new Vector2(u, v));
        }

        /// <summary>
        /// Wallpaper tiling fitted to a panel's real size so it always covers a whole number of
        /// texture repeats. Every panel edge therefore starts/ends at the same pattern phase and
        /// neighbouring walls, piers and lintels join without a texture seam or scale jump.
        /// </summary>
        private static Material WallpaperPanel(string name, float width, float height, float density = 1.0f)
        {
            float w = Mathf.Max(0.01f, width), h = Mathf.Max(0.01f, height);
            float u = Mathf.Max(1f, Mathf.Round(w * density)) / w;
            float v = Mathf.Max(1f, Mathf.Round(h * density)) / h;
            string key = "back_wallpanel_" + name + "_" + w.ToString("0.00") + "x" + h.ToString("0.00");
            return Kit.Lit(key, Color.white, Kit.TexWallpaper(), 0.05f, 0f, null, new Vector2(u, v));
        }

        /// <summary>Deterministic per-run/per-stage seed mix (host and clients use the same plan seed).</summary>
        private static int MixSeed(int seed, int stageIndex, int planSeed)
        {
            unchecked
            {
                uint h = (uint)seed ^ ((uint)stageIndex * 0x9E3779B1u) ^ ((uint)planSeed * 0x85EBCA77u);
                h ^= h >> 16; h *= 0x7FEB352Du;
                h ^= h >> 15; h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (int)(h & 0x7FFFFFFFu);
            }
        }

        /// <summary>Picks a random 3-cell hall band that does not contain the exit cell.</summary>
        private static int PickHallBand(System.Random rng, int avoidCoord, int[] bands)
        {
            var valid = new List<int>();
            for (int i = 0; i < bands.Length; i++)
                if (avoidCoord < bands[i] || avoidCoord > bands[i] + 2) valid.Add(bands[i]);
            if (valid.Count == 0) return bands[0];
            return valid[rng.Next(valid.Count)];
        }

        /// <summary>Loot drops in open air in front of the crate (toward the cell center), above the floor.</summary>
        private static Vector3 LootDropOffset(float ox, float oz, float crateSize)
        {
            float inward = crateSize * 0.5f + 1.05f;
            return new Vector3(-ox * inward, crateSize * 0.5f + 0.95f, -oz * inward);
        }

        /// <summary>Double-sided exit sign with a large top line and a smaller subtitle, readable from both sides.</summary>
        private static void BuildExitSign(Transform arena, string name, Vector3 pos, float yaw, float width, float height, float depth,
            Material bg, Color textColor, string topText, float topChar, float topY,
            string bottomText, float bottomChar, float bottomY)
        {
            if (Kit.HideAllWorldText) return;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            Kit.Box(arena, name + "_bg", pos, new Vector3(width, height, depth), bg, rot, false);
            Vector3 fwd = rot * Vector3.forward;
            float off = depth * 0.5f + 0.012f;
            for (int side = 0; side < 2; side++)
            {
                Vector3 facePos = pos + fwd * (side == 0 ? -off : off);
                Quaternion faceRot = side == 0 ? rot : rot * Quaternion.Euler(0f, 180f, 0f);
                Kit.Text(arena, name + "_top" + side, topText, facePos + Vector3.up * topY, faceRot, topChar, textColor);
                Kit.Text(arena, name + "_bot" + side, bottomText, facePos + Vector3.up * bottomY, faceRot, bottomChar, textColor);
            }
        }

        public static StageResult Build(Transform arena, RunPlan plan, int stageIndex, int seed)
        {
            int layoutSeed = MixSeed(seed, stageIndex, plan != null ? plan.Seed : 0);
            var rng = new System.Random(layoutSeed);
            var res = new StageResult { env = BuildEnv() };

            // ---------- maze generation (recursive backtracker + loops) ----------
            bool[,] openE = new bool[W, H]; // opening between (x,z) and (x+1,z)
            bool[,] openN = new bool[W, H]; // opening between (x,z) and (x,z+1)
            bool[,] visited = new bool[W, H];
            var stack = new Stack<int>();
            int sx = 0, sz = 0;
            visited[sx, sz] = true;
            stack.Push(sx + sz * W);
            int[] dx = { 1, -1, 0, 0 };
            int[] dz = { 0, 0, 1, -1 };
            while (stack.Count > 0)
            {
                int cur = stack.Peek();
                int cx = cur % W, cz = cur / W;
                var options = new List<int>();
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + dx[d], nz = cz + dz[d];
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H || visited[nx, nz]) continue;
                    options.Add(d);
                }
                if (options.Count == 0) { stack.Pop(); continue; }
                int pick = options[rng.Next(options.Count)];
                int ax = cx + dx[pick], az = cz + dz[pick];
                if (pick == 0) openE[cx, cz] = true;
                else if (pick == 1) openE[ax, az] = true;
                else if (pick == 2) openN[cx, cz] = true;
                else openN[ax, az] = true;
                visited[ax, az] = true;
                stack.Push(ax + az * W);
            }
            // extra loop openings for that endless backrooms feel (17x17 grid: plenty of branching corridors)
            for (int i = 0; i < 72; i++)
            {
                int x = rng.Next(W), z = rng.Next(H);
                if (rng.Next(2) == 0 && x < W - 1) openE[x, z] = true;
                else if (z < H - 1) openN[x, z] = true;
            }
            // carve a handful of longer straight extra corridors so the enlarged map has real routes through it
            int carvedStraight = 0;
            for (int c = 0; c < 7; c++)
            {
                bool horiz = rng.Next(2) == 0;
                int len = rng.Next(5, 10);
                int maxX = horiz ? W - len + 1 : W;
                int maxZ = horiz ? H : H - len + 1;
                if (maxX <= 0 || maxZ <= 0) continue;
                int x0 = rng.Next(maxX), z0 = rng.Next(maxZ);
                for (int k = 0; k < len - 1; k++)
                {
                    if (horiz) openE[x0 + k, z0] = true;
                    else openN[x0, z0 + k] = true;
                }
                carvedStraight++;
            }
            // widen a few junctions into small 2x2 open rooms for variety
            for (int c = 0; c < 5; c++)
            {
                int rx = rng.Next(1, W - 2), rz = rng.Next(1, H - 2);
                openE[rx, rz] = true;
                openN[rx, rz] = true;
                openN[rx + 1, rz] = true;
                openE[rx, rz + 1] = true;
            }

            // BFS distances from start cell (0,0) to find the farthest exit cells
            int[,] dist = new int[W, H];
            for (int x = 0; x < W; x++) for (int z = 0; z < H; z++) dist[x, z] = -1;
            var q = new Queue<int>();
            dist[0, 0] = 0; q.Enqueue(0);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                int cx = cur % W, cz = cur / W;
                if (cx < W - 1 && openE[cx, cz] && dist[cx + 1, cz] < 0) { dist[cx + 1, cz] = dist[cx, cz] + 1; q.Enqueue(cx + 1 + cz * W); }
                if (cx > 0 && openE[cx - 1, cz] && dist[cx - 1, cz] < 0) { dist[cx - 1, cz] = dist[cx, cz] + 1; q.Enqueue(cx - 1 + cz * W); }
                if (cz < H - 1 && openN[cx, cz] && dist[cx, cz + 1] < 0) { dist[cx, cz + 1] = dist[cx, cz] + 1; q.Enqueue(cx + (cz + 1) * W); }
                if (cz > 0 && openN[cx, cz - 1] && dist[cx, cz - 1] < 0) { dist[cx, cz - 1] = dist[cx, cz] + 1; q.Enqueue(cx + (cz - 1) * W); }
            }
            int maxDist = 0;
            for (int x = 0; x < W; x++)
                for (int z = 0; z < H; z++)
                    if (dist[x, z] > maxDist) maxDist = dist[x, z];
            // Random tie-break among all farthest cells keeps the exit location varied per run.
            var farCells = new List<int>();
            for (int x = 0; x < W; x++)
                for (int z = 0; z < H; z++)
                    if (dist[x, z] == maxDist) farCells.Add(x + z * W);
            int exitCell = farCells.Count > 0 ? farCells[rng.Next(farCells.Count)] : 0;
            int ex = exitCell % W, ez = exitCell / W;
            if (exitCell == 0 || maxDist < 8) { ex = W - 1; ez = H - 1; } // validation: keep the exit far from spawn

            // ---------- grand halls: two full-length 3-cell-wide perpendicular halls ----------
            // Pick random 3-cell bands that avoid the exit cell (bands are chosen inside the 17x17 grid and clear of the start cell).
            int[] bands = { 3, 7, 11, 13 };
            int hallRow0 = PickHallBand(rng, ez, bands);
            int hallCol0 = PickHallBand(rng, ex, bands);
            int hallRowMid = hallRow0 + 1;
            int hallColMid = hallCol0 + 1;
            bool[,] hall = new bool[W, H];
            for (int z = hallRow0; z <= hallRow0 + 2; z++)
                for (int x = 0; x < W; x++) hall[x, z] = true;
            for (int x = hallCol0; x <= hallCol0 + 2; x++)
                for (int z = 0; z < H; z++) hall[x, z] = true;
            float hzX = CellCenter(0, hallRowMid).z; // center line (Z) of the X-running hall
            float hxZ = CellCenter(hallColMid, 0).x; // center line (X) of the Z-running hall

            // ---------- floor & per-cell ceiling (normal cells 3.4 m, hall cells 6.4 m) ----------
            float span = W * Cell + 2f;
            var carpet = Kit.Lit("back_carpet", Color.white, Kit.TexCarpet(), 0.04f, 0f, null, new Vector2(span / 3.5f, span / 3.5f));
            var ceilingMat = Kit.Lit("back_ceil", Color.white, Kit.TexCeilingTile(), 0.05f, 0f, null, new Vector2(Cell / 2.4f, Cell / 2.4f));
            var hallCeilMat = Kit.Lit("back_hall_ceil", new Color(0.80f, 0.82f, 0.85f), Kit.TexCeilingTile(), 0.05f, 0f, null, new Vector2(Cell / 2.1f, Cell / 2.1f));
            Kit.Box(arena, "Floor", new Vector3(0f, -0.25f, 0f), new Vector3(span, 0.5f, span), carpet, null, true);
            for (int cx = 0; cx < W; cx++)
            {
                for (int cz = 0; cz < H; cz++)
                {
                    bool isHall = hall[cx, cz];
                    float ch = isHall ? HallH : WallH;
                    Kit.Box(arena, "Ceil_" + cx + "_" + cz, CellCenter(cx, cz) + new Vector3(0f, ch + 0.25f, 0f),
                        new Vector3(Cell, 0.5f, Cell), isHall ? hallCeilMat : ceilingMat, null, true);
                }
            }

            // ---------- walls (watertight: exact-length segments, full-width lintels, corner posts) ----------
            var fullWall = WallpaperPanel("full", Cell, WallH);
            var fullWallTall = WallpaperPanel("fulltall", Cell, HallH);
            var pierMat = WallpaperPanel("pier", (Cell - DoorW) * 0.5f, DoorH + 0.05f);
            var trimMat = Kit.Solid("back_trim", "#6c5f36", 0.12f);
            var baseMat = Kit.Solid("back_baseboard", "#5a4e28", 0.1f);

            for (int cz = 0; cz < H; cz++)
            {
                for (int bx = 0; bx <= W; bx++)
                {
                    bool lHall = bx > 0 && hall[bx - 1, cz];
                    bool rHall = bx < W && hall[bx, cz];
                    if (lHall && rHall) continue; // fully open interior of a grand hall — no doorway frames
                    bool open = bx > 0 && bx < W && openE[bx - 1, cz];
                    float h = (lHall || rHall) ? HallH : WallH;
                    Vector3 c = CellCenter(bx, cz) - new Vector3(Cell * 0.5f, 0f, 0f);
                    BuildEdge(arena, "WallX_" + bx + "_" + cz, c, true, open, h,
                        h > WallH + 0.01f ? fullWallTall : fullWall, pierMat, trimMat, baseMat);
                }
            }
            for (int cx = 0; cx < W; cx++)
            {
                for (int bz = 0; bz <= H; bz++)
                {
                    bool sHall = bz > 0 && hall[cx, bz - 1];
                    bool nHall = bz < H && hall[cx, bz];
                    if (sHall && nHall) continue; // fully open interior of a grand hall — no doorway frames
                    bool open = bz > 0 && bz < H && openN[cx, bz - 1];
                    float h = (sHall || nHall) ? HallH : WallH;
                    Vector3 c = CellCenter(cx, bz) - new Vector3(0f, 0f, Cell * 0.5f);
                    BuildEdge(arena, "WallZ_" + cx + "_" + bz, c, false, open, h,
                        h > WallH + 0.01f ? fullWallTall : fullWall, pierMat, trimMat, baseMat);
                }
            }
            // corner posts at every grid vertex (slightly protrude, seal all junctions)
            var cornerMat = Kit.Solid("back_cornerpost", "#64582f", 0.1f);
            for (int vx = 0; vx <= W; vx++)
            {
                for (int vz = 0; vz <= H; vz++)
                {
                    bool anyHall = false, allHall = true;
                    for (int ax = -1; ax <= 0; ax++)
                    {
                        for (int az = -1; az <= 0; az++)
                        {
                            int cx = vx + ax, cz = vz + az;
                            bool h = cx >= 0 && cx < W && cz >= 0 && cz < H && hall[cx, cz];
                            if (h) anyHall = true; else allHall = false;
                        }
                    }
                    if (allHall) continue; // no posts in the open interior of the grand halls
                    float ph = (anyHall ? HallH : WallH) + 0.06f;
                    Vector3 p = new Vector3((vx - W * 0.5f) * Cell, ph * 0.5f, (vz - H * 0.5f) * Cell);
                    Kit.NoClimb(Kit.Box(arena, "CornerPost", p, new Vector3(0.52f, ph, 0.52f), cornerMat, null, true));
                }
            }

            // ---------- hall features: floor runner, ceiling neon rows, columns, wall stripes ----------
            var runnerMat = Kit.Lit("back_hall_runner", new Color(0.62f, 0.46f, 0.16f), null, 0.35f, 0.1f, new Color(0.16f, 0.11f, 0.03f));
            float hallLen = W * Cell;
            Kit.Box(arena, "HallRunnerX", new Vector3(0f, 0.011f, hzX), new Vector3(hallLen - 1.2f, 0.022f, 1.9f), runnerMat, null, false);
            Kit.Box(arena, "HallRunnerZ", new Vector3(hxZ, 0.013f, 0f), new Vector3(1.9f, 0.022f, hallLen - 1.2f), runnerMat, null, false);

            var neonMat = Kit.Emissive("back_hall_neon", new Color(0.5f, 0.93f, 1f), 2.3f);
            var hallLampMat = Kit.Emissive("back_hall_lamp", new Color(1f, 0.9f, 0.62f), 2.4f);
            var offMat = Kit.Emissive("back_panel_off", new Color(0.16f, 0.14f, 0.09f), 0.25f);

            // columns placed periodically on cell boundaries along each hall (clear of doorways)
            var colBaseMat = Kit.Solid("back_col_base", "#7b6d40", 0.12f);
            var colShaftMat = Kit.Solid("back_col_shaft", "#8f7f4d", 0.15f);
            var colNeonMat = Kit.Emissive("back_col_neon", new Color(1f, 0.82f, 0.42f), 1.9f);
            int hallColumns = 0;
            for (int cxb = 1; cxb < W - 1; cxb += 2)
            {
                float boundary = (cxb + 0.5f - (W - 1) * 0.5f) * Cell;
                for (int s = -1; s <= 1; s += 2)
                {
                    BuildColumn(arena, "HallColX", new Vector3(boundary, 0f, hzX + s * 8.4f), colBaseMat, colShaftMat, colNeonMat);
                    BuildColumn(arena, "HallColZ", new Vector3(hxZ + s * 8.4f, 0f, boundary), colBaseMat, colShaftMat, colNeonMat);
                    hallColumns += 2;
                }
            }

            // flicker registration lists (parallel arrays)
            var fPanels = new List<Renderer>();
            var fLights = new List<Light>();
            var fBase = new List<float>();
            var fPhase = new List<float>();
            var fOn = new List<Material>();
            var fOff = new List<Material>();
            var fMode = new List<byte>();
            // all ceiling panels / hall lamp strips / hall neon strips switched by blackouts
            var roomPanels = new List<Renderer>();
            var roomPanelOn = new List<Material>();

            // hall ceiling strips + point lights
            var stripX = new Renderer[W];
            var stripZ = new Renderer[H];
            for (int cx = 0; cx < W; cx++)
            {
                Vector3 cc = CellCenter(cx, hallRowMid);
                var mainStrip = Kit.Box(arena, "HallLampMainX", new Vector3(cc.x, HallH - 0.03f, hzX), new Vector3(4.8f, 0.05f, 0.46f), hallLampMat, null, false);
                var mainRen = mainStrip != null ? mainStrip.GetComponent<Renderer>() : null;
                if (mainRen != null)
                {
                    stripX[cx] = mainRen;
                    roomPanels.Add(mainRen); roomPanelOn.Add(hallLampMat);
                }
                var neonXL = Kit.Box(arena, "HallNeonX_L", new Vector3(cc.x, HallH - 0.07f, hzX - 5.3f), new Vector3(3.4f, 0.05f, 0.24f), neonMat, null, false);
                var neonXLRen = neonXL != null ? neonXL.GetComponent<Renderer>() : null;
                if (neonXLRen != null) { roomPanels.Add(neonXLRen); roomPanelOn.Add(neonMat); }
                var neonXR = Kit.Box(arena, "HallNeonX_R", new Vector3(cc.x, HallH - 0.07f, hzX + 5.3f), new Vector3(3.4f, 0.05f, 0.24f), neonMat, null, false);
                var neonXRRen = neonXR != null ? neonXR.GetComponent<Renderer>() : null;
                if (neonXRRen != null) { roomPanels.Add(neonXRRen); roomPanelOn.Add(neonMat); }
            }
            for (int cz = 0; cz < H; cz++)
            {
                Vector3 cc = CellCenter(hallColMid, cz);
                var mainStripZ = Kit.Box(arena, "HallLampMainZ", new Vector3(hxZ, HallH - 0.11f, cc.z), new Vector3(0.46f, 0.05f, 4.8f), hallLampMat, null, false);
                var mainRenZ = mainStripZ != null ? mainStripZ.GetComponent<Renderer>() : null;
                if (mainRenZ != null)
                {
                    stripZ[cz] = mainRenZ;
                    roomPanels.Add(mainRenZ); roomPanelOn.Add(hallLampMat);
                }
                var neonZL = Kit.Box(arena, "HallNeonZ_L", new Vector3(hxZ - 5.3f, HallH - 0.15f, cc.z), new Vector3(0.24f, 0.05f, 3.4f), neonMat, null, false);
                var neonZLRen = neonZL != null ? neonZL.GetComponent<Renderer>() : null;
                if (neonZLRen != null) { roomPanels.Add(neonZLRen); roomPanelOn.Add(neonMat); }
                var neonZR = Kit.Box(arena, "HallNeonZ_R", new Vector3(hxZ + 5.3f, HallH - 0.15f, cc.z), new Vector3(0.24f, 0.05f, 3.4f), neonMat, null, false);
                var neonZRRen = neonZR != null ? neonZR.GetComponent<Renderer>() : null;
                if (neonZRRen != null) { roomPanels.Add(neonZRRen); roomPanelOn.Add(neonMat); }
            }

            // ---------- lighting ----------
            var panelMat = Kit.Emissive("back_panel", new Color(1f, 0.96f, 0.72f), 2.1f);
            var dimMat = Kit.Emissive("back_panel_dim", new Color(0.78f, 0.74f, 0.52f), 1.2f);
            var lampFrameMat = Kit.Solid("back_lampframe", "#8c8358", 0.2f);
            int lightCount = 0;
            const int maxPointLights = 36;

            for (int cx = 0; cx < W; cx++)
            {
                for (int cz = 0; cz < H; cz++)
                {
                    if (hall[cx, cz]) continue;
                    if (cx == ex && cz == ez) continue;
                    Vector3 cc = CellCenter(cx, cz);
                    bool dimCell = ((cx * 7 + cz * 3 + layoutSeed) % 5) == 0;
                    var pm = dimCell ? dimMat : panelMat;
                    Kit.Box(arena, "LampFrame", cc + new Vector3(0f, WallH - 0.03f, 0f), new Vector3(1.7f, 0.06f, 0.62f), lampFrameMat, null, false);
                    var panelGo = Kit.Box(arena, "LampPanel", cc + new Vector3(0f, WallH - 0.07f, 0f), new Vector3(1.45f, 0.04f, 0.42f), pm, null, false);
                    var panelRen = panelGo != null ? panelGo.GetComponent<Renderer>() : null;
                    if (panelRen != null) { roomPanels.Add(panelRen); roomPanelOn.Add(pm); }
                    if (cx % 4 == 1 && cz % 4 == 1 && lightCount < maxPointLights)
                    {
                        const float li = 1.25f;
                        var pl = Kit.PointLight(arena, cc + new Vector3(0f, WallH - 0.55f, 0f), new Color(1f, 0.9f, 0.58f), li, 6.8f, "BackLight");
                        lightCount++;
                        bool flick = ((cx * 5 + cz * 11 + layoutSeed) & 3) == 0;
                        fPanels.Add(panelRen);
                        fLights.Add(pl);
                        fBase.Add(li);
                        fPhase.Add((cx * 1.73f + cz * 2.41f + (layoutSeed & 15)) * 0.31f);
                        fOn.Add(pm);
                        fOff.Add(offMat);
                        fMode.Add(flick ? (byte)1 : (byte)0);
                    }
                }
            }
            for (int cx = 0; cx < W; cx++)
            {
                if ((cx & 1) != 0 || lightCount >= maxPointLights) continue;
                Vector3 cc = CellCenter(cx, hallRowMid);
                const float li = 1.35f;
                var pl = Kit.PointLight(arena, new Vector3(cc.x, HallH - 1.0f, hzX), new Color(1f, 0.9f, 0.62f), li, 10.5f, "HallLightX");
                lightCount++;
                bool flick = ((cx + layoutSeed) % 4) == 2;
                fPanels.Add(stripX[cx]);
                fLights.Add(pl);
                fBase.Add(li);
                fPhase.Add(cx * 0.87f + 1.13f);
                fOn.Add(hallLampMat);
                fOff.Add(offMat);
                fMode.Add(flick ? (byte)1 : (byte)0);
            }
            for (int cz = 0; cz < H; cz++)
            {
                if ((cz & 1) != 1 || cz == hallRowMid || lightCount >= maxPointLights) continue;
                Vector3 cc = CellCenter(hallColMid, cz);
                const float li = 1.35f;
                var pl = Kit.PointLight(arena, new Vector3(hxZ, HallH - 1.0f, cc.z), new Color(1f, 0.9f, 0.62f), li, 10.5f, "HallLightZ");
                lightCount++;
                bool flick = ((cz + layoutSeed) % 4) == 1;
                fPanels.Add(stripZ[cz]);
                fLights.Add(pl);
                fBase.Add(li);
                fPhase.Add(cz * 1.07f + 2.31f);
                fOn.Add(hallLampMat);
                fOff.Add(offMat);
                fMode.Add(flick ? (byte)1 : (byte)0);
            }

            // hall wall neon stripes on the hall-facing side + wayfinding doorway signs
            var hallSignBg = Kit.Solid("back_hallsign_bg", "#2a1f08", 0.2f);
            var hallSignFg = new Color(0.55f, 0.95f, 1f);
            int hallDoorSigns = 0;
            for (int cz = 0; cz < H; cz++)
            {
                for (int bx = 0; bx <= W; bx++)
                {
                    bool lHall = bx > 0 && hall[bx - 1, cz];
                    bool rHall = bx < W && hall[bx, cz];
                    if (lHall == rHall) continue;
                    float side = rHall ? 1f : -1f; // toward the hall interior
                    Vector3 c = CellCenter(bx, cz) - new Vector3(Cell * 0.5f, 0f, 0f);
                    Vector3 p = c + new Vector3(side * (WallT * 0.5f + 0.03f), DoorH + 0.24f, 0f);
                    Kit.Box(arena, "HallStripeX", p, new Vector3(Cell - 0.08f, 0.12f, 0.05f), neonMat, Quaternion.Euler(0f, 90f, 0f), false);
                    if (bx > 0 && bx < W && openE[bx - 1, cz] && hallDoorSigns < 8)
                    {
                        float towardNormal = lHall ? 1f : -1f;
                        Vector3 sp = c + new Vector3(towardNormal * (WallT * 0.5f + 0.09f), DoorH + 0.34f, 0f);
                        Kit.Sign(arena, "HallSignX_" + bx + "_" + cz, sp, 90f, 3.0f, 0.5f, hallSignBg, "БОЛЬШОЙ ЗАЛ", hallSignFg, 0.04f, 0.08f);
                        hallDoorSigns++;
                    }
                }
            }
            for (int cx = 0; cx < W; cx++)
            {
                for (int bz = 0; bz <= H; bz++)
                {
                    bool sHall = bz > 0 && hall[cx, bz - 1];
                    bool nHall = bz < H && hall[cx, bz];
                    if (sHall == nHall) continue;
                    float side = nHall ? 1f : -1f;
                    Vector3 c = CellCenter(cx, bz) - new Vector3(0f, 0f, Cell * 0.5f);
                    Vector3 p = c + new Vector3(0f, DoorH + 0.24f, side * (WallT * 0.5f + 0.03f));
                    Kit.Box(arena, "HallStripeZ", p, new Vector3(Cell - 0.08f, 0.12f, 0.05f), neonMat, null, false);
                    if (bz > 0 && bz < H && openN[cx, bz - 1] && hallDoorSigns < 8)
                    {
                        float towardNormal = sHall ? 1f : -1f;
                        Vector3 sp = c + new Vector3(0f, DoorH + 0.34f, towardNormal * (WallT * 0.5f + 0.09f));
                        Kit.Sign(arena, "HallSignZ_" + cx + "_" + bz, sp, 0f, 3.0f, 0.5f, hallSignBg, "БОЛЬШОЙ ЗАЛ", hallSignFg, 0.04f, 0.08f);
                        hallDoorSigns++;
                    }
                }
            }
            // big signs at the four hall dead-ends
            float endIn = W * Cell * 0.5f - WallT * 0.5f - 0.09f;
            Kit.Sign(arena, "HallEndSignXN", new Vector3(-endIn, 4.55f, hzX), 90f, 11f, 1.5f, hallSignBg, "БОЛЬШОЙ ЗАЛ", hallSignFg, 0.12f, 0.14f);
            Kit.Sign(arena, "HallEndSignXP", new Vector3(endIn, 4.55f, hzX), 90f, 11f, 1.5f, hallSignBg, "БОЛЬШОЙ ЗАЛ", hallSignFg, 0.12f, 0.14f);
            Kit.Sign(arena, "HallEndSignZN", new Vector3(hxZ, 4.55f, -endIn), 0f, 11f, 1.5f, hallSignBg, "БОЛЬШОЙ ЗАЛ", hallSignFg, 0.12f, 0.14f);
            Kit.Sign(arena, "HallEndSignZP", new Vector3(hxZ, 4.55f, endIn), 0f, 11f, 1.5f, hallSignBg, "БОЛЬШОЙ ЗАЛ", hallSignFg, 0.12f, 0.14f);

            // ---------- interactive loot crates (hold E 7.5 s -> vanilla food) ----------
            int crateNetId = 0;
            for (int cx = 0; cx < W; cx++)
            {
                for (int cz = 0; cz < H; cz++)
                {
                    if (hall[cx, cz]) continue;
                    if ((cx == 0 && cz == 0) || (cx == ex && cz == ez)) continue;
                    if (rng.NextDouble() > 0.25) continue;
                    Vector3 cc = CellCenter(cx, cz);
                    int corner = rng.Next(4);
                    float ox = (corner & 1) == 0 ? -1f : 1f;
                    float oz = (corner & 2) == 0 ? -1f : 1f;
                    float crateSize = 1.9f + (float)rng.NextDouble() * 0.15f;
                    float off = 3.20f - crateSize * 0.5f; // flush-ish in the corner, clear of walls/posts/doorways
                    Vector3 cpos = cc + new Vector3(ox * off, crateSize * 0.5f, oz * off);
                    float yaw = oz > 0f ? 0f : 180f; // lid hinge faces the room interior
                    Transform lidPivot;
                    Renderer lidRenderer;
                    var crateRoot = CrateKit.Create(arena, "LootCrate_" + (crateNetId + 1), cpos, crateSize, yaw, true, out lidPivot, out lidRenderer);
                    if (crateRoot == null) continue;
                    crateRoot.layer = Kit.MapLayer;
                    crateNetId++;
                    var oc = crateRoot.AddComponent<UltraOpenCrate>();
                    oc.timeToOpen = 7.5f;
                    oc.lootKind = LootKind.RandomFood;
                    oc.label = "Открыть ящик";
                    oc.lootCountMin = 1;
                    oc.lootCountMax = 2;
                    // OpenHost() spawns at _center + lootOffset + radial*0.38. Keep that point in free air
                    // toward the cell center, above the crate top and well clear of the floor/walls.
                    oc.Bind(crateNetId, lidPivot, lidRenderer, LootDropOffset(ox, oz, crateSize));
                }
            }

            // ---------- start & exit ----------
            Vector3 startPos = CellCenter(0, 0);
            Vector3 exitPos = CellCenter(ex, ez);
            Kit.Cylinder(arena, "StartMark", startPos + new Vector3(0f, 0.012f, 0f), 2.2f, 0.02f, Kit.Lit("back_startmark", new Color(0.22f, 0.19f, 0.08f), null, 0.03f), null, false);

            // Contained exit marker: matte warm pad, dark sign box and depth-tested text.
            // No red/emissive materials and no long-range point lights, so the exit cannot glow through walls.
            var exitPadMat = Kit.Lit("back_exit_pad", new Color(0.78f, 0.67f, 0.32f), null, 0.22f);
            var exitWarm = Kit.Solid("back_exit_accent", "#b08a2c", 0.3f);
            var exitBg = Kit.Solid("back_exit_bg", "#2c2412", 0.2f);
            var exitFrame = Kit.Solid("back_exit_frame", "#2a2320", 0.25f);
            var exitText = new Color(1f, 0.96f, 0.78f);

            // Exit pad: matte, only readable when the player has line of sight into the exit cell.
            Kit.Cylinder(arena, "ExitPadFrame", exitPos + new Vector3(0f, 0.015f, 0f), 3.05f, 0.03f, exitFrame, null, false);
            Kit.Cylinder(arena, "ExitPad", exitPos + new Vector3(0f, 0.035f, 0f), 2.80f, 0.04f, exitPadMat, null, false);

            // Hanging four-sided lightbox sign: each face is double-sided, so it is readable from every approach.
            Vector3 signPos = exitPos + new Vector3(0f, 2.50f, 0f);
            const float signHalf = 1.80f;
            const float signW = 3.60f;
            const float signH = 1.40f;
            const float signD = 0.22f;
            const float bar = 0.12f;
            BuildExitSign(arena, "ExitSignN", signPos + new Vector3(0f, 0f, signHalf), 0f, signW, signH, signD, exitBg, exitText,
                "EXIT", 0.095f, 0.18f, "ВЫХОД", 0.038f, -0.50f);
            BuildExitSign(arena, "ExitSignS", signPos + new Vector3(0f, 0f, -signHalf), 0f, signW, signH, signD, exitBg, exitText,
                "EXIT", 0.095f, 0.18f, "ВЫХОД", 0.038f, -0.50f);
            BuildExitSign(arena, "ExitSignE", signPos + new Vector3(signHalf, 0f, 0f), 90f, signW, signH, signD, exitBg, exitText,
                "EXIT", 0.095f, 0.18f, "ВЫХОД", 0.038f, -0.50f);
            BuildExitSign(arena, "ExitSignW", signPos + new Vector3(-signHalf, 0f, 0f), 90f, signW, signH, signD, exitBg, exitText,
                "EXIT", 0.095f, 0.18f, "ВЫХОД", 0.038f, -0.50f);
            float frameD = signD + 0.14f;
            for (int sy = -1; sy <= 1; sy += 2)
            {
                float fy = signPos.y + sy * (signH * 0.5f + bar * 0.5f);
                for (int s = -1; s <= 1; s += 2)
                {
                    Kit.Box(arena, "ExitFrameX" + sy + "_" + s, new Vector3(signPos.x, fy, signPos.z + s * signHalf), new Vector3(signW + bar * 2f, bar, frameD), exitWarm, null, false);
                    Kit.Box(arena, "ExitFrameZ" + sy + "_" + s, new Vector3(signPos.x + s * signHalf, fy, signPos.z), new Vector3(frameD, bar, signW + bar * 2f), exitWarm, null, false);
                }
            }
            for (int footX = -1; footX <= 1; footX += 2)
                for (int footZ = -1; footZ <= 1; footZ += 2)
                    Kit.Box(arena, "ExitFramePost", new Vector3(signPos.x + footX * signHalf, signPos.y, signPos.z + footZ * signHalf), new Vector3(bar, signH + bar * 2f, bar), exitWarm, null, false);

            // Hanging rods from the ceiling at the four corners.
            float signTop = signPos.y + signH * 0.5f + bar;
            float rodH = Mathf.Max(0.04f, WallH - signTop);
            for (int hangX = -1; hangX <= 1; hangX += 2)
                for (int hangZ = -1; hangZ <= 1; hangZ += 2)
                    Kit.Box(arena, "ExitHanger", new Vector3(signPos.x + hangX * signHalf, signTop + rodH * 0.5f, signPos.z + hangZ * signHalf), new Vector3(0.06f, rodH, 0.06f), exitFrame, null, false);

            // Big matte arrow under the sign, pointing down at the floor pad (no emission).
            Vector3 arrowBase = exitPos + new Vector3(0f, 1.08f, 0f);
            Kit.Box(arena, "ExitArrowShaft", arrowBase + new Vector3(0f, 0.26f, 0f), new Vector3(0.26f, 0.62f, 0.26f), exitWarm, null, false);
            Kit.Box(arena, "ExitArrowL", arrowBase + new Vector3(-0.22f, 0f, 0f), new Vector3(0.72f, 0.18f, 0.26f), exitWarm, Quaternion.Euler(0f, 0f, -45f), false);
            Kit.Box(arena, "ExitArrowR", arrowBase + new Vector3(0.22f, 0f, 0f), new Vector3(0.72f, 0.18f, 0.26f), exitWarm, Quaternion.Euler(0f, 0f, 45f), false);

            // Ceiling lamp panel above the exit cell (matte, non-emissive).
            Kit.Box(arena, "ExitLampFrame", exitPos + new Vector3(0f, WallH - 0.04f, 0f), new Vector3(2.6f, 0.06f, 1.1f), exitFrame, null, false);
            Kit.Box(arena, "ExitLamp", exitPos + new Vector3(0f, WallH - 0.07f, 0f), new Vector3(2.3f, 0.05f, 0.86f), exitPadMat, null, false);

            // One short-range neutral light, fully contained inside the 7x7 exit cell (range 2.6 m < half cell 3.5 m).
            Kit.PointLight(arena, exitPos + new Vector3(0f, 2.55f, 0f), new Color(1f, 0.88f, 0.66f), 1.05f, 2.6f, "ExitLightContained");
            var startLight = Kit.PointLight(arena, startPos + new Vector3(0f, 2.55f, 0.6f), new Color(1f, 0.86f, 0.55f), 1.2f, 8.5f, "StartLight");
            if (startLight != null)
            {
                // Controlled by blackouts like the room lights (no panel of its own).
                fLights.Add(startLight); fBase.Add(1.2f); fPhase.Add(3.91f); fMode.Add(0);
                fPanels.Add(null); fOn.Add(null); fOff.Add(offMat);
            }
            Kit.Text(arena, "StartText", "LEVEL 0 · НАЙДИ ВЫХОД", startPos + new Vector3(0f, 2.55f, 2.75f), Quaternion.identity, 0.055f, new Color(1f, 0.92f, 0.6f), 64);
            Kit.Text(arena, "StartHint", "Ящики: удерживай E 7.5 с → еда\nКарта 17×17: больше залов и коридоров\nМонстр умнее: слышит и обходит стены, а в блэкаут ЗНАЕТ, где ты!\nВыход не светится сквозь стены — ищи табличку EXIT", startPos + new Vector3(0f, 1.85f, 2.78f), Quaternion.identity, 0.032f, Color.white, 64);

            // ---------- the entity: slower, shorter chase range, longer cooldown ----------
            Vector3 mHome = CellCenter(W / 2, H / 2);
            var monsterRoot = new GameObject("BackroomsMonster");
            monsterRoot.transform.SetParent(arena, false);
            monsterRoot.transform.position = mHome;
            monsterRoot.transform.rotation = Quaternion.identity;
            var voidMat = Kit.Lit("back_monster", new Color(0.02f, 0.018f, 0.015f), null, 0.25f, 0.1f);
            var eyeMat = Kit.Emissive("back_monster_eye", new Color(0.95f, 0.92f, 0.75f), 2.2f);
            Kit.Box(monsterRoot.transform, "Torso", mHome + new Vector3(0f, 1.38f, 0f), new Vector3(0.62f, 1.55f, 0.4f), voidMat, null, false);
            Kit.Box(monsterRoot.transform, "Hips", mHome + new Vector3(0f, 0.62f, 0f), new Vector3(0.5f, 0.5f, 0.34f), voidMat, null, false);
            Kit.Box(monsterRoot.transform, "LegL", mHome + new Vector3(-0.17f, 0.24f, 0f), new Vector3(0.2f, 0.62f, 0.22f), voidMat, null, false);
            Kit.Box(monsterRoot.transform, "LegR", mHome + new Vector3(0.17f, 0.24f, 0f), new Vector3(0.2f, 0.62f, 0.22f), voidMat, null, false);
            Kit.Box(monsterRoot.transform, "ArmL", mHome + new Vector3(-0.46f, 1.18f, 0.06f), new Vector3(0.14f, 1.45f, 0.16f), voidMat, Quaternion.Euler(6f, 0f, 5f), false);
            Kit.Box(monsterRoot.transform, "ArmR", mHome + new Vector3(0.46f, 1.18f, 0.06f), new Vector3(0.14f, 1.45f, 0.16f), voidMat, Quaternion.Euler(6f, 0f, -5f), false);
            var headGo = new GameObject("Head");
            headGo.transform.SetParent(monsterRoot.transform, false);
            headGo.transform.localPosition = new Vector3(0f, 2.22f, 0.05f);
            Kit.Sphere(headGo.transform, "HeadBall", mHome + new Vector3(0f, 2.22f, 0.05f), 0.5f, voidMat, null, false);
            Kit.Sphere(headGo.transform, "EyeL", mHome + new Vector3(-0.11f, 2.25f, -0.21f), 0.075f, eyeMat, null, false);
            Kit.Sphere(headGo.transform, "EyeR", mHome + new Vector3(0.11f, 2.25f, -0.21f), 0.075f, eyeMat, null, false);
            var mon = monsterRoot.AddComponent<BackroomsMonster>();
            mon.cellSize = Cell;
            mon.gridSize = W;
            mon.wanderSpeed = 1.65f;
            mon.chaseSpeed = 3.3f;
            mon.chaseRange = 14.5f;
            mon.catchDistance = 1.3f;
            mon.catchCooldown = 7.0f;

            // ---------- ambient dust motes ----------
            UltraVfx.Ambient(arena, "HallDustX", new Vector3(0f, HallH * 0.5f, hzX), new Vector3(W * Cell - 6f, HallH - 1.2f, 18f), new Color(1f, 0.9f, 0.6f), 44);
            UltraVfx.Ambient(arena, "HallDustZ", new Vector3(hxZ, HallH * 0.5f, 0f), new Vector3(18f, HallH - 1.2f, H * Cell - 6f), new Color(0.62f, 0.95f, 1f), 44);
            UltraVfx.Ambient(arena, "SpawnDust", startPos + new Vector3(0f, 1.8f, 0f), new Vector3(6f, 3.0f, 6f), new Color(1f, 0.88f, 0.55f), 18);
            // Deliberately no ambient/emissive particles around the exit cell: ExitDust used emissive
            // motes that read as a glow through nearby doorways. The exit is signaled only by its
            // matte pad/sign and one contained short-range neutral light.

            // ---------- runtime ----------
            var rtGo = new GameObject("BackroomsRuntime");
            rtGo.transform.SetParent(arena, false);
            var rt = rtGo.AddComponent<BackroomsRuntime>();
            rt.monster = mon;
            rt.env = res.env;
            rt.spawnPoint = startPos;
            rt.exitPoint = exitPos;
            rt.blackoutSeed = layoutSeed;
            rt.navW = W; rt.navH = H; rt.navCell = Cell;
            rt.navOriginX = CellCenter(0, 0).x; rt.navOriginZ = CellCenter(0, 0).z;
            var navEFlat = new bool[W * H];
            var navNFlat = new bool[W * H];
            for (int nz = 0; nz < H; nz++)
                for (int nx = 0; nx < W; nx++)
                {
                    navEFlat[nx + nz * W] = openE[nx, nz];
                    navNFlat[nx + nz * W] = openN[nx, nz];
                }
            rt.navE = navEFlat; rt.navN = navNFlat;
            rt.flickerPanels = fPanels.ToArray();
            rt.flickerLights = fLights.ToArray();
            rt.flickerBase = fBase.ToArray();
            rt.flickerPhase = fPhase.ToArray();
            rt.flickerOn = fOn.ToArray();
            rt.flickerOff = fOff.ToArray();
            rt.flickerMode = fMode.ToArray();
            rt.roomPanels = roomPanels.ToArray();
            rt.roomOn = roomPanelOn.ToArray();
            rt.roomOffMat = offMat;

            // ---------- results ----------
            res.spawnPoint = startPos + new Vector3(0f, 0.15f, 0f);
            res.spawnYaw = 0f;
            res.checkpointPoint = res.spawnPoint;
            res.checkpointYaw = 0f;
            res.campfirePoint = exitPos + new Vector3(0f, 0.03f, 0f);
            res.runtime = rt;
            Plugin.Log.LogInfo($"[Backrooms] built maze {W}x{H} cell={Cell} exit=({ex},{ez}) dist={dist[ex, ez]} halls=rows{hallRow0}-{hallRow0 + 2}/cols{hallCol0}-{hallCol0 + 2} hallColumns={hallColumns} loops=72 straightCorridors={carvedStraight} crates={crateNetId} lights={lightCount + 1} controlledLights={fLights.Count} panels={roomPanels.Count} exitLight=contained(range2.6, nonemissive) blackouts=on(3.5-6.3s/15-29s) hallDoorSigns={hallDoorSigns} seed={seed} mix={layoutSeed}");
            return res;
        }

        private static void BuildColumn(Transform arena, string name, Vector3 foot, Material baseMat, Material shaftMat, Material neonMat)
        {
            // foot.y is ground (0)
            Kit.Box(arena, name + "_Base", foot + new Vector3(0f, 0.275f, 0f), new Vector3(1.05f, 0.55f, 1.05f), baseMat, null, true);
            float shaftH = HallH - 1.05f; // 0.55 base + 0.5 cap
            Kit.Box(arena, name + "_Shaft", foot + new Vector3(0f, 0.55f + shaftH * 0.5f, 0f), new Vector3(0.72f, shaftH, 0.72f), shaftMat, null, true);
            Kit.Box(arena, name + "_Band", foot + new Vector3(0f, 2.45f, 0f), new Vector3(0.79f, 0.14f, 0.79f), neonMat, null, false);
            Kit.Box(arena, name + "_Cap", foot + new Vector3(0f, HallH - 0.25f, 0f), new Vector3(1.0f, 0.5f, 1.0f), baseMat, null, false);
        }

        private static void BuildEdge(Transform arena, string name, Vector3 edgeCenter, bool alongZ, bool open, float h,
            Material full, Material pier, Material trim, Material baseboard)
        {
            // alongZ == true: wall plane is X = const, wall runs along Z.
            // Every segment spans exactly one cell (Cell) so adjacent faces never overlap; corner posts seal joints.
            Quaternion rot = alongZ ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
            Vector3 sX = alongZ ? Vector3.forward : Vector3.right;
            Vector3 sY = Vector3.up;
            float top = h + 0.06f; // sink slightly into the ceiling slab
            if (!open)
            {
                Kit.NoClimb(Kit.Box(arena, name, edgeCenter + sY * (top * 0.5f), new Vector3(Cell, top, WallT), full, rot, true));
                Kit.Box(arena, name + "_base", edgeCenter + sY * 0.09f, new Vector3(Cell, 0.18f, WallT + 0.05f), baseboard, rot, false);
                return;
            }
            // Full-width lintel above the doorway (from DoorH to wall height): no holes above doors/piers.
            float lintelH = top - DoorH;
            // Same world-space wallpaper density/phase as the full wall so the panel above each
            // doorway never reads as a different texture.
            var lintelMat = WallpaperPanel("lintel", Cell, lintelH);
            Kit.NoClimb(Kit.Box(arena, name + "_lintel", edgeCenter + sY * (DoorH + lintelH * 0.5f), new Vector3(Cell, lintelH, WallT), lintelMat, rot, true));
            // Piers from exact cell edges to the exact doorway edges; slightly recessed so overlap with lintel never z-fights.
            float pierW = (Cell - DoorW) * 0.5f;
            float pierC = (Cell + DoorW) * 0.25f;
            float pierH = DoorH + 0.05f;
            for (int s = -1; s <= 1; s += 2)
            {
                Kit.NoClimb(Kit.Box(arena, name + (s < 0 ? "_pL" : "_pR"), edgeCenter + sX * (s * pierC) + sY * (pierH * 0.5f),
                    new Vector3(pierW, pierH, WallT - 0.02f), pier, rot, true));
                Kit.Box(arena, name + (s < 0 ? "_bL" : "_bR"), edgeCenter + sX * (s * pierC) + sY * 0.09f,
                    new Vector3(pierW - 0.06f, 0.18f, WallT + 0.03f), baseboard, rot, false);
            }
            // Door frame trims. Every trim face is deliberately offset from the wall/lintel faces:
            // the side trims overlap the pier by 2 cm (no coplanar doorway face at x=±DoorW/2)
            // and the head trim hangs 3 cm below the lintel (no coplanar bottom face at y=DoorH),
            // so the room-transition frames cannot z-fight.
            float t = WallT + 0.08f;
            float trimW = 0.16f;
            float trimInset = 0.02f;
            float sideTrimH = DoorH - 0.01f;
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(arena, name + "_trim", edgeCenter + sX * (s * (DoorW * 0.5f - trimInset + trimW * 0.5f)) + sY * (sideTrimH * 0.5f),
                    new Vector3(trimW, sideTrimH, t), trim, rot, false);
            // 1.5 cm prouder than the side trims and 1 cm narrower than their outer span, so the
            // corner overlap hides both end/top faces and leaves no coplanar faces either.
            Kit.Box(arena, name + "_trimT", edgeCenter + sY * (DoorH - 0.03f + trimW * 0.5f),
                new Vector3(DoorW + trimW * 2f - trimInset * 2f - 0.02f, trimW, t + 0.03f), trim, rot, false);
        }

        private static StageEnv BuildEnv()
        {
            var env = StageEnv.Day("#3a3216", "#6b5d28", "#8f7d39", new Color(0.46f, 0.40f, 0.22f), 0f);
            env.sunEnabled = false;
            env.moonEnabled = false;
            env.fog = true;
            env.fogExponential = false;
            env.fogStart = 9f;
            env.fogEnd = 58f;
            env.fogColor = new Color(0.42f, 0.36f, 0.16f);
            env.solidBackground = true;
            env.backgroundColor = new Color(0.07f, 0.06f, 0.025f);
            env.timeOfDay = 12f;
            return env;
        }
    }
}

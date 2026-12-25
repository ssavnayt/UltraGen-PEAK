using System.Collections.Generic;
using System.Reflection;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Rendering;

namespace UltraGen
{
    /// <summary>
    /// "The floor is lava": an office complex with 3-5 corridor turns, side rooms with
    /// 7 checkpoints and gates (all required before the finish), sparse small safe islands,
    /// loot crates and rescue stairs. Every 19 s all floors turn to lava for 9 s (first event
    /// after 11 s); lava burns like vanilla lava (Hot + Injury, upward bounce, extra drag) with
    /// fire 2x HP damage. Items resting on the active lava are incinerated ("Сожжено").
    /// </summary>
    public class LavaStageRuntime : UltraStageRuntime
    {
        public List<Renderer> floors = new List<Renderer>();
        public List<Material> original = new List<Material>();
        public Material lavaMat;
        public float eventLength = 9f;
        public float firstDelay = 11f;
        public float betweenEvents = 19f;
        public float damageCooldown = 1.75f;
        public float floorSafeCenterY = 1.40f;
        public float heatInterval = 0.5f;
        public float heatPerTick = 0.03f;
        public List<Rect> lavaZones = new List<Rect>();
        public float minX = -14f, maxX = 14f, minZ = -10f, maxZ = 152f;
        public List<GameObject> rescueStairs = new List<GameObject>();
        public List<Light> lavaLights = new List<Light>();
        public List<GameObject> gates = new List<GameObject>();
        public List<Vector3> gatePoints = new List<Vector3>();
        public Vector3[] checkpointPositions = new Vector3[0];
        public float checkpointMatchRadius = 6f;
        public bool[] checkpointsReached = new bool[0];
        public bool[] gatesOpened = new bool[0];

        private System.Random _rng;
        private float _nextEventAt;
        private float _eventEndAt;
        private bool _active;
        private float _lastDamageAt = -99f;
        private float _lastHeatAt = -99f;
        private float _nextCookAt;
        private int _cookedTotal;
        private AudioSource _lavaAudio;
        private static bool _cookWarned;
        private static bool _forceLookup;
        private static System.Reflection.MethodInfo _miCharAddForce;

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            _nextEventAt = Time.time + firstDelay;
            _eventEndAt = 0f;
            _active = false;
            _lastDamageAt = -99f;
            _lastHeatAt = -99f;
            _nextCookAt = 0f;
            _cookedTotal = 0;
            if (_lavaAudio == null) _lavaAudio = AssetLib.CreateLoop(gameObject, "sfx_lava_loop.wav", 0.16f);
            if (_lavaAudio != null && !_lavaAudio.isPlaying) _lavaAudio.Play();
            int cpCount = checkpointPositions != null ? checkpointPositions.Length : 0;
            checkpointsReached = new bool[cpCount];
            int gateCount = gates != null ? gates.Count : 0;
            gatesOpened = new bool[gateCount];
            for (int i = 0; i < gateCount; i++)
            {
                if (gates[i] != null) gates[i].SetActive(true);
            }
            int sd = (controller != null && controller.Plan != null ? controller.Plan.Seed : 12345) + 777 + (controller != null ? controller.StageIndex : 0) * 131;
            _rng = new System.Random(sd);
            if (_lavaAudio != null) { try { _lavaAudio.Stop(); } catch { } }
            DeactivateRescueStairs();
            RestoreFloors();
            SetLights(false);
            ResetLavaAnim();
        }

        public override void OnNetEvent(byte type, int a, int b)
        {
            if (type == 23)
            {
                if (controller != null && controller.IsHostAuthority)
                    OpenGate(a, true, true);
                return;
            }
            if (type != 1) return;
            OpenGate(a, false, true);
        }

        public override void OnCheckpointReached(Vector3 pos, string label)
        {
            if (checkpointPositions == null || checkpointPositions.Length == 0) return;
            float r2 = checkpointMatchRadius * checkpointMatchRadius;
            int best = -1;
            float bestD = r2;
            for (int i = 0; i < checkpointPositions.Length; i++)
            {
                float dx = pos.x - checkpointPositions[i].x;
                float dz = pos.z - checkpointPositions[i].z;
                float d2 = dx * dx + dz * dz;
                if (d2 <= bestD) { bestD = d2; best = i; }
            }
            if (best < 0) return;
            if (checkpointsReached == null || checkpointsReached.Length < checkpointPositions.Length)
                checkpointsReached = new bool[checkpointPositions.Length];
            checkpointsReached[best] = true;
            // Gates open in order: gate i requires checkpoint i AND every earlier checkpoint.
            int n = Mathf.Min(gates != null ? gates.Count : 0, checkpointsReached.Length);
            for (int i = 0; i < n; i++)
            {
                if (gatesOpened != null && i < gatesOpened.Length && gatesOpened[i]) continue;
                bool prefixReached = true;
                for (int k = 0; k <= i; k++) if (!checkpointsReached[k]) { prefixReached = false; break; }
                if (!prefixReached) break;
                OpenGate(i, true, false);
            }
        }

        private void OpenGate(int idx, bool broadcast, bool fromNet)
        {
            if (gates == null || idx < 0 || idx >= gates.Count) return;
            if (checkpointsReached == null || checkpointsReached.Length <= idx)
                checkpointsReached = new bool[Mathf.Max(idx + 1, checkpointPositions != null ? checkpointPositions.Length : 0)];
            checkpointsReached[idx] = true;
            if (gatesOpened != null && idx < gatesOpened.Length)
            {
                if (gatesOpened[idx]) return;
                gatesOpened[idx] = true;
            }
            if (gates[idx] != null) gates[idx].SetActive(false);
            try
            {
                if (gatePoints != null && idx < gatePoints.Count)
                {
                    Vector3 gp = gatePoints[idx];
                    UltraVfx.Burst(gp + Vector3.up * 2.2f, new Color(1f, 0.55f, 0.18f), 26, 3.6f, 1.0f);
                    if (!fromNet && controller != null)
                        controller.Toast("Чекпоинт " + (idx + 1) + "/" + Mathf.Max(gates.Count, checkpointPositions != null ? checkpointPositions.Length : 0) + " · ворота открыты!", new Color(0.55f, 1f, 0.62f));
                }
            }
            catch { }
            if (broadcast && controller != null)
            {
                try { controller.NetStageEvent((byte)(controller.IsHostAuthority ? 1 : 23), idx, 0); } catch { }
            }
        }

        public override void OnStageEnd()
        {
            base.OnStageEnd();
            DeactivateRescueStairs();
            RestoreFloors();
            SetLights(false);
            ResetLavaAnim();
        }

        private void DeactivateRescueStairs()
        {
            if (rescueStairs == null) return;
            for (int i = 0; i < rescueStairs.Count; i++)
                if (rescueStairs[i] != null) rescueStairs[i].SetActive(false);
        }

        private void SpawnRescueStairs()
        {
            DeactivateRescueStairs();
            if (rescueStairs == null || rescueStairs.Count == 0) return;
            if (_rng == null) _rng = new System.Random(777);
            int count = Mathf.Min(rescueStairs.Count, 2 + (_rng.Next(2)));
            count = Mathf.Min(count, Mathf.Max(1, rescueStairs.Count - 1));
            for (int n = 0; n < count; n++)
            {
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    int idx = _rng.Next(rescueStairs.Count);
                    var go = rescueStairs[idx];
                    if (go != null && !go.activeSelf) { go.SetActive(true); break; }
                }
            }
        }

        private void RestoreFloors()
        {
            if (floors == null || original == null) return;
            for (int i = 0; i < floors.Count && i < original.Count; i++)
                if (floors[i] != null && original[i] != null) floors[i].sharedMaterial = original[i];
        }

        private void SetLavaFloors()
        {
            if (floors == null || lavaMat == null) return;
            for (int i = 0; i < floors.Count; i++)
                if (floors[i] != null) floors[i].sharedMaterial = lavaMat;
        }

        private void SetLights(bool on)
        {
            if (lavaLights == null) return;
            for (int i = 0; i < lavaLights.Count; i++)
            {
                var l = lavaLights[i];
                if (l == null) continue;
                l.enabled = on;
                l.intensity = on ? 1.3f : 0f;
            }
        }

        private void ResetLavaAnim()
        {
            if (lavaMat != null)
            {
                try { lavaMat.mainTextureOffset = Vector2.zero; } catch { }
            }
        }

        private void AnimateLava(float now)
        {
            if (lavaMat != null)
            {
                float ox = Mathf.Repeat(now * 0.055f, 1f);
                float oy = Mathf.Repeat(now * 0.032f, 1f);
                try { lavaMat.mainTextureOffset = new Vector2(ox, oy); } catch { }
            }
            if (lavaLights != null)
            {
                for (int i = 0; i < lavaLights.Count; i++)
                {
                    var l = lavaLights[i];
                    if (l == null) continue;
                    l.intensity = 1.25f + 0.35f * Mathf.Sin(now * 6.2f + i * 0.8f);
                }
            }
        }

        private void StartEvent(float now)
        {
            _active = true;
            _eventEndAt = now + eventLength;
            SetLavaFloors();
            SpawnRescueStairs();
            SetLights(true);
            try { GUIManager.instance.TheLavaRises(); } catch { }
            try { controller.Toast("ПОЛ — ЭТО ЛАВА! " + Mathf.RoundToInt(eventLength) + " секунд! Забирайся на столы, ящики и лестницы.", new Color(1f, 0.45f, 0.12f)); } catch { }
        }

        private void EndEvent(float now)
        {
            _active = false;
            _nextEventAt = now + betweenEvents;
            DeactivateRescueStairs();
            RestoreFloors();
            SetLights(false);
            ResetLavaAnim();
            try { controller.Toast("Лава остыла. Можно идти по полу.", new Color(0.6f, 1f, 0.65f)); } catch { }
        }

        private bool InLavaZone(Vector3 p)
        {
            if (lavaZones == null || lavaZones.Count == 0) return true;
            Vector2 xz = new Vector2(p.x, p.z);
            for (int i = 0; i < lavaZones.Count; i++)
                if (lavaZones[i].Contains(xz)) return true;
            return false;
        }

        private static bool IsHostNow()
        {
            try { return !PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || PhotonNetwork.IsMasterClient; }
            catch { return true; }
        }

        /// <summary>
        /// Host-only, synced to all clients: every cookable item resting on the floor of a cell that is
        /// currently lava is set to cooked amount 4 ("Сожжено" / COOKED_INCINERATED). Items on desks,
        /// decks, crates and islands are above the floor check and stay untouched.
        /// </summary>
        private void CookItemsOnLava(float now)
        {
            if (now < _nextCookAt) return;
            _nextCookAt = now + 0.25f;
            if (!IsHostNow()) return;
            try
            {
                var list = Item.ALL_ACTIVE_ITEMS;
                if (list == null || list.Count == 0) return;
                bool inRealRoom = false;
                try { inRealRoom = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode; } catch { inRealRoom = false; }
                int cooked = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    var item = list[i];
                    if (item == null) continue;
                    if (item.itemState != ItemState.Ground) continue;
                    var cooking = item.cooking;
                    if (cooking == null || !cooking.canBeCooked) continue;
                    Vector3 p = item.Center();
                    if (p.y > 0.65f || p.y < -0.25f) continue; // floor-level items only
                    if (!InLavaZone(p)) continue;
                    int cur = 0;
                    try
                    {
                        var d = item.GetData<IntItemData>(DataEntryKey.CookedAmount);
                        if (d != null) cur = d.Value;
                    }
                    catch { }
                    if (cur >= 4) continue; // already incinerated
                    if (inRealRoom && item.photonView != null)
                        item.photonView.RPC("SetCookedAmountRPC", RpcTarget.All, 4);
                    else
                        item.SetCookedAmountRPC(4);
                    cooked++;
                }
                if (cooked > 0) _cookedTotal += cooked;
            }
            catch (System.Exception e)
            {
                if (!_cookWarned)
                {
                    _cookWarned = true;
                    Plugin.Log?.LogWarning("[LavaFloor] cook active-lava items: " + e.Message);
                }
            }
        }

        private void Update()
        {
            if (!IsCurrent || controller == null) return;
            float now = Time.time;
            if (!_active)
            {
                // No pre-warning toast/sound: the floor simply turns to lava at _nextEventAt
                // (StartEvent still calls GUIManager.instance.TheLavaRises()).
                if (now >= _nextEventAt) StartEvent(now);
            }
            else
            {
                AnimateLava(now);
                CookItemsOnLava(now);
                if (now >= _eventEndAt) EndEvent(now);
            }

            if (!_active) return;
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead) return;
            Vector3 p = c.Center;
            if (p.x < minX || p.x > maxX || p.z < minZ || p.z > maxZ) return;
            if (!InLavaZone(p)) return;
            // On the floor: torso center is low (~1.15). On desks/islands/decks/crates it is above the threshold.
            if (p.y >= floorSafeCenterY) return;

            // Burn like vanilla Lava.cs: continuous heat (Hot), upward force, extra drag and forced air state.
            ApplyVanillaLavaPhysics(c);
            if (now - _lastHeatAt >= heatInterval)
            {
                _lastHeatAt = now;
                try { float h0 = c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hot); c.refs.afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Hot, Mathf.Clamp01(h0 + heatPerTick), true); } catch { }
            }
            if (now - _lastDamageAt < damageCooldown) return;
            _lastDamageAt = now;
            const float totalTick = 0.22f;
            int hp = Mathf.RoundToInt(totalTick / 3f * 100f);
            controller.DamageLavaSplit(c, totalTick, "Пол — это лава! Огонь ×2 + −" + hp + " HP");
        }

        private static void ApplyVanillaLavaPhysics(Character c)
        {
            try
            {
                c.data.sinceGrounded = 0f;
                c.refs.movement.ApplyExtraDrag(0.8f, true);
            }
            catch { }
            try
            {
                if (!_forceLookup)
                {
                    _forceLookup = true;
                    _miCharAddForce = typeof(Character).GetMethod("AddForce",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        null, new[] { typeof(Vector3), typeof(float), typeof(float) }, null);
                }
                if (_miCharAddForce != null)
                    _miCharAddForce.Invoke(c, new object[] { Vector3.up * 80f, 0.5f, 1f });
            }
            catch { }
        }
    }

    public static class LavaFloorStage
    {
        private const float C = 5f;          // grid cell size (corridor is 2 cells = 10 m wide)
        private const float H = 4.7f;        // wall/ceiling height
        private const float WallT = 0.4f;
        private const float Top = 0.78f;     // safe furniture top height
        private const int RequiredCheckpointRooms = 7;

        private class StepInfo
        {
            public Vector2Int p;             // "left" corridor cell (walker position)
            public Vector2Int right;         // right vector of current heading
            public Vector2Int dir;           // heading
            public Vector3 center;           // corridor centerline point at floor level
            public float yaw;                // rotation mapping local +Z to heading
        }

        private class RoomInfo
        {
            public int stepIndex;
            public int side;
            public Vector3 center;
            public Vector3 dirW;
            public Vector3 sideW;
            public float yaw;
            public bool checkpoint;
            public int cpIndex;
        }

        private class Prop
        {
            public Vector3 pos;
            public float radius;
        }

        private static long Key(int x, int z) => ((long)(x + 2048) << 16) | (uint)(z + 2048);
        private static Vector3 CellCenter(Vector2Int c) => new Vector3((c.x + 0.5f) * C, 0f, (c.y + 0.5f) * C);
        private static Vector3 Flat(Vector2Int v) => new Vector3(v.x, 0f, v.y);

        private static Material BuildLavaMaterial()
        {
            var tex = Kit.TexLava();
            var m = Kit.Lit("lav_event_lava", Color.white, tex, 0.32f, 0f, new Color(1f, 0.45f, 0.1f) * 1.8f, new Vector2(4f, 4f));
            try
            {
                if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", tex);
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", new Color(1f, 0.42f, 0.08f) * 2.2f);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                m.mainTextureOffset = Vector2.zero;
            }
            catch { }
            return m;
        }

        public static StageResult Build(Transform root, RunPlan plan, int stageIndex, int seed)
        {
            var env = new StageEnv
            {
                ambient = new Color(0.48f, 0.31f, 0.22f),
                fog = true,
                fogExponential = false,
                fogColor = new Color(0.22f, 0.10f, 0.06f),
                fogStart = 28f,
                fogEnd = 135f,
                sunColor = new Color(1f, 0.62f, 0.38f),
                sunIntensity = 0.45f,
                sunEnabled = false,
                moonEnabled = false,
                skyTop = new Color(0.08f, 0.04f, 0.03f),
                skyMid = new Color(0.18f, 0.08f, 0.04f),
                skyBottom = new Color(0.35f, 0.14f, 0.06f),
                timeOfDay = 12f,
                solidBackground = true,
                backgroundColor = new Color(0.035f, 0.018f, 0.012f)
            };
            var res = new StageResult { env = env };
            var rng = new System.Random(seed + 4242);

            var carpet = Kit.Lit("lav_office_carpet", new Color(0.42f, 0.36f, 0.31f), Kit.TexCarpet(), 0.05f, 0f, null, new Vector2(3f, 3f));
            var wallMat = Kit.Lit("lav_office_wall", new Color(0.55f, 0.49f, 0.42f), Kit.TexWallpaper(), 0.06f, 0f, null, new Vector2(8f, 2f));
            var ceilMat = Kit.Lit("lav_office_ceil", new Color(0.38f, 0.35f, 0.33f), Kit.TexCeilingTile(), 0.05f, 0f, null, new Vector2(5f, 5f));
            var trimMat = Kit.Solid("lav_trim", "#5b4a3b", 0.12f);
            var metal = Kit.Lit("lav_metal", new Color(0.48f, 0.50f, 0.53f), Kit.TexMetalPlate(), 0.25f, 0.55f, null, new Vector2(2f, 2f));
            var wood = Kit.Lit("lav_wood", new Color(0.52f, 0.36f, 0.20f), null, 0.18f, 0.05f);
            var deskMat = Kit.Lit("lav_desk", new Color(0.66f, 0.54f, 0.37f), null, 0.18f, 0.02f);
            var plantMat = Kit.Lit("lav_plant", new Color(0.16f, 0.42f, 0.16f), null, 0.02f);
            var potMat = Kit.Solid("lav_pot", "#70452b", 0.15f);
            var lightMat = Kit.Emissive("lav_light", new Color(1f, 0.88f, 0.68f), 2.0f);
            var warningMat = Kit.Emissive("lav_warning", new Color(1f, 0.25f, 0.08f), 2.2f);
            var signBg = Kit.Solid("lav_signbg", "#2a0b06", 0.2f);
            var hintBg = Kit.Solid("lav_hintbg", "#1a1210", 0.2f);
            var cpPadMat = Kit.Lit("lav_cppad", Color.white, Kit.TexChecker(StageEnv.Hex("#3fbf6f"), StageEnv.Hex("#e6f5ea"), 8), 0.1f, 0f, null, new Vector2(2f, 2f));
            var finPadMat = Kit.Lit("lav_finpad", Color.white, Kit.TexChecker(StageEnv.Hex("#d9b23a"), StageEnv.Hex("#3a3427"), 8), 0.15f, 0f, null, new Vector2(3f, 3f));
            var paperMat = Kit.Solid("lav_paper", "#e7e0c8", 0.05f);
            var stepMat = Kit.Lit("lav_rescue_step", new Color(0.30f, 0.42f, 0.30f), Kit.TexMetalPlate(), 0.25f, 0.4f, null, new Vector2(1f, 1f));
            var stepGlow = Kit.Emissive("lav_rescue_glow", new Color(0.35f, 1f, 0.55f), 1.4f);
            var lavaMat = BuildLavaMaterial();

            // ---------- 1. Layout: 2-cell wide corridor with 3-5 90-degree turns, longer route ----------
            var floorCells = new HashSet<long>();
            var cellList = new List<Vector2Int>();
            void AddCell(Vector2Int c)
            {
                if (floorCells.Add(Key(c.x, c.y))) cellList.Add(c);
            }

            var steps = new List<StepInfo>();
            var turnFlags = new List<int>();
            Vector2Int p = new Vector2Int(-1, -5);
            Vector2Int dir = new Vector2Int(0, 1);
            int turnsCount = 3 + rng.Next(3);                  // iteration 5: 3-5 turns (was 1-3)
            bool turnRight = rng.Next(2) == 0;
            var legLengths = new List<int>();
            for (int i = 0; i <= turnsCount; i++)
            {
                int lo = i == 0 ? 24 : (i == turnsCount ? 18 : 22);
                int span = i == 0 ? 9 : (i == turnsCount ? 8 : 11);
                legLengths.Add(lo + rng.Next(span));
            }

            void WalkLeg(int count, int endTurn)
            {
                for (int i = 0; i < count; i++)
                {
                    Vector2Int right = new Vector2Int(dir.y, -dir.x);
                    AddCell(p);
                    AddCell(p + right);
                    Vector3 center = (CellCenter(p) + CellCenter(p + right)) * 0.5f;
                    float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
                    steps.Add(new StepInfo { p = p, right = right, dir = dir, center = center, yaw = yaw });
                    bool last = i == count - 1;
                    if (last && endTurn != 0)
                    {
                        dir = endTurn > 0 ? new Vector2Int(dir.y, -dir.x) : new Vector2Int(-dir.y, dir.x);
                        Vector2Int nr = new Vector2Int(dir.y, -dir.x);
                        AddCell(p + nr);
                        turnFlags.Add(steps.Count - 1);
                    }
                    p += dir;
                }
            }

            WalkLeg(3, 0);                                    // padding behind spawn
            for (int i = 0; i < legLengths.Count; i++)
            {
                bool endTurn = i < turnsCount;
                WalkLeg(legLengths[i], endTurn ? (turnRight ? 1 : -1) : 0);
                // Alternate turn directions: the route progresses as a random staircase and never crosses itself.
                if (endTurn) turnRight = !turnRight;
            }

            bool NearTurn(int idx, int margin)
            {
                for (int i = 0; i < turnFlags.Count; i++)
                    if (Mathf.Abs(idx - turnFlags[i]) <= margin) return true;
                return false;
            }

            // ---------- 2. Side rooms (4 cells = 10x10 m each); iteration 7: 7 checkpoint rooms ----------
            var rooms = new List<RoomInfo>();
            bool TryPlaceRoom(int idx, int side, out RoomInfo room)
            {
                room = null;
                if (idx < 4 || idx + 1 >= steps.Count - 6) return false;
                if (NearTurn(idx, 2) || NearTurn(idx + 1, 2)) return false;
                var a = steps[idx];
                var b = steps[idx + 1];
                if (a.dir != b.dir) return false;
                for (int i = 0; i < rooms.Count; i++)
                    if (Mathf.Abs(rooms[i].stepIndex - idx) < 5) return false;
                Vector2Int sv = a.right * side;
                Vector2Int sideA = side > 0 ? a.p + a.right : a.p;
                Vector2Int sideB = side > 0 ? b.p + b.right : b.p;
                Vector2Int[] cells =
                {
                    sideA + sv, sideA + sv * 2,
                    sideB + sv, sideB + sv * 2
                };
                for (int i = 0; i < cells.Length; i++)
                    if (floorCells.Contains(Key(cells[i].x, cells[i].y))) return false;
                Vector3 dirW = Flat(a.dir);
                Vector3 sideW = Flat(a.right) * side;
                Vector3 center = a.center + dirW * (C * 0.5f) + sideW * (C * 2f);
                room = new RoomInfo
                {
                    stepIndex = idx,
                    side = side,
                    center = new Vector3(center.x, 0f, center.z),
                    dirW = dirW,
                    sideW = sideW,
                    yaw = a.yaw
                };
                for (int i = 0; i < cells.Length; i++) AddCell(cells[i]);
                return true;
            }

            float[] roomFracs = { 0.06f, 0.18f, 0.30f, 0.42f, 0.54f, 0.66f, 0.78f, 0.90f };
            int usableLo = 5, usableHi = Mathf.Max(usableLo + 1, steps.Count - 10);
            for (int r = 0; r < roomFracs.Length && rooms.Count < RequiredCheckpointRooms; r++)
            {
                int target = usableLo + Mathf.RoundToInt(roomFracs[r] * (usableHi - usableLo));
                int wantSide = ((rooms.Count + r + (seed & 1)) % 2 == 0) ? 1 : -1;
                bool placed = false;
                for (int off = 0; off <= 24 && !placed; off++)
                {
                    int delta = (off % 2 == 0) ? off / 2 : -(off + 1) / 2;
                    for (int os = 0; os < 2 && !placed; os++)
                    {
                        RoomInfo rm;
                        if (TryPlaceRoom(target + delta, os == 0 ? wantSide : -wantSide, out rm))
                        {
                            rooms.Add(rm);
                            placed = true;
                        }
                    }
                }
            }
            // Fallback scan: guarantee all 7 checkpoint rooms exist.
            for (int idx = usableLo; idx < steps.Count - 6 && rooms.Count < RequiredCheckpointRooms; idx++)
            {
                for (int os = 0; os < 2 && rooms.Count < RequiredCheckpointRooms; os++)
                {
                    RoomInfo rm;
                    int wantSide = ((rooms.Count + os + (seed & 1)) % 2 == 0) ? 1 : -1;
                    if (TryPlaceRoom(idx, os == 0 ? wantSide : -wantSide, out rm)) rooms.Add(rm);
                }
            }
            if (rooms.Count < RequiredCheckpointRooms)
                Plugin.Log.LogError("[LavaFloor] only placed " + rooms.Count + "/" + RequiredCheckpointRooms + " checkpoint rooms (steps=" + steps.Count + ")");

            // All rooms are checkpoints, ordered along the route: checkpoint 1..7.
            rooms.Sort((a, b) => a.stepIndex.CompareTo(b.stepIndex));
            for (int i = 0; i < rooms.Count; i++)
            {
                rooms[i].checkpoint = true;
                rooms[i].cpIndex = i + 1;
            }

            // ---------- 3. Floors, ceilings and watertight walls for every cell ----------
            var floors = new List<Renderer>();
            var originals = new List<Material>();
            for (int i = 0; i < cellList.Count; i++)
            {
                Vector3 cc = CellCenter(cellList[i]);
                var f = Kit.Box(root, "OfficeFloor", cc + Vector3.down * 0.2f, new Vector3(C, 0.4f, C), carpet);
                floors.Add(f.GetComponent<Renderer>());
                originals.Add(carpet);
                Kit.Box(root, "OfficeCeiling", cc + Vector3.up * (H + 0.25f), new Vector3(C, 0.5f, C), ceilMat, null, false);
            }
            Vector2Int[] nbrs = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
            for (int i = 0; i < cellList.Count; i++)
            {
                Vector2Int c = cellList[i];
                Vector3 cc = CellCenter(c);
                for (int n = 0; n < 4; n++)
                {
                    Vector2Int d = nbrs[n];
                    if (floorCells.Contains(Key(c.x + d.x, c.y + d.y))) continue;
                    Vector3 wc = cc + new Vector3(d.x, 0f, d.y) * (C * 0.5f) + Vector3.up * (H * 0.5f);
                    if (d.x != 0)
                    {
                        var wgo = Kit.Box(root, "WallX", wc, new Vector3(WallT, H, C + 0.06f), wallMat);
                        Kit.NoClimb(wgo);
                    }
                    else
                    {
                        var wgo = Kit.Box(root, "WallZ", wc, new Vector3(C + 0.06f, H, WallT), wallMat);
                        Kit.NoClimb(wgo);
                    }
                }
            }
            // Framed 4 m doorways where side rooms meet the corridor. The corridor wall is not
            // omitted here (that left a raw 10 x 4.7 m hole); instead each doorway gets solid
            // wall returns, a header and a trim frame.
            for (int r = 0; r < rooms.Count; r++)
            {
                var rm = rooms[r];
                var ra = steps[rm.stepIndex];
                Vector3 portalCenter = ra.center + rm.dirW * (C * 0.5f) + rm.sideW * C;
                Quaternion pq = Quaternion.Euler(0f, rm.yaw, 0f);
                const float doorW = 4.0f;
                const float doorH = 3.2f;
                float span = C * 2f;
                float segLen = (span - doorW) * 0.5f;
                float segOff = doorW * 0.5f + segLen * 0.5f;
                var doorL = Kit.Box(root, "RoomDoorWallL", portalCenter - rm.dirW * segOff + Vector3.up * (H * 0.5f), new Vector3(WallT, H, segLen), wallMat, pq);
                var doorR = Kit.Box(root, "RoomDoorWallR", portalCenter + rm.dirW * segOff + Vector3.up * (H * 0.5f), new Vector3(WallT, H, segLen), wallMat, pq);
                float headH = H - doorH;
                var doorTop = Kit.Box(root, "RoomDoorHeader", portalCenter + Vector3.up * (doorH + headH * 0.5f), new Vector3(WallT, headH, doorW), wallMat, pq);
                Kit.NoClimb(doorL);
                Kit.NoClimb(doorR);
                Kit.NoClimb(doorTop);
                for (int ds = -1; ds <= 1; ds += 2)
                    Kit.Box(root, "RoomDoorTrimVert", portalCenter + rm.dirW * (ds * (doorW * 0.5f + 0.08f)) + Vector3.up * (doorH * 0.5f + 0.04f),
                        new Vector3(WallT + 0.14f, doorH + 0.08f, 0.22f), trimMat, pq, false);
                Kit.Box(root, "RoomDoorTrimTop", portalCenter + Vector3.up * (doorH + 0.1f),
                    new Vector3(WallT + 0.14f, 0.2f, doorW + 0.44f), trimMat, pq, false);
            }

            // ---------- 4. Props registry, step blocking, room interiors ----------
            var props = new List<Prop>();
            void Reg(Vector3 pos, float radius) { props.Add(new Prop { pos = new Vector3(pos.x, 0f, pos.z), radius = radius }); }
            bool Free(Vector3 pos, float radius, float gap = 0.5f)
            {
                for (int i = 0; i < props.Count; i++)
                {
                    float dx = pos.x - props[i].pos.x;
                    float dz = pos.z - props[i].pos.z;
                    float min = radius + props[i].radius + gap;
                    if (dx * dx + dz * dz < min * min) return false;
                }
                return true;
            }

            int finishStep = steps.Count - 3;
            var stepBlocked = new bool[steps.Count];
            void BlockRange(int a, int b)
            {
                for (int i = Mathf.Max(0, a); i <= Mathf.Min(steps.Count - 1, b); i++) stepBlocked[i] = true;
            }
            for (int t = 0; t < turnFlags.Count; t++)
            {
                BlockRange(turnFlags[t] - 2, turnFlags[t] + 3);
            }
            BlockRange(2, 2);          // spawn point itself
            BlockRange(finishStep - 2, steps.Count - 1);
            for (int i = 0; i < rooms.Count; i++)
            {
                BlockRange(rooms[i].stepIndex - 1, rooms[i].stepIndex + 2);
            }

            // Checkpoint gates: one barrier across the corridor after each checkpoint room.
            // They open in order only when the matching checkpoint (and all prior ones) is reached.
            var gateSteps = new int[rooms.Count];
            for (int i = 0; i < rooms.Count; i++)
            {
                int chosen = -1;
                int minCand = Mathf.Max(0, rooms[i].stepIndex + 3);
                for (int cand = minCand; cand < finishStep - 1; cand++)
                {
                    if (stepBlocked[cand] || NearTurn(cand, 2)) continue;
                    chosen = cand;
                    break;
                }
                if (chosen < 0)
                {
                    // Relax the turn margin first, then accept any free step after the room.
                    for (int cand = minCand; cand < finishStep - 1; cand++)
                    {
                        if (stepBlocked[cand]) continue;
                        chosen = cand;
                        break;
                    }
                }
                if (chosen < 0)
                {
                    chosen = Mathf.Clamp(minCand, 0, Mathf.Max(0, finishStep - 3));
                    Plugin.Log.LogWarning("[LavaFloor] gate fallback for checkpoint " + (i + 1) + " at step " + chosen + " (steps=" + steps.Count + ")");
                }
                gateSteps[i] = chosen;
                BlockRange(chosen - 1, chosen + 1);
            }
            for (int i = 1; i < gateSteps.Length; i++)
                if (gateSteps[i] <= gateSteps[i - 1])
                    Plugin.Log.LogError("[LavaFloor] gate order violation at " + i + ": " + gateSteps[i - 1] + " -> " + gateSteps[i]);

            var gateBarMat = Kit.Emissive("lav_gate_bar", new Color(1f, 0.25f, 0.08f), 2.4f);
            var gateFrameMat = Kit.Lit("lav_gate_frame", new Color(0.24f, 0.19f, 0.16f), Kit.TexMetalPlate(), 0.28f, 0.6f, null, new Vector2(1f, 1f));
            var gateSignBg = Kit.Solid("lav_gate_signbg", "#2a0b06", 0.2f);
            var gates = new List<GameObject>();
            var gatePoints = new List<Vector3>();
            var cpPositions = new List<Vector3>();

            // room interiors (checkpoint decks + furniture)
            for (int i = 0; i < rooms.Count; i++)
            {
                var rm = rooms[i];
                Vector3 dirW = rm.dirW, sideW = rm.sideW;
                Vector3 RPos(float along, float lateral, float y) => rm.center + dirW * along + sideW * lateral + Vector3.up * y;
                Quaternion q = Quaternion.Euler(0f, rm.yaw, 0f);

                // desk against the back wall (long axis along the corridor direction)
                Vector3 deskPos = RPos(2.3f, 3.95f, 0.72f);
                Kit.Box(root, "RoomDesk", deskPos, new Vector3(1.15f, 0.12f, 2.4f), deskMat, q);
                for (int lx = -1; lx <= 1; lx += 2)
                    for (int lz = -1; lz <= 1; lz += 2)
                    {
                        Vector3 lp = RPos(2.3f + lz * 0.95f, 3.95f + lx * 0.42f, 0.36f);
                        Kit.Box(root, "RoomDeskLeg", lp, new Vector3(0.1f, 0.72f, 0.1f), wood, q, false);
                    }
                Reg(deskPos, 1.45f);

                if (rm.checkpoint)
                {
                    const float deckSize = 3.4f;
                    Vector3 deckPos = RPos(-2.8f, 2.25f, Top * 0.5f);
                    Kit.Box(root, "CpDeck", deckPos, new Vector3(deckSize, Top, deckSize), wood);
                    Reg(deckPos, 2.5f);
                    Kit.Box(root, "CpPad", RPos(-2.8f, 2.25f, Top + 0.03f), new Vector3(3.1f, 0.06f, 3.1f), cpPadMat, q, false);
                    Vector3 cpSpawn = RPos(-2.8f, 2.25f, Top + 0.15f);
                    var cpTrig = Kit.TriggerBox(root, "MidCheckpoint", RPos(-2.8f, 2.25f, Top + 0.95f), new Vector3(4.5f, 2.6f, 4.5f));
                    var cp = cpTrig.AddComponent<UltraCheckpoint>();
                    cp.respawnPoint = cpSpawn;
                    cp.yaw = rm.yaw;
                    cp.label = "Офисный чекпоинт " + rm.cpIndex + "/" + rooms.Count;
                    cpPositions.Add(cpSpawn);
                    // corner accent light so the checkpoint reads from the corridor
                    Kit.Box(root, "CpBeacon", RPos(-4.2f, 4.3f, 1.2f), new Vector3(0.14f, 2.4f, 0.14f), warningMat, q, false);
                    Kit.PointLight(root, RPos(-2.8f, 2.25f, 3.1f), new Color(0.45f, 1f, 0.6f), 1.0f, 9f, "CpLight");
                    Kit.Cylinder(root, "RoomPot", RPos(4.15f, 4.15f, 0.25f), 0.32f, 0.5f, potMat, null, false);
                    Kit.Sphere(root, "RoomPlant", RPos(4.15f, 4.15f, 0.85f), 0.8f, plantMat, null, false);
                }
                else
                {
                    Vector3 cabPos = RPos(-3.3f, 4.1f, 0.425f);
                    Kit.Box(root, "RoomCabinet", cabPos, new Vector3(1.1f, 0.85f, 1.25f), wood, q);
                    Kit.Box(root, "RoomCabinetTop", RPos(-3.3f, 4.1f, 0.87f), new Vector3(1.16f, 0.05f, 1.31f), trimMat, q, false);
                    Reg(cabPos, 1.1f);
                    Kit.Cylinder(root, "RoomPot", RPos(-4.15f, 3.95f, 0.25f), 0.32f, 0.5f, potMat, null, false);
                    Kit.Sphere(root, "RoomPlant", RPos(-4.15f, 3.95f, 0.85f), 0.8f, plantMat, null, false);
                }

                Kit.Box(root, "RoomLamp", RPos(0f, 0f, H - 0.08f), new Vector3(1.3f, 0.06f, 0.5f), lightMat, q, false);
                Kit.PointLight(root, RPos(0f, 0f, H - 0.85f), new Color(1f, 0.82f, 0.58f), 0.95f, 14f, "RoomLight");
                UltraVfx.Ambient(root, "LavaEmbers_" + i, RPos(0f, 0.3f, 2.1f), new Vector3(9f, 3.8f, 9f), new Color(1f, 0.48f, 0.16f), 8);
            }

            // Build all 7 checkpoint gates (solid collider sealed to walls/ceiling; removed when opened).
            for (int i = 0; i < rooms.Count; i++)
            {
                var gs = steps[gateSteps[i]];
                gates.Add(BuildCheckpointGate(root, i, rooms.Count, gs.center, gs.yaw, gateBarMat, gateFrameMat, gateSignBg));
                gatePoints.Add(new Vector3(gs.center.x, 0.2f, gs.center.z));
            }

            // ---------- 5. Spawn and finish ----------
            const int spawnStep = 2;
            var sp = steps[spawnStep];
            Vector3 spawnCenter = sp.center;
            Vector3 sDirW = Flat(sp.dir);
            float sYaw = sp.yaw;
            Vector3 spawnPoint = spawnCenter + Vector3.up * 0.15f;
            Reg(spawnCenter, 3.5f);

            var fstep = steps[finishStep];
            Vector3 finishCenter = fstep.center;
            Vector3 fDirW = Flat(fstep.dir);
            Vector3 fRightW = Flat(fstep.right);
            float fYaw = fstep.yaw;
            Quaternion fq = Quaternion.Euler(0f, fYaw, 0f);
            const float finDeckTop = Top;
            Kit.Box(root, "FinishDeck", finishCenter + Vector3.up * (finDeckTop * 0.5f), new Vector3(6.6f, finDeckTop, 6.6f), wood, fq);
            Reg(finishCenter, 4.7f);
            Kit.Box(root, "FinishPad", finishCenter + Vector3.up * (finDeckTop + 0.03f), new Vector3(6.0f, 0.06f, 6.0f), finPadMat, fq, false);
            Vector3 archPos = finishCenter + fDirW * 3.6f;
            Kit.Box(root, "FinishArchL", archPos - fRightW * 3.9f + Vector3.up * 2.0f, new Vector3(0.5f, 4.0f, 0.5f), trimMat, fq);
            Kit.Box(root, "FinishArchR", archPos + fRightW * 3.9f + Vector3.up * 2.0f, new Vector3(0.5f, 4.0f, 0.5f), trimMat, fq);
            Kit.Box(root, "FinishArchTop", archPos + Vector3.up * 4.3f, new Vector3(8.6f, 0.62f, 0.5f), warningMat, fq, false);
            // Near face (readable when approaching along travel direction) uses yaw fYaw, far face fYaw+180.
            Kit.Text(root, "FinishTextNear", "ВЫХОД · ЗАЖГИ КОСТЁР", archPos - fDirW * 0.29f + Vector3.up * 4.3f, Quaternion.Euler(0f, fYaw, 0f), 0.052f, new Color(0.15f, 0.06f, 0.02f), 64);
            Kit.Text(root, "FinishTextFar", "ВЫХОД · ЗАЖГИ КОСТЁР", archPos + fDirW * 0.29f + Vector3.up * 4.3f, Quaternion.Euler(0f, fYaw + 180f, 0f), 0.052f, new Color(0.15f, 0.06f, 0.02f), 64);
            Kit.PointLight(root, finishCenter + Vector3.up * 3.2f, new Color(1f, 0.8f, 0.5f), 1.5f, 18f, "FinishLight");
            // Ancient statue at the finish deck, beside the campfire.
            Vector3 statuePos = finishCenter - fDirW * 2.05f - fRightW * 2.05f + Vector3.up * finDeckTop;
            Kit.AncientStatue(root, "FinishAncientStatue", statuePos, 0.85f, fYaw + 180f);

            // ---------- 6. Loot crates (isotonic drinks / red apples) ----------
            const float crateSize = 1.15f;
            int crateCount = 0;
            int crateSide = (seed & 1) == 0 ? -1 : 1;
            int lastCrateStep = -99;
            for (int i = 6; i < finishStep - 1; i++)
            {
                if (i - lastCrateStep < 7) continue;
                if (stepBlocked[i] || NearTurn(i, 2)) continue;
                var s = steps[i];
                Vector3 rw = Flat(s.right);
                Vector3 basePos = s.center + rw * (crateSide * 3.7f);
                if (!Free(basePos, 0.95f, 0.5f)) continue;
                crateCount++;
                float crateYaw = s.yaw - crateSide * 90f;
                Vector3 crateCenter = basePos + Vector3.up * (crateSize * 0.5f);
                Transform lidPivot; Renderer lidR;
                var crate = CrateKit.Create(root, "LavaCrate_" + crateCount, crateCenter, crateSize, crateYaw, true, out lidPivot, out lidR);
                var oc = crate.AddComponent<UltraOpenCrate>();
                oc.timeToOpen = 5.5f;
                oc.lootKind = LootKind.LavaLoot;
                oc.lootCountMin = 1;
                oc.lootCountMax = 2;
                oc.label = "Открыть ящик";
                Vector3 lootOffset = Quaternion.Euler(0f, crateYaw, 0f) * new Vector3(0f, -crateSize * 0.5f + 0.18f, crateSize + 0.05f);
                oc.Bind(crateCount, lidPivot, lidR, lootOffset);
                Reg(basePos, 0.95f);
                lastCrateStep = i;
                crateSide = -crateSide;
            }

            // ---------- 7. Sparse small safe islands (~40 m apart, alternating sides, none right of spawn) ----------
            int islandCount = 0;
            int islandSide = (seed & 1) == 0 ? -1 : 1;
            int lastIslandStep = -99;
            for (int i = 8; i < finishStep - 1; i++)
            {
                if (i - lastIslandStep < 8) continue;
                if (stepBlocked[i] || NearTurn(i, 1)) continue;
                var s = steps[i];
                Vector3 rw = Flat(s.right);
                Vector3 pos = s.center + rw * (islandSide * 1.95f);
                if (!Free(pos, 1.0f, 0.45f)) continue;
                BuildIsland(root, islandCount, pos, s.yaw, islandCount % 3, deskMat, wood, trimMat, metal, paperMat, rng);
                Reg(pos, 1.0f);
                lastIslandStep = i;
                islandSide = -islandSide;
                islandCount++;
            }

            // ---------- 8. Rescue staircases (hidden until lava, 2-3 activated per event) ----------
            var rescueList = new List<GameObject>();
            float[] rescueFracs = { 0.10f, 0.26f, 0.42f, 0.58f, 0.74f, 0.90f };
            for (int r = 0; r < rescueFracs.Length; r++)
            {
                int target = 5 + Mathf.RoundToInt(rescueFracs[r] * Mathf.Max(1, finishStep - 11));
                bool placed = false;
                for (int off = 0; off <= 6 && !placed; off++)
                {
                    for (int os = 0; os < 2 && !placed; os++)
                    {
                        int idx = target + ((off % 2 == 0) ? off / 2 : -(off + 1) / 2);
                        if (idx < 4 || idx >= finishStep - 1) continue;
                        if (stepBlocked[idx] || NearTurn(idx, 2)) continue;
                        var s = steps[idx];
                        Vector3 rw = Flat(s.right);
                        int sside = ((r + os) % 2 == 0) ? 1 : -1;
                        Vector3 anchor = s.center + rw * (sside * 3.15f);
                        if (!Free(anchor, 2.25f, 0.2f)) continue;
                        var grp = BuildRescueStairs(root, "RescueStairs_" + rescueList.Count, anchor, s.yaw, stepMat, stepGlow, trimMat);
                        grp.SetActive(false);
                        rescueList.Add(grp);
                        Reg(anchor, 2.25f);
                        placed = true;
                    }
                }
            }

            // ---------- 9. Ceiling lights and lava glow lights along the route ----------
            var lavaLights = new List<Light>();
            for (int i = 0; i < steps.Count; i++)
            {
                if (i % 4 == 0)
                {
                    var s = steps[i];
                    Kit.Box(root, "CeilLamp", s.center + Vector3.up * (H - 0.08f), new Vector3(0.95f, 0.06f, 0.95f), lightMat, Quaternion.Euler(0f, s.yaw, 0f), false);
                    Kit.PointLight(root, s.center + Vector3.up * (H - 0.85f), new Color(1f, 0.86f, 0.62f), 1.05f, 15f, "OfficeLight");
                }
                if (i % 5 == 2)
                {
                    var s = steps[i];
                    var l = Kit.PointLight(root, s.center + Vector3.up * 1.05f, new Color(1f, 0.34f, 0.08f), 0f, 16f, "LavaGlow");
                    if (l != null) { l.enabled = false; lavaLights.Add(l); }
                }
            }

            // ---------- 10. Start signs ----------
            Vector3 signPos = spawnCenter + sDirW * 4.3f;
            Kit.Sign(root, "LavaWarning", signPos + Vector3.up * 3.35f, sYaw, 6.2f, 0.95f, signBg, "ПОЛ — ЭТО ЛАВА", new Color(1f, 0.32f, 0.12f), 0.07f, 0.14f);
            Kit.Sign(root, "StartHint", signPos + Vector3.up * 2.25f, sYaw, 7.4f, 2.0f, hintBg,
                "Пол становится лавой на 9 с — первый раз через 11 с, потом каждые 19 с!\nОгонь жжёт в 2 раза сильнее, чем отнимает HP. Спасайся на столы, ящики и лестницы.\n7 чекпоинтов в комнатах открывают ворота; без всех 7 финиш закрыт!\nНа активной лаве еда и предметы сгорают. В ящиках: 55% изотоник, 20% еда, 15% бинт/аптечка, 10% крюк/верёвка. Зажги костёр.",
                Color.white, 0.020f, 0.08f);

            // ---------- 11. Runtime ----------
            var rtGo = new GameObject("LavaStageRuntime");
            rtGo.transform.SetParent(root, false);
            var rt = rtGo.AddComponent<LavaStageRuntime>();
            rt.floors = floors;
            rt.original = originals;
            rt.lavaMat = lavaMat;
            rt.rescueStairs = rescueList;
            rt.lavaLights = lavaLights;
            rt.gates = gates;
            rt.gatePoints = gatePoints;
            rt.checkpointPositions = cpPositions.ToArray();
            rt.eventLength = 9f;
            rt.firstDelay = 11f;
            rt.betweenEvents = 19f;
            rt.damageCooldown = 1.75f;
            rt.floorSafeCenterY = 1.40f;

            float minX = 9999f, maxX = -9999f, minZ = 9999f, maxZ = -9999f;
            for (int i = 0; i < cellList.Count; i++)
            {
                Vector3 cc = CellCenter(cellList[i]);
                float x0 = cc.x - C * 0.5f, x1 = cc.x + C * 0.5f;
                float z0 = cc.z - C * 0.5f, z1 = cc.z + C * 0.5f;
                rt.lavaZones.Add(new Rect(x0, z0, C, C));
                if (x0 < minX) minX = x0;
                if (x1 > maxX) maxX = x1;
                if (z0 < minZ) minZ = z0;
                if (z1 > maxZ) maxZ = z1;
            }
            rt.minX = minX - 1f; rt.maxX = maxX + 1f; rt.minZ = minZ - 1f; rt.maxZ = maxZ + 1f;

            res.spawnPoint = spawnPoint;
            res.spawnYaw = sYaw;
            res.checkpointPoint = spawnPoint;
            res.checkpointYaw = sYaw;
            res.campfirePoint = finishCenter + Vector3.up * (finDeckTop + 0.03f);
            res.runtime = rt;
            Plugin.Log.LogInfo($"[LavaFloor] cells={cellList.Count} steps={steps.Count} length={steps.Count * C}m turns={turnFlags.Count} rooms={rooms.Count} checkpoints={cpPositions.Count} gates={gates.Count} gateSteps=({string.Join(",", System.Array.ConvertAll(gateSteps, x => x.ToString()))}) crates={crateCount} islands={islandCount} rescue={rescueList.Count} event={rt.eventLength}s first={rt.firstDelay}s every={rt.betweenEvents}s dmg={0.22f} split=fire2hp1 anticlimb=walls+doors+gates cook=setCookedAmountRPC(4)+synced loot=55iso/20food/15med/10aux ancientStatue=finish seed={seed}");
            return res;
        }

        private static GameObject BuildCheckpointGate(Transform root, int idx, int total, Vector3 stepCenter, float yaw,
            Material barMat, Material frameMat, Material signBg)
        {
            var gate = new GameObject("LavaGate_" + (idx + 1));
            gate.transform.SetParent(root, false);
            gate.transform.position = Vector3.zero;
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            Vector3 baseCenter = new Vector3(stepCenter.x, 0f, stepCenter.z);
            const float barrierW = C * 2f + 0.8f;

            // Solid invisible collider sealed to the corridor walls and ceiling.
            var blocker = new GameObject("GateBlocker");
            blocker.transform.SetParent(gate.transform, false);
            blocker.transform.position = baseCenter + Vector3.up * (H * 0.5f);
            blocker.transform.rotation = q;
            blocker.layer = Kit.MapLayer;
            var bc = blocker.AddComponent<BoxCollider>();
            bc.size = new Vector3(barrierW, H, 0.5f);
            bc.center = Vector3.zero;
            Kit.NoClimb(blocker);

            // Emissive energy bars + beams so the closed gate reads clearly from the corridor.
            int barCount = 9;
            for (int b = 0; b < barCount; b++)
            {
                float x = Mathf.Lerp(-C + 0.55f, C - 0.55f, b / (float)(barCount - 1));
                Vector3 pos = baseCenter + q * new Vector3(x, H * 0.5f, 0f);
                Kit.Box(gate.transform, "GateBar", pos, new Vector3(0.13f, H - 0.3f, 0.16f), barMat, q, false);
            }
            float[] beamY = { 0.3f, H * 0.5f, H - 0.3f };
            for (int b = 0; b < beamY.Length; b++)
            {
                Vector3 pos = baseCenter + q * new Vector3(0f, beamY[b], 0f);
                Kit.Box(gate.transform, "GateBeam", pos, new Vector3(C * 2f - 0.2f, 0.16f, 0.18f), barMat, q, false);
            }
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 post = baseCenter + q * new Vector3(s * (C - 0.18f), H * 0.5f, 0f);
                Kit.Box(gate.transform, "GatePost", post, new Vector3(0.34f, H, 0.42f), frameMat, q, false);
            }
            Kit.Sign(gate.transform, "GateSign", baseCenter + Vector3.up * 4.32f, yaw, 6.6f, 0.52f, signBg,
                "СНАЧАЛА ЧЕКПОИНТ " + (idx + 1) + "/" + total, new Color(1f, 0.72f, 0.42f), 0.044f, 0.10f);
            Kit.PointLight(gate.transform, baseCenter + Vector3.up * 2.6f - q * new Vector3(0f, 0f, 0.9f),
                new Color(1f, 0.38f, 0.14f), 1.15f, 12f, "GateLight");
            return gate;
        }

        private static void BuildIsland(Transform root, int idx, Vector3 pos, float yaw, int style,
            Material deskMat, Material wood, Material trimMat, Material metal, Material paperMat, System.Random rng)
        {
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            Vector3 L(float lx, float y, float lz) => pos + q * new Vector3(lx, y, lz);
            var grp = new GameObject("Island_" + idx);
            grp.transform.SetParent(root, false);
            grp.transform.position = Vector3.zero;
            if (style == 0)
            {
                // compact desk: 1.0 x 1.1 m top at 0.78
                Kit.Box(grp.transform, "IslandTop", L(0f, Top - 0.06f, 0f), new Vector3(1.0f, 0.12f, 1.1f), deskMat, q);
                for (int lx = -1; lx <= 1; lx += 2)
                    for (int lz = -1; lz <= 1; lz += 2)
                        Kit.Box(grp.transform, "IslandLeg", L(lx * 0.38f, (Top - 0.12f) * 0.5f, lz * 0.42f), new Vector3(0.09f, Top - 0.12f, 0.09f), wood, q, false);
                Kit.Box(grp.transform, "IslandDrawer", L(0.41f, Top - 0.32f, 0f), new Vector3(0.2f, 0.3f, 0.62f), wood, q, false);
            }
            else if (style == 1)
            {
                // compact cabinet block 1.0 x 1.0, top exactly 0.78
                Kit.Box(grp.transform, "IslandCabinet", L(0f, Top * 0.5f, 0f), new Vector3(1.0f, Top, 1.0f), wood, q);
                Kit.Box(grp.transform, "IslandBandA", L(0f, 0.26f, 0f), new Vector3(1.06f, 0.07f, 1.06f), metal, q, false);
                Kit.Box(grp.transform, "IslandBandB", L(0f, 0.58f, 0f), new Vector3(1.06f, 0.07f, 1.06f), metal, q, false);
                Kit.Box(grp.transform, "IslandLid", L(0f, Top - 0.025f, 0f), new Vector3(1.06f, 0.05f, 1.06f), deskMat, q, false);
            }
            else
            {
                // metal table 0.95 x 1.1 m
                Kit.Box(grp.transform, "IslandTable", L(0f, Top - 0.06f, 0f), new Vector3(0.95f, 0.12f, 1.1f), deskMat, q);
                for (int lx = -1; lx <= 1; lx += 2)
                    for (int lz = -1; lz <= 1; lz += 2)
                        Kit.Box(grp.transform, "TableLeg", L(lx * 0.36f, (Top - 0.12f) * 0.5f, lz * 0.42f), new Vector3(0.09f, Top - 0.12f, 0.09f), metal, q, false);
            }
            if (rng.NextDouble() < 0.6)
                Kit.Box(grp.transform, "IslandPaper", L(((float)rng.NextDouble() - 0.5f) * 0.45f, Top + 0.012f, ((float)rng.NextDouble() - 0.5f) * 0.5f),
                    new Vector3(0.3f, 0.02f, 0.38f), paperMat, q * Quaternion.Euler(0f, (float)rng.NextDouble() * 40f - 20f, 0f), false);
        }

        private static GameObject BuildRescueStairs(Transform root, string name, Vector3 anchor, float yaw,
            Material stepMat, Material glowMat, Material railMat)
        {
            var grp = new GameObject(name);
            grp.transform.SetParent(root, false);
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            Vector3 L(float lx, float y, float lz) => anchor + q * new Vector3(lx, y, lz);
            // 5 steps rising along the corridor direction, then a landing (top 1.80 m)
            for (int i = 0; i < 5; i++)
            {
                float top = 0.36f * (i + 1);
                float lz = -1.95f + i * 0.62f;
                Kit.Box(grp.transform, "RescueStep", L(0f, top - 0.09f, lz), new Vector3(1.5f, 0.18f, 0.68f), stepMat, q);
                Kit.Box(grp.transform, "RescueStepGlow", L(0f, top + 0.02f, lz - 0.28f), new Vector3(1.5f, 0.04f, 0.07f), glowMat, q, false);
            }
            float landTop = 1.80f;
            float landZ = 1.78f;
            Kit.Box(grp.transform, "RescueLanding", L(0f, landTop - 0.09f, landZ), new Vector3(1.8f, 0.18f, 1.8f), stepMat, q);
            Kit.Box(grp.transform, "RescueLandingGlow", L(0f, landTop + 0.02f, landZ - 0.85f), new Vector3(1.8f, 0.04f, 0.08f), glowMat, q, false);
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(grp.transform, "RescueRail", L(s * 0.82f, landTop + 0.42f, landZ), new Vector3(0.07f, 0.84f, 1.8f), railMat, q, false);
            Kit.PointLight(grp.transform, L(0f, 2.5f, landZ), new Color(0.4f, 1f, 0.6f), 1.1f, 9f, "RescueLight");
            return grp;
        }
    }
}

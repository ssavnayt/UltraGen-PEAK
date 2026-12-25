using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;

namespace UltraGen
{
    public enum RlglPhase : byte
    {
        Green = 0,
        Yellow = 1,
        Red = 2
    }

    /// <summary>
    /// Red Light, Green Light runtime:
    /// - Host drives the Green / Yellow / Red cycle and syncs phase changes via NetStageEvent.
    /// - On Red Light (after a short grace period), local movement triggers detection: -33 HP.
    /// - Tracks distance progress and detection count for the on-screen uGUI objective card.
    /// </summary>
    public class RedLightGreenLightRuntime : UltraStageRuntime
    {
        public static RedLightGreenLightRuntime Current { get; private set; }

        public new bool IsCurrent => Current == this && gameObject.activeInHierarchy;

        public Transform dollHead;
        public Renderer[] signalLamps = new Renderer[0];
        public Light[] signalLights = new Light[0];
        public GameObject[] redEyeBeams = new GameObject[0];

        public float startZ = 10f;
        public float finishZ = 890f;
        public float phaseTimeLeft;
        public float phaseDuration = 6f;
        public RlglPhase phase = RlglPhase.Green;

        public int detections;
        public bool finished;

        private const float YellowDuration = 0.46f;
        private const float RedGraceWindow = 0.35f;
        private const float DetectCooldown = 1.15f;
        private const float MoveSpeedThreshold = 0.75f;
        private const float VerticalSpeedThreshold = 0.45f;
        private const float DetectionDamage = 0.125f;

        private float _elapsedInPhase;
        private float _nextDetectAllowedAt;
        private Vector3 _lastPos;
        private bool _hasLastPos;
        private int _seed;
        private System.Random _rng;
        private float _headAngle;
        private float _targetHeadAngle = 180f;

        private Material _matGreen;
        private Material _matYellow;
        private Material _matRed;
        private readonly Color _colGreen = new Color(0.18f, 0.95f, 0.38f);
        private readonly Color _colYellow = new Color(1.0f, 0.84f, 0.22f);
        private readonly Color _colRed = new Color(1.0f, 0.20f, 0.16f);

        public void InitSeed(int seed)
        {
            _seed = seed;
            _rng = new System.Random(seed + 901);
        }

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            Current = this;
            if (_rng == null) _rng = new System.Random(_seed + 901);
            detections = 0;
            finished = false;
            _hasLastPos = false;
            _nextDetectAllowedAt = Time.time + 1.5f;

            _matGreen = Kit.Emissive("rlgl_lamp_green", _colGreen, 2.8f);
            _matYellow = Kit.Emissive("rlgl_lamp_yellow", _colYellow, 2.8f);
            _matRed = Kit.Emissive("rlgl_lamp_red", _colRed, 3.2f);

            SetPhase(RlglPhase.Green, 6.0f, false);
        }

        public override void OnStageEnd()
        {
            if (Current == this) Current = null;
            base.OnStageEnd();
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        private bool IsHostOrSolo()
        {
            try
            {
                if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode) return true;
                return PhotonNetwork.IsMasterClient;
            }
            catch { return true; }
        }

        public override void OnNetEvent(byte type, int a, int b)
        {
            if (type != 2) return;
            if (a < 0 || a > 2) return;
            float dur = Mathf.Clamp(b / 1000f, 0.5f, 15f);
            SetPhase((RlglPhase)a, dur, false);
        }

        private void SetPhase(RlglPhase next, float duration, bool broadcast)
        {
            phase = next;
            phaseDuration = Mathf.Max(0.5f, duration);
            phaseTimeLeft = phaseDuration;
            _elapsedInPhase = 0f;

            if (next == RlglPhase.Green)
            {
                try { AssetLib.Play2D("sfx_rlgl_green.wav", 0.80f, 1.0f); } catch { }
                _targetHeadAngle = 180f; // facing away from players
                SetSignalVisuals(_matGreen, _colGreen, false);
            }
            else if (next == RlglPhase.Yellow)
            {
                try { AssetLib.Play2D("sfx_rlgl_yellow.wav", 0.58f, 1.0f); } catch { }
                _targetHeadAngle = 90f; // turning toward players
                SetSignalVisuals(_matYellow, _colYellow, false);
                AssetLib.Play2D("sfx_ui_click.wav", 0.38f, 0.90f);
            }
            else
            {
                try { AssetLib.Play2D("sfx_rlgl_red.wav", 0.85f, 1.0f); } catch { }
                _targetHeadAngle = 0f; // facing players
                SetSignalVisuals(_matRed, _colRed, true);
            }

            if (broadcast && controller != null)
            {
                try { controller.NetStageEvent(2, (int)next, Mathf.RoundToInt(phaseDuration * 1000f)); } catch { }
            }
        }

        private void SetSignalVisuals(Material mat, Color col, bool redBeams)
        {
            if (signalLamps != null && mat != null)
            {
                for (int i = 0; i < signalLamps.Length; i++)
                {
                    if (signalLamps[i] != null) signalLamps[i].sharedMaterial = mat;
                }
            }
            if (signalLights != null)
            {
                for (int i = 0; i < signalLights.Length; i++)
                {
                    if (signalLights[i] != null) signalLights[i].color = col;
                }
            }
            if (redEyeBeams != null)
            {
                for (int i = 0; i < redEyeBeams.Length; i++)
                {
                    if (redEyeBeams[i] != null) redEyeBeams[i].SetActive(redBeams);
                }
            }
        }

        public string GetHudTitle()
        {
            if (finished) return Loc.T("rlgl.finish");
            switch (phase)
            {
                case RlglPhase.Red: return Loc.T("rlgl.phase.red");
                case RlglPhase.Yellow: return Loc.T("rlgl.phase.yellow");
                default: return Loc.T("rlgl.phase.green");
            }
        }

        public Color GetHudAccent()
        {
            if (finished) return new Color(0.55f, 0.91f, 0.66f, 1f);
            switch (phase)
            {
                case RlglPhase.Red: return new Color(1f, 0.28f, 0.24f, 1f);
                case RlglPhase.Yellow: return new Color(1f, 0.84f, 0.24f, 1f);
                default: return new Color(0.28f, 0.95f, 0.45f, 1f);
            }
        }

        public string GetHudStatus()
        {
            float dist = 0f;
            float total = Mathf.Max(1f, finishZ - startZ);
            try
            {
                var c = Character.localCharacter;
                if (c != null)
                {
                    dist = Mathf.Clamp(c.Center.z - startZ, 0f, total);
                }
            }
            catch { }
            return string.Format(Loc.T("rlgl.status"), Mathf.RoundToInt(dist), Mathf.RoundToInt(total), detections);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            _elapsedInPhase += dt;
            phaseTimeLeft = Mathf.Max(0f, phaseDuration - _elapsedInPhase);

            // Smooth doll head rotation
            if (dollHead != null)
            {
                float speed = phase == RlglPhase.Red ? 460f : (phase == RlglPhase.Yellow ? 140f : 260f);
                _headAngle = Mathf.MoveTowardsAngle(_headAngle, _targetHeadAngle, speed * dt);
                dollHead.localRotation = Quaternion.Euler(0f, _headAngle, 0f);
            }

            // Host advances the light cycle
            if (IsHostOrSolo() && phaseTimeLeft <= 0f)
            {
                if (_rng == null) _rng = new System.Random(_seed + 901);
                if (phase == RlglPhase.Green)
                {
                    SetPhase(RlglPhase.Yellow, YellowDuration, true);
                }
                else if (phase == RlglPhase.Yellow)
                {
                    float redDur = 2.8f + (float)_rng.NextDouble() * 2.4f;
                    SetPhase(RlglPhase.Red, redDur, true);
                }
                else
                {
                    float greenDur = 4.5f + (float)_rng.NextDouble() * 4.0f;
                    SetPhase(RlglPhase.Green, greenDur, true);
                }
            }

            CheckLocalMovement(dt);
        }

        private void CheckLocalMovement(float dt)
        {
            Character c = null;
            try { c = Character.localCharacter; } catch { }
            if (c == null || c.data == null || c.data.dead)
            {
                _hasLastPos = false;
                return;
            }
            try { if (c.photonView != null && !c.photonView.IsMine) return; } catch { }

            Vector3 pos = c.Center;
            if (pos.z >= finishZ)
            {
                finished = true;
                _lastPos = pos;
                _hasLastPos = true;
                return;
            }

            if (!_hasLastPos)
            {
                _lastPos = pos;
                _hasLastPos = true;
                return;
            }

            float dx = pos.x - _lastPos.x;
            float dz = pos.z - _lastPos.z;
            float dy = Mathf.Abs(pos.y - _lastPos.y);
            float horizSpeed = Mathf.Sqrt(dx * dx + dz * dz) / Mathf.Max(0.001f, dt);
            float vertSpeed = dy / Mathf.Max(0.001f, dt);
            _lastPos = pos;

            // Ignore teleport/warp jumps
            if (horizSpeed > 35f || vertSpeed > 35f) return;

            // Only penalize during Red Light after the grace window, outside start/finish safe zones
            if (phase != RlglPhase.Red) return;
            if (_elapsedInPhase < RedGraceWindow) return;
            if (pos.z < startZ) return;
            if (Time.time < _nextDetectAllowedAt) return;

            if (horizSpeed > MoveSpeedThreshold || vertSpeed > VerticalSpeedThreshold)
            {
                _nextDetectAllowedAt = Time.time + DetectCooldown;
                detections++;
                AssetLib.Play2D("sfx_rlgl_hit.wav", 0.85f, 1.0f);
                try
                {
                    UltraVfx.Burst(pos + Vector3.up * 0.4f, _colRed, 22, 4.2f, 0.8f);
                }
                catch { }
                if (controller != null)
                {
                    bool crit = UnityEngine.Random.value < 0.15f;
                    float dmg = crit ? 0.25f : DetectionDamage;
                    string msg = crit ? "ОБНАРУЖЕН! КРИТ −25 HP" : "ОБНАРУЖЕН! −12.5 HP";
                    controller.DamageLocalCharacter(c, dmg, msg);
                }
            }
        }
    }

    /// <summary>
    /// Squid Game inspired Red Light, Green Light arena:
    /// - Exact same length, width, and co-op scaling as Minefield (912m base length).
    /// - 6 safe checkpoint strips spread along the course.
    /// - Occasional loot boxes containing bandages or weak food.
    /// - Towering doll at the finish line + repeat signal towers so the light is always readable.
    /// </summary>
    public static class RedLightGreenLightStage
    {
        private const float BaseHalfX = 112f;
        private const float BaseZMin = -12f;
        private const float BaseLen = 912f; // Same length as Minefield
        private const float FinMargin = 8f;
        private const int CheckpointCount = 6;

        private static readonly string[] WeakFoodNames =
        {
            "Apple Berry Red", "Apple Berry Green", "Apple Berry Yellow", "Apple Berry", "Granola Bar", "GranolaBar"
        };

        private static readonly Color[] CheckpointColors =
        {
            new Color(0.28f, 0.88f, 0.96f),
            new Color(0.45f, 1f, 0.62f),
            new Color(0.98f, 0.84f, 0.36f),
            new Color(0.95f, 0.56f, 0.88f),
            new Color(0.40f, 0.95f, 0.82f),
            new Color(1f, 0.66f, 0.48f)
        };

        public static StageResult Build(Transform root, RunPlan plan, int stageIndex, int seed)
        {
            var rng = new System.Random(seed + 719);
            var env = StageEnv.Day("#5bb5f2", "#c8e6fb", "#f2dfc4", new Color(0.76f, 0.68f, 0.56f), 1.35f);
            env.fogStart = 180f; env.fogEnd = 1050f;
            env.timeOfDay = 13.5f;
            var res = new StageResult { env = env };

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

            float scale = 1f + 0.22f * Mathf.Min(players - 1, 4) + 0.06f * Mathf.Max(0, players - 5);
            float halfX = BaseHalfX * scale;
            float zMin = BaseZMin;
            float len = BaseLen * scale;
            float zMax = zMin + len;
            float finZ = zMax - FinMargin;
            float cz = (zMin + zMax) * 0.5f;

            // ---------- ground: sandy arena floor ----------
            float groundW = halfX * 2f + 40f;
            float groundLen = len + 40f;
            var sandMat = Kit.Lit("rlgl_sand", Color.white, Kit.TexSandProc(), 0.04f, 0f, null, new Vector2(groundW / 6f, groundLen / 6f));
            var laneMat = Kit.Lit("rlgl_lane", new Color(0.92f, 0.86f, 0.74f), null, 0.05f, 0f);
            var startLineMat = Kit.Emissive("rlgl_start_line", new Color(0.18f, 0.92f, 0.44f), 1.2f);
            var finLineMat = Kit.Emissive("rlgl_fin_line", new Color(1f, 0.28f, 0.24f), 1.4f);

            Kit.Box(root, "Ground", new Vector3(0f, -0.5f, cz), new Vector3(groundW, 1f, groundLen), sandMat);

            // Start & finish painted lines across the entire width
            Kit.Box(root, "StartLine", new Vector3(0f, 0.02f, 10f), new Vector3(halfX * 2f, 0.04f, 1.4f), startLineMat, null, false);
            Kit.Box(root, "FinishLine", new Vector3(0f, 0.02f, finZ - 4f), new Vector3(halfX * 2f, 0.04f, 1.8f), finLineMat, null, false);

            // Distance stripe bands every 60m
            for (float sz = 60f; sz < finZ - 20f; sz += 60f)
            {
                Kit.Box(root, "DistStripe", new Vector3(0f, 0.015f, sz), new Vector3(halfX * 2f - 4f, 0.03f, 0.85f), laneMat, null, false);
            }

            // ---------- pastel-pink & teal perimeter walls (non-climbable) ----------
            var wallPink = Kit.Solid("rlgl_wall_pink", "#df5a86", 0.22f);
            var wallTeal = Kit.Solid("rlgl_wall_teal", "#1e9a8d", 0.25f);
            var wallTrim = Kit.Solid("rlgl_wall_trim", "#f4ece4", 0.20f);
            var invisibleMat = Kit.Unlit("rlgl_invisible", new Color(0f, 0f, 0f, 0f), 0f);

            foreach (float sx in new[] { -halfX, halfX })
            {
                Kit.Box(root, "SideWallVis", new Vector3(sx, 4.5f, cz), new Vector3(0.8f, 9f, len), wallPink, null, false);
                Kit.Box(root, "SideWallStripe", new Vector3(sx - Mathf.Sign(sx) * 0.42f, 2.2f, cz), new Vector3(0.12f, 1.4f, len), wallTeal, null, false);
                Kit.Box(root, "SideWallCap", new Vector3(sx, 9.2f, cz), new Vector3(1.1f, 0.5f, len), wallTrim, null, false);

                var colWall = Kit.Box(root, "SideWallCol", new Vector3(sx, 6f, cz), new Vector3(1.0f, 12f, len), invisibleMat, null, true);
                var wmr = colWall.GetComponent<MeshRenderer>();
                if (wmr != null) wmr.enabled = false;
                Kit.NoClimb(colWall);
            }

            foreach (float bz in new[] { zMin, zMax + 18f })
            {
                Kit.Box(root, "EndWallVis", new Vector3(0f, 5.5f, bz), new Vector3(halfX * 2f + 2f, 11f, 1.0f), wallTeal, null, false);
                var colWall = Kit.Box(root, "EndWallCol", new Vector3(0f, 6f, bz), new Vector3(halfX * 2f + 2f, 12f, 1.2f), invisibleMat, null, true);
                var wmr = colWall.GetComponent<MeshRenderer>();
                if (wmr != null) wmr.enabled = false;
                Kit.NoClimb(colWall);
            }

            // ---------- checkpoints (6 across the length, full-width strip + central beacon) ----------
            float[] cpFrac = { 0.14f, 0.28f, 0.43f, 0.58f, 0.73f, 0.87f };
            var cpPositions = new Vector3[CheckpointCount];
            var cpPoleMat = Kit.Lit("rlgl_cp_pole", new Color(0.75f, 0.78f, 0.82f), null, 0.35f, 0.4f);

            for (int i = 0; i < CheckpointCount; i++)
            {
                float cpZ = Mathf.Lerp(10f, finZ - 10f, cpFrac[i]);
                Color cpColor = CheckpointColors[i % CheckpointColors.Length];
                var cpGlow = Kit.Emissive("rlgl_cp_glow_" + i, cpColor, 1.5f);
                var cpPadMat = Kit.Lit("rlgl_cp_pad_" + i, Color.Lerp(cpColor, Color.white, 0.35f), null, 0.15f, 0f);

                cpPositions[i] = new Vector3(0f, 0f, cpZ);

                // Full-width checkpoint strip so any lane triggers it cleanly
                Kit.Box(root, "CheckpointStrip_" + i, new Vector3(0f, 0.025f, cpZ), new Vector3(halfX * 2f - 2f, 0.05f, 4.0f), cpPadMat, null, false);
                Kit.Box(root, "CheckpointEdgeA_" + i, new Vector3(0f, 0.055f, cpZ - 2.0f), new Vector3(halfX * 2f - 2f, 0.03f, 0.22f), cpGlow, null, false);
                Kit.Box(root, "CheckpointEdgeB_" + i, new Vector3(0f, 0.055f, cpZ + 2.0f), new Vector3(halfX * 2f - 2f, 0.03f, 0.22f), cpGlow, null, false);

                // Side arch markers
                for (int s = -1; s <= 1; s += 2)
                {
                    float px = s * (halfX * 0.45f);
                    Kit.Cylinder(root, "CpPole_" + i, new Vector3(px, 3.2f, cpZ), 0.12f, 6.4f, cpPoleMat, null, false);
                    Kit.Sphere(root, "CpBeacon_" + i, new Vector3(px, 6.6f, cpZ), 0.65f, cpGlow, null, false);
                }

                var trig = Kit.TriggerBox(root, "CheckpointTrigger_" + i, new Vector3(0f, 2.5f, cpZ), new Vector3(halfX * 2f - 2f, 5.0f, 4.5f));
                var cp = trig.AddComponent<UltraCheckpoint>();
                cp.respawnPoint = new Vector3(0f, 0.25f, cpZ);
                cp.yaw = 0f;
                cp.label = string.Format(Loc.T("rlgl.checkpoint"), i + 1, CheckpointCount);
                cp.giveBandage = false; // Healing comes from occasional loot boxes as requested
            }

            // ---------- occasional loot boxes (bandages or weak food) ----------
            int crateCount = Mathf.Min(40, 18 + players * 3);
            var crateMat = Kit.Lit("rlgl_crate", new Color(0.62f, 0.44f, 0.26f), Kit.TexCrateWood(), 0.15f, 0f);
            var bandFlagMat = Kit.Emissive("rlgl_crate_band", new Color(1f, 0.36f, 0.36f), 1.8f);
            var foodFlagMat = Kit.Emissive("rlgl_crate_food", new Color(0.45f, 1f, 0.52f), 1.8f);
            var placedCrates = new List<Vector3>();
            int tries = 0;
            int spawnedItems = 0;

            while (placedCrates.Count < crateCount && tries < crateCount * 40)
            {
                tries++;
                float cx = -halfX + 14f + (float)rng.NextDouble() * (halfX * 2f - 28f);
                float czCrate = 28f + (float)rng.NextDouble() * Mathf.Max(10f, finZ - 48f);

                bool ok = true;
                for (int i = 0; i < cpPositions.Length; i++)
                {
                    if (Mathf.Abs(czCrate - cpPositions[i].z) < 10f) { ok = false; break; }
                }
                if (ok)
                {
                    for (int i = 0; i < placedCrates.Count; i++)
                    {
                        float dx = cx - placedCrates[i].x, dz = czCrate - placedCrates[i].z;
                        if (dx * dx + dz * dz < 16f * 16f) { ok = false; break; }
                    }
                }
                if (!ok) continue;

                Vector3 pos = new Vector3(cx, 0f, czCrate);
                placedCrates.Add(pos);
                bool isBandage = rng.NextDouble() < 0.45;
                Material markerMat = isBandage ? bandFlagMat : foodFlagMat;

                Kit.Box(root, "LootCrate_" + placedCrates.Count, pos + new Vector3(0f, 0.32f, 0f), new Vector3(1.1f, 0.64f, 1.1f), crateMat,
                    Quaternion.Euler(0f, (float)rng.NextDouble() * 45f, 0f), true);
                Kit.Box(root, "LootCrateTop_" + placedCrates.Count, pos + new Vector3(0f, 0.66f, 0f), new Vector3(0.45f, 0.06f, 0.45f), markerMat, null, false);
                UltraVfx.Ambient(root, "LootMotes_" + placedCrates.Count, pos + Vector3.up * 1.1f, new Vector3(2.2f, 1.5f, 2.2f),
                    isBandage ? new Color(1f, 0.42f, 0.42f) : new Color(0.5f, 1f, 0.55f), 5);

                // Spawn vanilla bandage or weak food on top (host/offline only)
                Item item = isBandage ? LootSpawner.Pick(LootKind.Bandage, rng) : LootSpawner.Find(WeakFoodNames[rng.Next(WeakFoodNames.Length)]);
                if (item == null) item = LootSpawner.Pick(isBandage ? LootKind.Bandage : LootKind.Apple, rng);
                if (item != null)
                {
                    var go = LootSpawner.SpawnItem(item, pos + Vector3.up * 0.92f, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                    if (go != null) spawnedItems++;
                }
            }

            // ---------- banana peels scattered in the middle band (chance-based, vanilla BananaPeel item) ----------
            int bananaSlots = Mathf.Min(30, 12 + players * 3);
            int bananasSpawned = 0;
            string[] bananaNames = { "BananaPeel", "Banana Peel", "Berrynana Peel Yellow", "Berrynana Peel", "Berrynana" };
            Item bananaItem = LootSpawner.Find(bananaNames);
            if (bananaItem != null)
            {
                for (int bi = 0; bi < bananaSlots; bi++)
                {
                    if (rng.NextDouble() > 0.65) continue; // 65% chance per slot
                    float bx = ((float)rng.NextDouble() * 2f - 1f) * (halfX * 0.42f); // concentrated near middle lanes
                    float bz = Mathf.Lerp(10f + 55f, finZ - 55f, (float)rng.NextDouble());
                    bool nearCp = false;
                    for (int ci = 0; ci < cpPositions.Length; ci++)
                        if (Mathf.Abs(bz - cpPositions[ci].z) < 7f) { nearCp = true; break; }
                    if (nearCp) continue;
                    var bgo = LootSpawner.SpawnItem(bananaItem, new Vector3(bx, 0.22f, bz), Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                    if (bgo != null) bananasSpawned++;
                }
            }
            Plugin.Log.LogInfo($"[RLGL] banana peels spawned={bananasSpawned}/{bananaSlots} (itemFound={bananaItem != null})");

            // ---------- repeat signal light towers along the track ----------
            var lampRenderers = new List<Renderer>();
            var lampLights = new List<Light>();
            var towerMat = Kit.Solid("rlgl_tower", "#2b2f38", 0.28f, 0.35f);
            var startLampMat = Kit.Emissive("rlgl_lamp_green_init", new Color(0.18f, 0.95f, 0.38f), 2.8f);

            for (float tz = 45f; tz < finZ - 20f; tz += 120f)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    float tx = s * (halfX - 2.6f);
                    Kit.Cylinder(root, "SignalPole", new Vector3(tx, 7.5f, tz), 0.32f, 15f, towerMat, null, false);
                    Kit.Box(root, "SignalHead", new Vector3(tx, 15.2f, tz), new Vector3(2.4f, 4.4f, 1.4f), towerMat, null, false);
                    var lamp = Kit.Sphere(root, "SignalLamp", new Vector3(tx - s * 0.35f, 15.2f, tz), 1.45f, startLampMat, null, false);
                    var mr = lamp.GetComponent<MeshRenderer>();
                    if (mr != null) lampRenderers.Add(mr);
                    var lt = Kit.PointLight(root, new Vector3(tx - s * 1.4f, 15.2f, tz), new Color(0.18f, 0.95f, 0.38f), 1.5f, 28f, "SignalLight");
                    if (lt != null) lampLights.Add(lt);
                }
            }

            // ---------- giant doll at the finish line ----------
            Transform dollHead = null;
            var eyeBeams = new List<GameObject>();
            float dollZ = finZ + 13.5f;
            var skinMat = Kit.Lit("rlgl_doll_skin", new Color(0.95f, 0.80f, 0.68f), null, 0.12f, 0f);
            var dressMat = Kit.Lit("rlgl_doll_dress", new Color(0.95f, 0.42f, 0.14f), null, 0.18f, 0f);
            var shirtMat = Kit.Lit("rlgl_doll_shirt", new Color(0.98f, 0.85f, 0.22f), null, 0.15f, 0f);
            var hairMat = Kit.Solid("rlgl_doll_hair", "#1d1816", 0.15f);
            var eyeRedMat = Kit.Emissive("rlgl_eye_red", new Color(1f, 0.12f, 0.10f), 4.2f);
            var eyeBeamMat = Kit.Emissive("rlgl_eye_beam", new Color(1f, 0.14f, 0.10f), 3.6f);

            // Pedestal, legs, dress, shirt, neck
            Kit.Box(root, "DollPedestal", new Vector3(0f, 1.0f, dollZ), new Vector3(12f, 2.0f, 12f), wallTrim, null, true);
            Kit.Cylinder(root, "DollLegL", new Vector3(-2.1f, 6.0f, dollZ), 1.15f, 8.0f, skinMat, null, false);
            Kit.Cylinder(root, "DollLegR", new Vector3(2.1f, 6.0f, dollZ), 1.15f, 8.0f, skinMat, null, false);
            Kit.Box(root, "DollDress", new Vector3(0f, 13.5f, dollZ), new Vector3(8.5f, 9.0f, 6.2f), dressMat, null, false);
            Kit.Box(root, "DollShirt", new Vector3(0f, 19.5f, dollZ), new Vector3(7.6f, 4.2f, 5.2f), shirtMat, null, false);
            Kit.Box(root, "DollArmL", new Vector3(-4.8f, 16.0f, dollZ), new Vector3(2.0f, 9.0f, 2.0f), skinMat, null, false);
            Kit.Box(root, "DollArmR", new Vector3(4.8f, 16.0f, dollZ), new Vector3(2.0f, 9.0f, 2.0f), skinMat, null, false);
            Kit.Cylinder(root, "DollNeck", new Vector3(0f, 22.4f, dollZ), 1.35f, 2.2f, skinMat, null, false);

            // Rotating head root (Kit.Sphere uses diameter: 5.8f -> radius 2.9f)
            var headGo = new GameObject("DollHead");
            headGo.transform.SetParent(root, false);
            headGo.transform.position = new Vector3(0f, 25.0f, dollZ);
            dollHead = headGo.transform;

            Kit.Sphere(dollHead, "HeadSkull", new Vector3(0f, 25.0f, dollZ), 5.8f, skinMat, null, false);
            Kit.Sphere(dollHead, "HeadHair", new Vector3(0f, 25.9f, dollZ + 0.9f), 6.0f, hairMat, null, false);
            Kit.Sphere(dollHead, "HairBunL", new Vector3(-3.3f, 24.4f, dollZ + 0.6f), 2.2f, hairMat, null, false);
            Kit.Sphere(dollHead, "HairBunR", new Vector3(3.3f, 24.4f, dollZ + 0.6f), 2.2f, hairMat, null, false);

            // Eyes seated on the front surface of the skull (-Z in local space when angle=0)
            for (int s = -1; s <= 1; s += 2)
            {
                Kit.Sphere(dollHead, "DollEye_" + s, new Vector3(s * 1.15f, 25.2f, dollZ - 2.65f), 0.78f, eyeRedMat, null, false);
                var beam = Kit.Box(dollHead, "DollEyeBeam_" + s, new Vector3(s * 1.15f, 22.4f, dollZ - 14.0f), new Vector3(0.20f, 0.20f, 22f), eyeBeamMat,
                    Quaternion.Euler(-12f, 0f, 0f), false);
                beam.SetActive(false);
                eyeBeams.Add(beam);
            }

            // Big overhead light above the doll
            var dollLamp = Kit.Sphere(root, "DollSignalLamp", new Vector3(0f, 34.0f, dollZ - 2f), 2.8f, startLampMat, null, false);
            var dollLampMr = dollLamp.GetComponent<MeshRenderer>();
            if (dollLampMr != null) lampRenderers.Add(dollLampMr);
            var dollLight = Kit.PointLight(root, new Vector3(0f, 32.0f, dollZ - 6f), new Color(0.18f, 0.95f, 0.38f), 2.4f, 65f, "DollSignalLight");
            if (dollLight != null) lampLights.Add(dollLight);

            // ---------- start pad & finish pad ----------
            var startPadMat = Kit.Lit("rlgl_startpad", Color.white, Kit.TexChecker(StageEnv.Hex("#28b463"), StageEnv.Hex("#1b4f32"), 8), 0.15f, 0f, null, new Vector2(3f, 2f));
            Kit.Box(root, "StartPad", new Vector3(0f, 0.025f, 1.5f), new Vector3(12f, 0.05f, 9f), startPadMat, null, false);
            Kit.Text(root, "StartBanner", Loc.T("rlgl.start_title"), new Vector3(0f, 5.2f, 9.5f), Quaternion.identity, 0.065f, new Color(1f, 0.96f, 0.85f), 64);

            var finPadMat = Kit.Lit("rlgl_finpad", Color.white, Kit.TexChecker(StageEnv.Hex("#ff4c40"), StageEnv.Hex("#262930"), 8), 0.15f, 0f, null, new Vector2(3f, 3f));
            Kit.Box(root, "FinishPad", new Vector3(0f, 0.03f, finZ), new Vector3(12f, 0.06f, 12f), finPadMat, null, false);
            Kit.Text(root, "FinishBanner", Loc.T("rlgl.finish"), new Vector3(0f, 4.8f, finZ - 3.5f), Quaternion.identity, 0.056f, new Color(1f, 0.92f, 0.7f), 64);

            // ---------- runtime ----------
            var rtGo = new GameObject("RedLightGreenLightRuntime");
            rtGo.transform.SetParent(root, false);
            var rt = rtGo.AddComponent<RedLightGreenLightRuntime>();
            rt.InitSeed(seed);
            rt.dollHead = dollHead;
            rt.signalLamps = lampRenderers.ToArray();
            rt.signalLights = lampLights.ToArray();
            rt.redEyeBeams = eyeBeams.ToArray();
            rt.startZ = 10f;
            rt.finishZ = finZ - 4f;

            Vector3 spawnPoint = new Vector3(0f, 0.2f, 0f);
            res.spawnPoint = spawnPoint;
            res.spawnYaw = 0f;
            res.checkpointPoint = spawnPoint;
            res.checkpointYaw = 0f;
            res.campfirePoint = new Vector3(0f, 0.04f, finZ);
            res.runtime = rt;
            res.maxLegalY = 45f;

            Plugin.Log.LogInfo($"[RLGL] players={players} scale={scale:F2} field={halfX * 2f:F0}x{len:F0}m checkpoints={CheckpointCount} crates={placedCrates.Count}/{spawnedItems} finZ={finZ:F0} seed={seed}");
            return res;
        }
    }
}

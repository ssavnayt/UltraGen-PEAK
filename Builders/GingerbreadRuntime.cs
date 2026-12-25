using System;
using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;

namespace UltraGen
{
    /// <summary>Blizzard trigger volume: applies Petrify 1.25 per touch while the storm rages (house/porch is safe).</summary>
    public class GingerbreadStormZone : MonoBehaviour
    {
        public GingerbreadHouseRuntime runtime;
        public bool isEscapeZone;
        private BoxCollider _box;
        private float _nextScan;

        private void Awake() { _box = GetComponent<BoxCollider>(); }

        private void OnTriggerEnter(Collider other) { Touch(other); }
        private void OnTriggerStay(Collider other) { Touch(other); }

        private void Update()
        {
            if (_box == null || Time.time < _nextScan) return;
            _nextScan = Time.time + 0.15f;
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (rt == null || !rt.stormOn) return;
            if (isEscapeZone && !rt.revealed) return;
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead) return;
            if (c.photonView != null && !c.photonView.IsMine) return;
            Vector3 d = transform.InverseTransformPoint(c.Center) - _box.center;
            Vector3 h = _box.size * 0.5f;
            if (Mathf.Abs(d.x) <= h.x && Mathf.Abs(d.y) <= h.y && Mathf.Abs(d.z) <= h.z)
            {
                if (!rt.IsSafeFromStorm(c.Center)) rt.OnStormTouch(c);
            }
        }

        private void Touch(Collider other)
        {
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (rt == null || !rt.stormOn) return;
            if (isEscapeZone && !rt.revealed) return;
            var c = HazardUtil.CharacterFromCollider(other);
            if (c == null || c.data == null || c.data.dead) return;
            if (c.photonView != null && !c.photonView.IsMine) return;
            if (rt.IsSafeFromStorm(c.Center)) return;
            rt.OnStormTouch(c);
        }
    }

    /// <summary>
    /// Alpine-style blizzard visual: wind-driven snow streaks and snow puffs that wrap around the
    /// local player and are shown only while the storm rages (and not indoors / on the porch).
    /// </summary>
    public class UltraBlizzardFx : MonoBehaviour
    {
        public int streakCount = 150;
        public int puffCount = 20;
        public Vector3 wind = new Vector3(-18f, -7f, -24f);
        public Vector3 boxSize = new Vector3(28f, 12f, 30f);
        public bool stormOn;
        public float currentIntensity;
        public bool visible;
        public float lastVisibility;
        public GingerbreadHouseRuntime runtime;

        private Transform[] _streaks;
        private Vector3[] _streakOff;
        private float[] _streakSpeed;
        private Transform[] _puffs;
        private Vector3[] _puffOff;
        private float[] _puffSpeed;
        private Material _streakMat;
        private Material _puffMat;
        private Quaternion _windRot = Quaternion.identity;

        public void Build()
        {
            _streakMat = Kit.Emissive("gb_blizzard_streak", new Color(0.88f, 0.94f, 1f), 3.2f);
            _puffMat = Kit.Emissive("gb_blizzard_puff", new Color(0.74f, 0.83f, 0.96f), 1.15f);
            var rng = new System.Random(7331);
            Vector3 dir = wind.sqrMagnitude > 0.001f ? wind.normalized : Vector3.forward;
            _windRot = Quaternion.LookRotation(dir, Vector3.up);
            Vector3 half = boxSize * 0.5f;

            _streaks = new Transform[streakCount];
            _streakOff = new Vector3[streakCount];
            _streakSpeed = new float[streakCount];
            for (int i = 0; i < streakCount; i++)
            {
                float len = 0.60f + (float)rng.NextDouble() * 1.05f;
                var go = MakeFxPrim(PrimitiveType.Cube, "BlizzardStreak", new Vector3(0.035f, 0.035f, len), _streakMat, _windRot);
                _streaks[i] = go.transform;
                _streakOff[i] = new Vector3(
                    ((float)rng.NextDouble() * 2f - 1f) * half.x,
                    ((float)rng.NextDouble() * 2f - 1f) * half.y,
                    ((float)rng.NextDouble() * 2f - 1f) * half.z);
                _streakSpeed[i] = 0.75f + (float)rng.NextDouble() * 0.75f;
                go.SetActive(false);
            }

            _puffs = new Transform[puffCount];
            _puffOff = new Vector3[puffCount];
            _puffSpeed = new float[puffCount];
            for (int i = 0; i < puffCount; i++)
            {
                float sc = 0.32f + (float)rng.NextDouble() * 0.38f;
                var go = MakeFxPrim(PrimitiveType.Sphere, "BlizzardPuff", new Vector3(sc, sc * 0.55f, sc), _puffMat, null);
                _puffs[i] = go.transform;
                _puffOff[i] = new Vector3(
                    ((float)rng.NextDouble() * 2f - 1f) * half.x,
                    ((float)rng.NextDouble() * 2f - 1f) * half.y,
                    ((float)rng.NextDouble() * 2f - 1f) * half.z);
                _puffSpeed[i] = 0.35f + (float)rng.NextDouble() * 0.45f;
                go.SetActive(false);
            }
        }

        private GameObject MakeFxPrim(PrimitiveType type, string name, Vector3 scale, Material mat, Quaternion? rot)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(transform, false);
            go.transform.localScale = scale;
            if (rot.HasValue) go.transform.rotation = rot.Value;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return go;
        }

        private static void SetDayNightWind(float w)
        {
            try
            {
                var dn = DayNightManager.instance;
                if (dn != null) dn.snowstormWindFactor = Mathf.Clamp01(w);
            }
            catch { }
        }

        public void SetStorm(bool on)
        {
            stormOn = on;
            if (!on)
            {
                currentIntensity = 0f;
                visible = false;
                lastVisibility = 0f;
                if (_streaks != null)
                    for (int i = 0; i < _streaks.Length; i++)
                        if (_streaks[i] != null) _streaks[i].gameObject.SetActive(false);
                if (_puffs != null)
                    for (int i = 0; i < _puffs.Length; i++)
                        if (_puffs[i] != null) _puffs[i].gameObject.SetActive(false);
                try { Shader.SetGlobalFloat("GlobalWind", 0f); } catch { }
                SetDayNightWind(0f);
            }
            else
            {
                // Start the fade-in only when the storm actually reaches the player; Tick handles the reveal.
                if (runtime == null || !runtime.IsInHouseSafe(transform.position)) visible = true;
            }
        }

        private static float Wrap(float v, float half)
        {
            float span = half * 2f;
            if (span <= 0.001f) return 0f;
            v %= span;
            if (v < -half) v += span;
            else if (v > half) v -= span;
            return v;
        }

        private void Update()
        {
            Tick(Time.deltaTime);
        }

        /// <summary>Advances the blizzard particle simulation; public so the headless harness can step it deterministically.</summary>
        public void Tick(float dt)
        {
            if (dt < 0f) dt = 0f;
            float target = stormOn ? 1f : 0f;
            currentIntensity = Mathf.MoveTowards(currentIntensity, target, dt * (stormOn ? 2.4f : 1.8f));
            SetDayNightWind(currentIntensity);

            Vector3 center = transform.position;
            var lc = Character.localCharacter;
            if (lc != null) center = lc.Center + Vector3.up * 2.2f;
            else
            {
                var cam = Camera.main;
                if (cam != null) center = cam.transform.position;
            }
            float vis = currentIntensity;
            // No blowing snow inside the house / on the porch — the storm only rages outdoors.
            if (runtime != null && runtime.IsInHouseSafe(center)) vis = 0f;
            lastVisibility = vis;
            bool show = vis > 0.03f;
            visible = show;
            Vector3 half = boxSize * 0.5f;

            if (_streaks != null)
            {
                for (int i = 0; i < _streaks.Length; i++)
                {
                    var t = _streaks[i];
                    if (t == null) continue;
                    if (t.gameObject.activeSelf != show) t.gameObject.SetActive(show);
                    if (!show) continue;
                    var o = _streakOff[i];
                    o += wind * (_streakSpeed[i] * (0.7f + vis * 0.9f) * dt);
                    o.x = Wrap(o.x, half.x); o.y = Wrap(o.y, half.y); o.z = Wrap(o.z, half.z);
                    _streakOff[i] = o;
                    t.position = center + o;
                }
            }
            if (_puffs != null)
            {
                for (int i = 0; i < _puffs.Length; i++)
                {
                    var t = _puffs[i];
                    if (t == null) continue;
                    if (t.gameObject.activeSelf != show) t.gameObject.SetActive(show);
                    if (!show) continue;
                    var o = _puffOff[i];
                    o += wind * (_puffSpeed[i] * (0.6f + vis * 0.7f) * dt);
                    o.x = Wrap(o.x, half.x); o.y = Wrap(o.y, half.y); o.z = Wrap(o.z, half.z);
                    _puffOff[i] = o;
                    t.position = center + o;
                }
            }
            try { Shader.SetGlobalFloat("GlobalWind", Mathf.Clamp01(vis)); } catch { }
        }

        private void OnDisable()
        {
            try { Shader.SetGlobalFloat("GlobalWind", 0f); } catch { }
            SetDayNightWind(0f);
        }
    }

    /// <summary>Entrance trigger: counts players inside the house entryway.</summary>
    public class GingerbreadEntranceZone : MonoBehaviour
    {
        public GingerbreadHouseRuntime runtime;
        private BoxCollider _box;
        private float _nextScan;
        private bool _localInside;

        private void Awake() { _box = GetComponent<BoxCollider>(); }

        private void OnTriggerEnter(Collider other) { Touch(other, true); }
        private void OnTriggerStay(Collider other) { Touch(other, true); }
        private void OnTriggerExit(Collider other) { Touch(other, false); }

        private void Update()
        {
            if (_box == null || Time.time < _nextScan) return;
            _nextScan = Time.time + 0.15f;
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (rt == null) return;
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead) return;
            if (c.photonView != null && !c.photonView.IsMine) return;
            Vector3 d = transform.InverseTransformPoint(c.Center) - _box.center;
            Vector3 h = _box.size * 0.5f;
            bool inside = Mathf.Abs(d.x) <= h.x && Mathf.Abs(d.y) <= h.y && Mathf.Abs(d.z) <= h.z;
            if (inside && !_localInside) { _localInside = true; rt.NotifyPlayerAtEntrance(c); }
            else if (!inside && _localInside) { _localInside = false; rt.NotifyPlayerLeftEntrance(c); }
        }

        private void Touch(Collider other, bool enter)
        {
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (rt == null) return;
            var c = HazardUtil.CharacterFromCollider(other);
            if (c == null || c.data == null || c.data.dead) return;
            if (c.photonView != null && !c.photonView.IsMine) return;
            _localInside = enter;
            if (enter) rt.NotifyPlayerAtEntrance(c);
            else rt.NotifyPlayerLeftEntrance(c);
        }
    }

    /// <summary>Hold-to-take quest pickup: generator key, gasoline canister, second-floor key, basement key.</summary>
    public class GingerbreadPickup : MonoBehaviour, IInteractibleConstant, IInteractible
    {
        public const int KindGeneratorKey = 0;
        public const int KindGasoline = 1;
        public const int KindFloorKey1 = 2;
        public const int KindFloorKey2 = 3;

        public int netId;
        public int kind;
        public string displayName = "Ключ";
        public bool collected;
        public float holdTime = 0.7f;

        public bool holdOnFinish => false;

        public void Bind(int id, int kindValue, string nameText)
        {
            netId = id;
            kind = kindValue;
            displayName = nameText;
            collected = false;
        }

        public bool IsInteractible(Character interactor) => !collected;
        public bool IsConstantlyInteractable(Character interactor) => !collected;
        public float GetInteractTime(Character interactor) => holdTime;
        public void Interact(Character interactor) { }
        public void CancelCast(Character interactor) { }
        public void ReleaseInteract(Character interactor) { }

        public void Interact_CastFinished(Character interactor)
        {
            if (collected) return;
            var rt = GingerbreadHouseRuntime.Current;
            if (rt != null) rt.CollectPickup(interactor, this);
        }

        public void HoverEnter() { }
        public void HoverExit() { }
        public Vector3 Center() => transform.position;
        public Transform GetTransform() => transform;
        public string GetInteractionText() => "Взять: " + displayName + " (удерживайте " + holdTime.ToString("0.#") + " с)";
        public string GetName() => displayName;

        public void ApplyClaimed()
        {
            collected = true;
            gameObject.SetActive(false);
        }
    }

    /// <summary>Outdoor generator: needs the generator key and gasoline, starts the house electricity.</summary>
    public class GingerbreadGenerator : MonoBehaviour, IInteractibleConstant, IInteractible
    {
        public GingerbreadHouseRuntime runtime;
        public float holdTime = 1.6f;
        public bool running;
        public GameObject lampOn;
        public GameObject lampOff;

        public bool holdOnFinish => false;

        public bool IsInteractible(Character interactor) => !running;
        public bool IsConstantlyInteractable(Character interactor) => !running;
        public float GetInteractTime(Character interactor) => holdTime;
        public void Interact(Character interactor) { }
        public void CancelCast(Character interactor) { }
        public void ReleaseInteract(Character interactor) { }

        public void Interact_CastFinished(Character interactor)
        {
            if (running) return;
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (rt != null) rt.GeneratorUse(interactor);
        }

        public void HoverEnter() { }
        public void HoverExit() { }
        public Vector3 Center() => transform.position;
        public Transform GetTransform() => transform;

        public string GetInteractionText()
        {
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (rt != null && rt.powerOn) return "Генератор уже работает";
            return "Запустить генератор (удерживайте " + holdTime.ToString("0.#") + " с)";
        }

        public string GetName() => "Генератор";

        public void SetRunning(bool v)
        {
            running = v;
            if (lampOn != null) lampOn.SetActive(v);
            if (lampOff != null) lampOff.SetActive(!v);
        }
    }

    /// <summary>
    /// Basement hatch: locked until the generator powers the house, then hold E to open it
    /// (the generator also opens it automatically). The snow terrain has a cutout under the
    /// house so the stairwell shaft is actually passable down to the basement.
    /// </summary>
    public class GingerbreadHatch : MonoBehaviour, IInteractibleConstant, IInteractible
    {
        public GingerbreadHouseRuntime runtime;
        public float holdTime = 1.0f;
        public bool opened;

        public bool holdOnFinish => false;

        public bool IsInteractible(Character interactor) => !opened;
        public bool IsConstantlyInteractable(Character interactor) => !opened;
        public float GetInteractTime(Character interactor)
        {
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            return rt != null && rt.powerOn ? holdTime : 0.05f;
        }
        public void Interact(Character interactor) { }
        public void CancelCast(Character interactor) { }
        public void ReleaseInteract(Character interactor) { }

        public void Interact_CastFinished(Character interactor)
        {
            if (opened) return;
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (rt != null) rt.TryOpenBasement(interactor);
        }

        public void HoverEnter() { }
        public void HoverExit() { }
        public Vector3 Center() => transform.position;
        public Transform GetTransform() => transform;
        public string GetName() => "Люк в подвал";

        public string GetInteractionText()
        {
            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (opened || (rt != null && rt.basementOpen)) return "Люк уже открыт";
            if (rt != null && rt.powerOn) return "Открыть люк в подвал (удерживайте " + holdTime.ToString("0.#") + " с)";
            return "Люк заперт · сначала включите генератор";
        }

        public void MarkOpened()
        {
            opened = true;
            var col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
        }

        public void MarkClosed()
        {
            opened = false;
            var col = GetComponent<Collider>();
            if (col != null) col.enabled = true;
        }
    }

    /// <summary>The 21-year-old host: calm until the two floor keys are found, then reveals himself as Мазеллов and hunts the players.</summary>
    public class MazellovMan : MonoBehaviour
    {
        public string displayName = "Мазеллов";
        public int age = 21;
        public bool revealed;
        public bool aggressive;
        public float chaseSpeed = 2.85f;
        public float attackRange = 2.55f;
        public float attackCooldown = 4.0f;
    }

    /// <summary>
    /// Runtime for the Gingerbread House stage: periodic snowstorm (11 s first delay, 9 s active,
    /// 19 s calm between cycles) applying Petrify 1.25 on touch outside the house/porch,
    /// entrance lock + host dialogue, generator key/gasoline, outdoor generator powering the house,
    /// two floor keys, Мазеллов reveal/aggression and escape north through the storm to the campfire glade.
    /// Host-authoritative state is synced through stage event 19; clients send requests on event 20.
    /// </summary>
    public class GingerbreadHouseRuntime : UltraStageRuntime
    {
        public static GingerbreadHouseRuntime Current;

        // Geometry / references
        public StageEnv env;
        public Vector3 spawnPoint;
        public Vector3 entrancePoint;
        public float entranceRadius = 4.5f;
        public Vector3 generatorPoint;
        public Vector3 campfirePoint;
        public Vector3 safeZoneCenter;
        public float safeZoneRadius = 12f;
        public Vector3[] shelterCenters = new Vector3[0];
        public float shelterRadius = 5.5f;
        public Vector3 manSpawnPoint;
        public Vector3 escapeGatePoint;

        public GameObject frontDoorBlocker;
        public GameObject floor2Blocker;
        public GameObject basementBlocker;
        public GingerbreadHatch hatch;
        public GameObject hatchClosedSign;
        public GameObject hatchOpenSign;
        public GameObject palisadeGate;
        public GameObject manObject;
        public GameObject generatorObject;
        public GingerbreadGenerator generator;
        public UltraBlizzardFx blizzardFx;
        public MazellovMan man;
        public GingerbreadPickup[] pickups = new GingerbreadPickup[0];
        public GameObject[] poweredObjects = new GameObject[0];
        public Light[] poweredLights = new Light[0];
        public TextMesh objectiveText;
        public GameObject[] stormZoneObjects = new GameObject[0];

        public Vector3[] stormZoneCenters = new Vector3[0];
        public Vector3[] stormZoneSizes = new Vector3[0];
        public bool[] stormZoneEscape = new bool[0];
        public Vector3[] pickupPoints = new Vector3[0];
        public Vector3[] cratePoints = new Vector3[0];

        // Storm / Petrify
        public bool stormCycleEnabled = true;
        public bool stormOn;
        public float stormInitialDelay = 11f;
        public float stormOnDuration = 9f;
        public float stormOffDuration = 19f;
        public float stormOffMin = 8f;
        public float stormOffMax = 18f;
        public float stormTouchGrace = 0.5f;
        public float petrifyPerTouch = 1.25f;
        public float stormTimer;
        public int stormTouches;
        public int petrifyPointsApplied;
        public float calmFogStart = 10f;
        public float calmFogEnd = 82f;
        public float stormFogEnd = 30f;
        public float currentFogEnd;

        // Quest state
        public int playersRequired = 1;
        public int playersAtEntrance;
        public bool entranceLocked;
        public bool powerOn;
        public bool floor2Open;
        public bool basementOpen;
        public bool generatorKeyFound;
        public bool gasolineFound;
        public bool floorKey1Found;
        public bool floorKey2Found;
        public bool revealed;
        public bool escapeOpen;
        public bool escaped;
        public int pickupCount;
        public int foodCrateCount;
        public string objective = "";
        public string lastToast = "";

        // Мазеллов
        public int manHits;
        public int lastManDamage;
        public int lastManDamageBucket; // 0 = 15..35 (70%), 1 = 35..70 (25%), 2 = 70..100 (5%)

        private readonly HashSet<int> _entranceActors = new HashSet<int>();
        private readonly HashSet<int> _safeActors = new HashSet<int>();
        private readonly Dictionary<int, float> _lastStormTouch = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _petrifyAcc = new Dictionary<int, float>();
        private System.Random _manRng = new System.Random(424242);
        private float _nextManAttackAt = -99f;
        private bool _ended;
        private AudioSource _blizzardAudio;
        private bool _hasBaseEnv;
        private Color _baseAmbient = Color.white;
        private Color _baseFogColor = Color.white;
        private Color _baseBackground = Color.black;
        private Color _baseSkyTop = Color.black;
        private Color _baseSkyMid = Color.black;
        private Color _baseSkyBottom = Color.black;
        private float _baseFogStart = 10f;
        private float _baseFogEnd = 82f;
        private float _baseFogDensity;
        private int _seed;

        public override void OnStageStart(UltraRunController ctl)
        {
            base.OnStageStart(ctl);
            Current = this;
            _ended = false;
            escaped = false;
            stormOn = false;
            stormTimer = NextStormOffDuration();
            stormTouches = 0;
            petrifyPointsApplied = 0;
            _lastStormTouch.Clear();
            _petrifyAcc.Clear();

            entranceLocked = false;
            _entranceActors.Clear();
            _safeActors.Clear();
            playersAtEntrance = 0;
            powerOn = false;
            floor2Open = false;
            basementOpen = false;
            generatorKeyFound = false;
            gasolineFound = false;
            floorKey1Found = false;
            floorKey2Found = false;
            revealed = false;
            escapeOpen = false;
            pickupCount = 0;
            manHits = 0;
            lastManDamage = 0;
            lastManDamageBucket = 0;
            objective = "";
            lastToast = "";
            _nextManAttackAt = -99f;
            _seed = 0x4D415A + (ctl != null && ctl.Plan != null ? ctl.Plan.Seed : 17) + (ctl != null ? ctl.StageIndex * 131 : 0);
            _manRng = new System.Random(unchecked(_seed));

            if (frontDoorBlocker != null) frontDoorBlocker.SetActive(false);
            if (palisadeGate != null) palisadeGate.SetActive(true);
            if (floor2Blocker != null) floor2Blocker.SetActive(true);
            if (basementBlocker != null) basementBlocker.SetActive(true);
            if (hatch != null) hatch.MarkClosed();
            if (hatchClosedSign != null) hatchClosedSign.SetActive(true);
            if (hatchOpenSign != null) hatchOpenSign.SetActive(false);
            if (generator != null) generator.SetRunning(false);
            if (man != null)
            {
                man.revealed = false;
                man.aggressive = false;
            }
            if (manObject != null) manObject.SetActive(false);
            if (pickups != null)
            {
                for (int i = 0; i < pickups.Length; i++)
                    if (pickups[i] != null)
                    {
                        pickups[i].collected = false;
                        pickups[i].gameObject.SetActive(true);
                    }
            }
            ApplyPoweredVisuals(false);

            if (env != null)
            {
                if (!_hasBaseEnv)
                {
                    _baseAmbient = env.ambient;
                    _baseFogColor = env.fogColor;
                    _baseFogStart = env.fogStart;
                    _baseFogEnd = env.fogEnd;
                    _baseFogDensity = env.fogDensity;
                    _baseBackground = env.backgroundColor;
                    _baseSkyTop = env.skyTop;
                    _baseSkyMid = env.skyMid;
                    _baseSkyBottom = env.skyBottom;
                    _hasBaseEnv = true;
                }
                else
                {
                    // Re-entering the same instance: make sure the previous storm state did not leak into base values.
                    env.ambient = _baseAmbient;
                    env.fogColor = _baseFogColor;
                    env.fogStart = _baseFogStart;
                    env.fogEnd = _baseFogEnd;
                    env.fogDensity = _baseFogDensity;
                    env.backgroundColor = _baseBackground;
                    env.skyTop = _baseSkyTop;
                    env.skyMid = _baseSkyMid;
                    env.skyBottom = _baseSkyBottom;
                }
                calmFogStart = _baseFogStart;
                calmFogEnd = _baseFogEnd;
                stormFogEnd = Mathf.Max(16f, _baseFogEnd * 0.38f);
            }
            ApplyStormVisual();
            if (_blizzardAudio == null) _blizzardAudio = AssetLib.CreateLoop(gameObject, "sfx_blizzard_loop.wav", 0f);
            if (_blizzardAudio != null && !_blizzardAudio.isPlaying) _blizzardAudio.Play();
            SetObjective(Loc.T("gb.obj.approach"));
        }

        public override void OnStageEnd()
        {
            base.OnStageEnd();
            _ended = true;
            escaped = true;
            stormOn = false;
            if (_blizzardAudio != null) { try { _blizzardAudio.Stop(); } catch { } }
            if (blizzardFx != null) blizzardFx.SetStorm(false);
            RestoreBaseEnv();
            if (Current == this) Current = null;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            if (_blizzardAudio != null) { try { _blizzardAudio.Stop(); } catch { } }
            if (blizzardFx != null) blizzardFx.SetStorm(false);
            RestoreBaseEnv();
        }

        private System.Collections.IEnumerator PlayDoorCloseSoon()
        {
            yield return new WaitForSeconds(1.45f);
            try { AssetLib.Play2D("sfx_door_close.wav", 0.58f, 1.0f); } catch { }
        }

        public override void OnControllerUpdate()
        {
            if (!IsCurrent || _ended) return;
            float dt = Time.deltaTime;
            if (IsHostRuntime())
            {
                AdvanceStorm(dt);
                if (!entranceLocked && controller != null) UpdateEntranceScan();
            }

            // Smooth blizzard wind loop: silent inside house/porch/basement or calm phase
            if (_blizzardAudio != null)
            {
                float targetVol = 0f;
                if (stormOn)
                {
                    bool inside = false;
                    try { var lc = Character.localCharacter; if (lc != null) inside = IsInHouseSafe(lc.Center); } catch { }
                    targetVol = inside ? 0.04f : 0.28f;
                }
                _blizzardAudio.volume = Mathf.MoveTowards(_blizzardAudio.volume, targetVol, dt * 0.45f);
            }

            // Positional fallback for storm exposure (trigger volumes handle normal gameplay).
            if (stormOn)
            {
                var lc = Character.localCharacter;
                if (lc != null && lc.data != null && !lc.data.dead && IsExposedToStorm(lc.Center))
                    OnStormTouch(lc);
            }

            if (revealed && !escaped) UpdateSafeZoneScan();

            if (revealed && manObject != null && man != null)
            {
                // Deterministically pick the nearest alive player on the 1st floor / outdoors (tie-break by ActorNr)
                // so every client in multiplayer tracks the exact same target without desync.
                Character chaseTarget = null;
                float bestDist = float.MaxValue;
                int bestActor = int.MaxValue;
                Vector3 mp = manObject.transform.position;
                var all = Character.AllCharacters;
                if (all != null)
                {
                    for (int i = 0; i < all.Count; i++)
                    {
                        var ch = all[i];
                        if (ch == null || ch.data == null || ch.data.dead) continue;
                        Vector3 cp = ch.Center;
                        if (cp.y > 3.8f) continue; // ignore players on the 2nd floor
                        if (IsSafeZone(cp)) continue;
                        float d = FlatDistance(mp, cp);
                        int actor = ch.photonView != null ? ch.photonView.OwnerActorNr : i;
                        if (d < bestDist - 0.05f || (Mathf.Abs(d - bestDist) <= 0.05f && actor < bestActor))
                        {
                            bestDist = d;
                            bestActor = actor;
                            chaseTarget = ch;
                        }
                    }
                }
                if (chaseTarget != null)
                    StepMan(chaseTarget.Center, dt);

                // Each client applies damage strictly to its own local character when within attack range.
                var lc = Character.localCharacter;
                if (lc != null && lc.data != null && !lc.data.dead)
                {
                    Vector3 lp = lc.Center;
                    if (!IsSafeZone(lp) && Time.time >= _nextManAttackAt && FlatDistance(manObject.transform.position, lp) <= man.attackRange && lp.y <= 3.6f && lp.y >= -4.2f)
                    {
                        _nextManAttackAt = Time.time + Mathf.Max(0.2f, man.attackCooldown);
                        double roll = _manRng != null ? _manRng.NextDouble() : 0.5;
                        ManStrike(lc, roll);
                    }
                }
            }
        }

        private bool IsHostRuntime()
        {
            return controller == null || controller.IsHostAuthority;
        }

        private void ToastLocal(string msg, Color c)
        {
            lastToast = msg ?? "";
            var ctl = controller != null ? controller : UltraRunController.Instance;
            if (ctl == null || string.IsNullOrEmpty(msg)) return;
            try { ctl.Toast(msg, c); } catch { }
        }

        private void SetObjective(string text)
        {
            objective = text ?? "";
            if (objectiveText != null)
            {
                try { objectiveText.text = objective; } catch { }
            }
        }

        /// <summary>Compact live status line rendered on the uGUI HUD instead of world billboards.</summary>
        public string GetHudStatus()
        {
            if (escaped) return "<color=#8EE8A8>" + Loc.T("gb.hud.escaped") + "</color>";
            if (revealed) return "<color=#FF6B61>" + Loc.T("gb.hud.hunt") + "</color>";
            if (!entranceLocked)
            {
                return Loc.F("gb.hud.at_entrance", playersAtEntrance, 1);
            }

            string items = "";
            items += (generatorKeyFound ? "<color=#8EE8A8>✓ " : "<color=#C8D2DE>○ ") + Loc.T("gb.item.gen_key") + "</color>";
            items += "  ";
            items += (gasolineFound ? "<color=#8EE8A8>✓ " : "<color=#C8D2DE>○ ") + Loc.T("gb.item.gas") + "</color>";
            items += "  ";
            items += (powerOn ? "<color=#8EE8A8>✓ " : "<color=#C8D2DE>○ ") + Loc.T("gb.item.power") + "</color>";
            if (powerOn)
            {
                items += "  ";
                items += (floorKey1Found ? "<color=#8EE8A8>✓ " : "<color=#C8D2DE>○ ") + Loc.T("gb.item.key_f2") + "</color>";
                items += "  ";
                items += (floorKey2Found ? "<color=#8EE8A8>✓ " : "<color=#C8D2DE>○ ") + Loc.T("gb.item.key_basement") + "</color>";
            }
            return items;
        }

        public int ActorKey(Character c)
        {
            if (c == null) return 0;
            if (c.photonView != null && c.photonView.OwnerActorNr > 0) return c.photonView.OwnerActorNr;
            return c.GetInstanceID();
        }

        public float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // ------------------------------------------------------------------ storm

        public void SetStorm(bool on, bool broadcast)
        {
            bool was = stormOn;
            stormOn = on;
            if (was != on) ApplyStormVisual();
            if (broadcast && IsHostRuntime() && controller != null)
            {
                try { controller.NetStageEvent(19, on ? 1 : 2, 0); } catch { }
            }
        }

        private float NextStormOffDuration()
        {
            float lo = Mathf.Max(0.1f, Mathf.Min(stormOffMin, stormOffMax));
            float hi = Mathf.Max(lo, Mathf.Max(stormOffMin, stormOffMax));
            if (hi - lo < 0.01f) return Mathf.Max(0.1f, stormOffDuration);
            float t = _manRng != null ? (float)_manRng.NextDouble() : UnityEngine.Random.value;
            return lo + t * (hi - lo);
        }

        /// <summary>Advances the host storm cycle by dt seconds; public for deterministic tests.</summary>
        public void AdvanceStorm(float dt)
        {
            if (_ended || !stormCycleEnabled) return;
            if (dt <= 0f) return;
            stormTimer -= dt;
            int guard = 0;
            while (stormTimer <= 0f && guard++ < 8)
            {
                if (stormOn)
                {
                    stormOn = false;
                    stormTimer += NextStormOffDuration();
                    ApplyStormVisual();
                    if (IsHostRuntime() && controller != null)
                    {
                        try { controller.NetStageEvent(19, 2, 0); } catch { }
                    }
                }
                else
                {
                    stormOn = true;
                    stormTimer += Mathf.Max(0.1f, stormOnDuration);
                    ApplyStormVisual();
                    if (IsHostRuntime() && controller != null)
                    {
                        try { controller.NetStageEvent(19, 1, 0); } catch { }
                    }
                }
            }
        }

        /// <summary>
        /// True inside the gingerbread house footprint (all three floors including the stairwell
        /// shaft down to the basement) and on the covered front porch. Frost never applies there.
        /// </summary>
        public bool IsInHouseSafe(Vector3 p)
        {
            // House footprint x[-11.25,11.25], z[5.9,26.3], all floors from the basement floor (y=-3.2)
            // up to the roof ridge; plus the covered front porch under the porch roof.
            if (p.x >= -11.25f && p.x <= 11.25f && p.z >= 5.9f && p.z <= 26.3f && p.y >= -4.2f && p.y <= 16f) return true;
            if (p.x >= -4.5f && p.x <= 4.5f && p.z >= 2.9f && p.z <= 6.3f && p.y >= -1.5f && p.y <= 5.4f) return true;
            return false;
        }

        public bool IsSafeFromStorm(Vector3 p)
        {
            if (IsInHouseSafe(p)) return true;
            if (IsSafeZone(p)) return true;
            if (shelterCenters != null && shelterRadius > 0f)
            {
                float r2 = shelterRadius * shelterRadius;
                for (int i = 0; i < shelterCenters.Length; i++)
                {
                    Vector3 sc = shelterCenters[i];
                    float dx = p.x - sc.x;
                    float dz = p.z - sc.z;
                    if (dx * dx + dz * dz <= r2 && Mathf.Abs(p.y - sc.y) <= 4.0f) return true;
                }
            }
            return false;
        }

        public bool IsExposedToStorm(Vector3 p)
        {
            if (IsSafeFromStorm(p)) return false;
            if (stormZoneCenters == null || stormZoneSizes == null) return false;
            int n = Mathf.Min(stormZoneCenters.Length, stormZoneSizes.Length);
            for (int i = 0; i < n; i++)
            {
                if (stormZoneEscape != null && i < stormZoneEscape.Length && stormZoneEscape[i] && !revealed) continue;
                Vector3 c = stormZoneCenters[i];
                Vector3 s = stormZoneSizes[i];
                if (Mathf.Abs(p.x - c.x) <= s.x * 0.5f &&
                    Mathf.Abs(p.z - c.z) <= s.z * 0.5f &&
                    Mathf.Abs(p.y - c.y) <= s.y * 0.5f + 0.5f)
                    return true;
            }
            return false;
        }

        public bool IsSafeZone(Vector3 p)
        {
            return FlatDistance(p, safeZoneCenter) <= safeZoneRadius;
        }

        /// <summary>Storm touch: adds petrifyPerTouch (1.25) with a per-actor grace, accumulating fractional points and applying whole points through CharacterData.SetPetrify.</summary>
        public void OnStormTouch(Character c)
        {
            if (!stormOn || _ended) return;
            if (c == null || c.data == null || c.data.dead) return;
            if (c.photonView != null && !c.photonView.IsMine) return;
            if (IsSafeFromStorm(c.Center)) return;
            int key = ActorKey(c);
            float last;
            if (_lastStormTouch.TryGetValue(key, out last) && Time.time - last < stormTouchGrace) return;
            _lastStormTouch[key] = Time.time;
            stormTouches++;

            float acc;
            _petrifyAcc.TryGetValue(key, out acc);
            acc += petrifyPerTouch;
            int whole = Mathf.FloorToInt(acc);
            if (whole <= 0)
            {
                _petrifyAcc[key] = acc;
                return;
            }
            acc -= whole;
            _petrifyAcc[key] = acc;

            int cur = c.data.petrifyAmount;
            int next = Mathf.Clamp(cur + whole, 0, 100);
            if (next == cur) return;
            try { c.data.SetPetrify(next); } catch { }
            petrifyPointsApplied += next - cur;
            Plugin.Log?.LogInfo($"[Gingerbread] storm touch actor={key} petrify={cur}->{next} z={c.Center.z:0.0}");
        }

        private void ApplyStormVisual()
        {
            if (blizzardFx != null) blizzardFx.SetStorm(stormOn);
            if (env == null || !_hasBaseEnv) return;
            if (stormOn)
            {
                // Alpine-style whiteout: short blue-white fog, denser exponential haze, dimmed cold ambient and washed-out sky.
                Color stormFog = new Color(0.80f, 0.87f, 0.96f);
                env.fogStart = Mathf.Max(1.5f, calmFogStart * 0.22f);
                env.fogEnd = stormFogEnd;
                env.fogDensity = Mathf.Max(_baseFogDensity, 0.012f) * 2.6f;
                env.fogColor = Color.Lerp(_baseFogColor, stormFog, 0.72f);
                env.ambient = Color.Lerp(_baseAmbient, new Color(0.56f, 0.66f, 0.84f), 0.62f) * 0.80f;
                env.ambient.a = 1f;
                env.backgroundColor = Color.Lerp(_baseBackground, env.fogColor, 0.78f);
                env.skyTop = Color.Lerp(_baseSkyTop, env.fogColor, 0.45f);
                env.skyMid = Color.Lerp(_baseSkyMid, env.fogColor, 0.66f);
                env.skyBottom = Color.Lerp(_baseSkyBottom, env.fogColor, 0.82f);
                currentFogEnd = env.fogEnd;
            }
            else
            {
                env.fogStart = _baseFogStart;
                env.fogEnd = _baseFogEnd;
                env.fogDensity = _baseFogDensity;
                env.fogColor = _baseFogColor;
                env.ambient = _baseAmbient;
                env.backgroundColor = _baseBackground;
                env.skyTop = _baseSkyTop;
                env.skyMid = _baseSkyMid;
                env.skyBottom = _baseSkyBottom;
                currentFogEnd = env.fogEnd;
            }
        }

        private void RestoreBaseEnv()
        {
            if (blizzardFx != null) blizzardFx.SetStorm(false);
            if (env == null || !_hasBaseEnv) return;
            env.fogStart = _baseFogStart;
            env.fogEnd = _baseFogEnd;
            env.fogDensity = _baseFogDensity;
            env.fogColor = _baseFogColor;
            env.ambient = _baseAmbient;
            env.backgroundColor = _baseBackground;
            env.skyTop = _baseSkyTop;
            env.skyMid = _baseSkyMid;
            env.skyBottom = _baseSkyBottom;
            currentFogEnd = env.fogEnd;
        }

        // ------------------------------------------------------------------ entrance

        public bool InEntranceArea(Vector3 p)
        {
            float dx = p.x - entrancePoint.x, dz = p.z - entrancePoint.z;
            return dx * dx + dz * dz <= entranceRadius * entranceRadius && Mathf.Abs(p.y - entrancePoint.y) <= 4f;
        }

        public void NotifyPlayerAtEntrance(Character c)
        {
            if (entranceLocked || c == null || c.data == null || c.data.dead) return;
            int key = ActorKey(c);
            if (!IsHostRuntime())
            {
                _entranceActors.Add(key);
                playersAtEntrance = _entranceActors.Count;
                if (controller != null)
                {
                    try { controller.NetStageEvent(20, 1, key); } catch { }
                }
                return;
            }
            if (c.data == null || c.data.dead) return;
            PruneDeadActors(_entranceActors);
            _entranceActors.Add(key);
            playersAtEntrance = _entranceActors.Count;
            if (playersAtEntrance >= 1)
                LockEntranceAndMeetMan(true);
        }

        private int AlivePlayersRequired()
        {
            int alive = 0;
            if (Character.AllCharacters != null)
            {
                for (int i = 0; i < Character.AllCharacters.Count; i++)
                {
                    var c = Character.AllCharacters[i];
                    if (c != null && c.data != null && !c.data.dead)
                        alive++;
                }
            }
            if (alive > 0) return alive;
            return Mathf.Max(1, playersRequired);
        }

        private void PruneDeadActors(HashSet<int> set)
        {
            if (set == null || set.Count == 0 || Character.AllCharacters == null) return;
            var aliveKeys = new HashSet<int>();
            for (int i = 0; i < Character.AllCharacters.Count; i++)
            {
                var c = Character.AllCharacters[i];
                if (c != null && c.data != null && !c.data.dead)
                    aliveKeys.Add(ActorKey(c));
            }
            if (aliveKeys.Count == 0) return;
            set.RemoveWhere(k => !aliveKeys.Contains(k));
        }

        public void NotifyPlayerLeftEntrance(Character c)
        {
            if (c == null) return;
            int key = ActorKey(c);
            _entranceActors.Remove(key);
            if (entranceLocked) return;
            playersAtEntrance = _entranceActors.Count;
            if (!IsHostRuntime() && controller != null)
            {
                try { controller.NetStageEvent(20, 2, key); } catch { }
            }
        }

        private void UpdateEntranceScan()
        {
            if (entranceLocked) return;
            if (Character.AllCharacters == null || Character.AllCharacters.Count == 0) return;
            int inArea = 0;
            for (int i = 0; i < Character.AllCharacters.Count; i++)
            {
                var c = Character.AllCharacters[i];
                if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead) continue;
                if (InEntranceArea(c.Center))
                {
                    inArea++;
                    _entranceActors.Add(ActorKey(c));
                }
            }
            PruneDeadActors(_entranceActors);
            playersAtEntrance = Mathf.Max(inArea, _entranceActors.Count);
            if (inArea >= 1 || playersAtEntrance >= 1)
                LockEntranceAndMeetMan(true);
        }

        public void LockEntranceAndMeetMan(bool broadcast)
        {
            if (entranceLocked) return;
            entranceLocked = true;
            if (frontDoorBlocker != null) frontDoorBlocker.SetActive(true);
            if (manObject != null)
            {
                manObject.SetActive(true);
                manObject.transform.position = manSpawnPoint;
                manObject.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            }
            if (man != null)
            {
                man.revealed = false;
                man.aggressive = false;
            }
            AssetLib.Play2D("sfx_door_creak.wav", 0.50f, 0.96f);
            StartCoroutine(PlayDoorCloseSoon());
            SetObjective(Loc.T("gb.obj.locked"));
            ToastLocal(Loc.T("gb.toast.locked"), new Color(1f, 0.86f, 0.45f));
            if (broadcast && IsHostRuntime() && controller != null)
            {
                try { controller.NetStageEvent(19, 3, 0); } catch { }
            }
        }

        // ------------------------------------------------------------------ power / pickups

        public void ApplyPoweredVisuals(bool on)
        {
            if (poweredObjects != null)
                for (int i = 0; i < poweredObjects.Length; i++)
                    if (poweredObjects[i] != null) poweredObjects[i].SetActive(on);
            if (poweredLights != null)
                for (int i = 0; i < poweredLights.Length; i++)
                    if (poweredLights[i] != null) poweredLights[i].enabled = on;
        }

        public GingerbreadPickup FindPickup(int netId)
        {
            if (pickups == null) return null;
            for (int i = 0; i < pickups.Length; i++)
                if (pickups[i] != null && pickups[i].netId == netId) return pickups[i];
            return null;
        }

        public bool CollectPickup(Character c, GingerbreadPickup p)
        {
            if (p == null || p.collected) return false;
            if (c == null || c.data == null || c.data.dead) return false;
            if (!IsHostRuntime())
            {
                if (controller != null)
                {
                    try { controller.NetStageEvent(20, 5, p.netId); } catch { }
                }
                return false;
            }
            return ClaimPickupHost(p, true);
        }

        private bool ClaimPickupHost(GingerbreadPickup p, bool broadcast)
        {
            if (p == null || p.collected) return false;
            p.ApplyClaimed();
            ApplyPickupFlag(p.kind);
            pickupCount++;
            string found = p.displayName + " — найден!";
            if (p.kind == GingerbreadPickup.KindGeneratorKey && !gasolineFound) found += " Нужен ещё бензин.";
            else if (p.kind == GingerbreadPickup.KindGasoline && !generatorKeyFound) found += " Нужен ещё ключ зажигания.";
            else if (p.kind == GingerbreadPickup.KindGeneratorKey || p.kind == GingerbreadPickup.KindGasoline) found += " Можно запускать генератор!";
            ToastLocal(found, new Color(0.55f, 1f, 0.62f));
            if (broadcast && controller != null)
            {
                try { controller.NetStageEvent(19, 5, p.netId); } catch { }
            }
            if (powerOn && floorKey1Found && floorKey2Found) RevealMazellov(broadcast);
            return true;
        }

        private void ApplyPickupFlag(int kind)
        {
            switch (kind)
            {
                case GingerbreadPickup.KindGeneratorKey: generatorKeyFound = true; break;
                case GingerbreadPickup.KindGasoline: gasolineFound = true; break;
                case GingerbreadPickup.KindFloorKey1: floorKey1Found = true; break;
                case GingerbreadPickup.KindFloorKey2: floorKey2Found = true; break;
            }
        }

        private void ApplyPickupClaimedById(int id)
        {
            var p = FindPickup(id);
            if (p == null || p.collected) return;
            p.ApplyClaimed();
            ApplyPickupFlag(p.kind);
            pickupCount++;
            ToastLocal(Loc.F("gb.toast.picked", p.displayName), new Color(0.55f, 1f, 0.62f));
            if (floorKey1Found && floorKey2Found && powerOn) SetObjective(Loc.T("gb.obj.keys_found"));
        }

        public bool GeneratorUse(Character c)
        {
            if (powerOn) return true;
            if (!IsHostRuntime())
            {
                if (controller != null)
                {
                    try { controller.NetStageEvent(20, 4, 0); } catch { }
                }
                return false;
            }
            return GeneratorUseHost();
        }

        private bool GeneratorUseHost()
        {
            if (powerOn) return true;
            if (!generatorKeyFound && !gasolineFound)
            {
                ToastLocal(Loc.T("gb.toast.gen_empty"), new Color(1f, 0.86f, 0.45f));
                return false;
            }
            if (!generatorKeyFound)
            {
                ToastLocal(Loc.T("gb.toast.no_gen_key"), new Color(1f, 0.86f, 0.45f));
                return false;
            }
            if (!gasolineFound)
            {
                ToastLocal(Loc.T("gb.toast.no_gas"), new Color(1f, 0.86f, 0.45f));
                return false;
            }
            PowerOn(true);
            return true;
        }

        public void PowerOn(bool broadcast)
        {
            if (powerOn) return;
            powerOn = true;
            floor2Open = true;
            if (floor2Blocker != null) floor2Blocker.SetActive(false);
            // Basement stays locked until the player opens the hatch directly (Hold E).
            if (generator != null) generator.SetRunning(true);
            ApplyPoweredVisuals(true);
            AssetLib.Play2D("sfx_switch_on.wav", 0.65f, 1.0f);
            SetObjective(Loc.T("gb.obj.power_on"));
            ToastLocal(Loc.T("gb.toast.power_on"), new Color(0.55f, 1f, 0.62f));
            if (broadcast && IsHostRuntime() && controller != null)
            {
                try { controller.NetStageEvent(19, 4, 0); } catch { }
            }
            if (floorKey1Found && floorKey2Found && !revealed) RevealMazellov(broadcast);
        }

        /// <summary>Opens the basement hatch (idempotent): clears the blocker collider, swaps the signs and marks the hatch opened.</summary>
        public void OpenBasement(bool broadcast)
        {
            bool wasOpen = basementOpen;
            if (!wasOpen) AssetLib.Play2D("sfx_door_creak.wav", 0.42f, 1.08f);
            basementOpen = true;
            if (basementBlocker != null) basementBlocker.SetActive(false);
            if (hatch != null) hatch.MarkOpened();
            if (hatchClosedSign != null) hatchClosedSign.SetActive(false);
            if (hatchOpenSign != null) hatchOpenSign.SetActive(true);
            if (!wasOpen && broadcast && IsHostRuntime() && controller != null)
            {
                try { controller.NetStageEvent(19, 7, 0); } catch { }
            }
        }

        /// <summary>Hold-E hatch interaction: locked until the generator is running; clients ask the host.</summary>
        public bool TryOpenBasement(Character interactor)
        {
            if (basementOpen)
            {
                OpenBasement(false);
                return true;
            }
            if (!powerOn)
            {
                ToastLocal(Loc.T("gb.toast.hatch_locked"), new Color(1f, 0.86f, 0.45f));
                return false;
            }
            if (!IsHostRuntime())
            {
                if (controller != null)
                {
                    try { controller.NetStageEvent(20, 6, 0); } catch { }
                }
                return false;
            }
            OpenBasement(true);
            return true;
        }

        // ------------------------------------------------------------------ reveal / escape

        public void RevealMazellov(bool broadcast)
        {
            if (revealed) return;
            if (!powerOn || !floorKey1Found || !floorKey2Found) return;
            ApplyRevealState(broadcast);
        }

        private void ApplyRevealState(bool broadcast)
        {
            if (revealed) return;
            revealed = true;
            escapeOpen = true;
            if (palisadeGate != null) palisadeGate.SetActive(false);
            if (manObject != null)
            {
                manObject.SetActive(true);
                manObject.transform.position = manSpawnPoint;
            }
            if (man != null)
            {
                man.revealed = true;
                man.aggressive = true;
            }
            if (stormCycleEnabled && !stormOn) stormTimer = Mathf.Min(stormTimer, 1.5f);
            SetObjective(Loc.T("gb.obj.reveal"));
            ToastLocal(Loc.T("gb.toast.reveal"), new Color(1f, 0.42f, 0.38f));
            if (broadcast && IsHostRuntime() && controller != null)
            {
                try { controller.NetStageEvent(19, 6, 0); } catch { }
            }
        }

        // ------------------------------------------------------------------ escape / safe glade

        private void UpdateSafeZoneScan()
        {
            var all = Character.AllCharacters;
            if (all == null || all.Count == 0) return;
            int alive = 0, inside = 0;
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead) continue;
                alive++;
                if (IsSafeZone(c.Center))
                {
                    inside++;
                    _safeActors.Add(ActorKey(c));
                }
            }
            if (alive > 0 && inside >= alive) MarkEscaped();
        }

        /// <summary>Records a player reaching the campfire glade; all required players safe marks the escape complete.</summary>
        public bool NotifyPlayerSafe(Character c)
        {
            if (c == null || c.data == null || c.data.dead) return false;
            if (!revealed) return false;
            PruneDeadActors(_safeActors);
            _safeActors.Add(ActorKey(c));
            if (_safeActors.Count >= AlivePlayersRequired()) MarkEscaped();
            return escaped;
        }

        private void MarkEscaped()
        {
            if (escaped) return;
            escaped = true;
            SetObjective(Loc.T("gb.obj.escaped"));
            ToastLocal(Loc.T("gb.toast.escaped"), new Color(0.55f, 1f, 0.62f));
        }

        // ------------------------------------------------------------------ Мазеллов chase / damage

        public static int RollManDamage(System.Random rng, double roll)
        {
            if (rng == null) rng = new System.Random(12345);
            if (roll < 0.05) return rng.Next(70, 101); // 5%: 70..100 HP
            if (roll < 0.30) return rng.Next(35, 71);  // 25%: 35..70 HP
            return rng.Next(15, 36);                   // 70%: 15..35 HP
        }

        public void StepMan(Vector3 targetPos, float dt)
        {
            if (manObject == null || dt <= 0f) return;
            // Keep Mazellov grounded on the 1st floor / snow level — do not go up to the 2nd floor.
            if (targetPos.y > 3.8f) return;
            Vector3 p = manObject.transform.position;
            float speed = man != null ? man.chaseSpeed : 3.6f;

            Vector3 d = targetPos - p;
            d.y = 0f;
            float dist = d.magnitude;
            float stop = 0.85f;
            Vector3 np = p;
            if (dist >= 0.001f && dist > stop)
            {
                float step = Mathf.Min(dist - stop, speed * dt);
                np = p + (d / dist) * step;
                manObject.transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
            }
            np.y = 0f;
            // During the hunt (revealed) there are no X/Z bounds so he chases through the entire escape route.
            if (!revealed)
            {
                np.x = Mathf.Clamp(np.x, -26f, 26f);
                np.z = Mathf.Clamp(np.z, -38f, 96f);
            }
            manObject.transform.position = np;
        }

        /// <summary>Applies one Мазеллов hit using roll in [0,1): 5% 70-100 HP, 25% 35-70 HP, 70% 15-35 HP.</summary>
        public int ManStrike(Character c, double roll)
        {
            if (_ended) return 0;
            if (c == null || c.data == null || c.data.dead) return 0;
            if (IsSafeZone(c.Center)) return 0;
            int hp = RollManDamage(_manRng, roll);
            lastManDamage = hp;
            lastManDamageBucket = roll < 0.05 ? 2 : (roll < 0.30 ? 1 : 0);
            manHits++;
            float amount = hp / 100f;
            string msg = "Мазеллов ударил! −" + hp + " HP";
            Plugin.Log?.LogInfo($"[Gingerbread] ManStrike hp={hp} targetY={c.Center.y:0.00} dist={FlatDistance(manObject != null ? manObject.transform.position : c.Center, c.Center):0.00}");
            var ctl = controller != null ? controller : UltraRunController.Instance;
            float before = -1f, after = -1f;
            try { if (c.refs != null && c.refs.afflictions != null) before = c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury); } catch { }
            if (ctl != null)
            {
                try { ctl.DamageLocalCharacter(c, amount, msg); } catch { }
            }
            else
            {
                try
                {
                    var aff = c.refs != null ? c.refs.afflictions : null;
                    if (aff != null)
                    {
                        float cur = aff.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);
                        aff.SetStatus(CharacterAfflictions.STATUSTYPE.Injury, Mathf.Clamp01(cur + amount), true);
                    }
                }
                catch { }
            }
            if (hp >= 100 && !c.data.dead && c.refs != null && c.refs.afflictions != null)
            {
                try { c.refs.afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Injury, 1f, true); } catch { }
            }
            try { if (c.refs != null && c.refs.afflictions != null) after = c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury); } catch { }
            Plugin.Log?.LogInfo($"[Gingerbread] ManStrike applied hp={hp} injury={before:F3}->{after:F3} dead={c.data.dead}");
            return hp;
        }

        // ------------------------------------------------------------------ network events

        public override void OnNetEvent(byte type, int a, int b)
        {
            if (type == 19)
            {
                switch (a)
                {
                    case 1: SetStorm(true, false); break;
                    case 2: SetStorm(false, false); break;
                    case 3: LockEntranceAndMeetMan(false); break;
                    case 4: PowerOn(false); break;
                    case 5: ApplyPickupClaimedById(b); break;
                    case 6: ApplyRevealState(false); break;
                    case 7: OpenBasement(false); break;
                }
                return;
            }
            if (type == 20)
            {
                if (!IsHostRuntime()) return;
                switch (a)
                {
                    case 1:
                        if (!entranceLocked)
                        {
                            _entranceActors.Add(b);
                            PruneDeadActors(_entranceActors);
                            playersAtEntrance = _entranceActors.Count;
                            UpdateEntranceScan();
                            if (!entranceLocked && playersAtEntrance >= 1)
                                LockEntranceAndMeetMan(true);
                        }
                        break;
                    case 2:
                        _entranceActors.Remove(b);
                        if (!entranceLocked) playersAtEntrance = _entranceActors.Count;
                        break;
                    case 4: GeneratorUseHost(); break;
                    case 5:
                    {
                        var p = FindPickup(b);
                        if (p != null) ClaimPickupHost(p, true);
                        break;
                    }
                    case 6:
                        TryOpenBasement(null);
                        break;
                }
            }
        }
    }

    /// <summary>Leaves pooled alternating footprints in the outdoor snow for all players and Mazellov.</summary>
    public class SnowFootprintTracker : MonoBehaviour
    {
        public GingerbreadHouseRuntime runtime;
        private const int PoolSize = 180;
        private const float StepSpacing = 0.72f;
        private const float Lifetime = 36f;

        private struct Mark
        {
            public GameObject go;
            public Renderer r;
            public float spawnedAt;
        }

        private Mark[] _pool;
        private int _cursor;
        private Material _mat;
        private readonly Dictionary<int, Vector3> _lastPos = new Dictionary<int, Vector3>();
        private readonly Dictionary<int, int> _side = new Dictionary<int, int>();
        private float _nextScan;

        private void Awake()
        {
            var shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Standard");
            _mat = new Material(shader);
            _mat.color = new Color(0.28f, 0.36f, 0.50f, 0.92f);
            _mat.renderQueue = 3000;

            _pool = new Mark[PoolSize];
            for (int i = 0; i < PoolSize; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = "SnowPrint_" + i;
                go.transform.SetParent(transform, false);
                var col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
                go.transform.localScale = new Vector3(0.32f, 0.52f, 1f);
                var r = go.GetComponent<Renderer>();
                if (r != null)
                {
                    r.sharedMaterial = _mat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                go.SetActive(false);
                _pool[i] = new Mark { go = go, r = r, spawnedAt = -999f };
            }
        }

        private void OnDestroy()
        {
            if (_mat != null) { try { Destroy(_mat); } catch { } _mat = null; }
        }

        private void Update()
        {
            float now = Time.time;
            for (int i = 0; i < _pool.Length; i++)
            {
                if (_pool[i].go != null && _pool[i].go.activeSelf && now - _pool[i].spawnedAt > Lifetime)
                    _pool[i].go.SetActive(false);
            }

            if (now < _nextScan) return;
            _nextScan = now + 0.08f;

            var rt = runtime != null ? runtime : GingerbreadHouseRuntime.Current;
            if (rt == null) return;

            try
            {
                var chars = Character.AllCharacters;
                if (chars != null)
                {
                    for (int i = 0; i < chars.Count; i++)
                    {
                        var c = chars[i];
                        if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead) continue;
                        int id = c.photonView != null ? c.photonView.OwnerActorNr : (i + 1);
                        TryStamp(id, c.Center, rt, now, 0.16f);
                    }
                }
            }
            catch { }

            if (rt.manObject != null && rt.manObject.activeInHierarchy)
            {
                TryStamp(9999, rt.manObject.transform.position + Vector3.up * 0.5f, rt, now, 0.20f);
            }
        }

        private void TryStamp(int id, Vector3 center, GingerbreadHouseRuntime rt, float now, float sideOffset)
        {
            if (center.y > 3.2f || center.y < -0.6f) return;
            if (rt.IsInHouseSafe(center)) return;

            Vector3 flat = new Vector3(center.x, 0.095f, center.z);
            Vector3 prev;
            if (!_lastPos.TryGetValue(id, out prev))
            {
                _lastPos[id] = flat;
                _side[id] = 1;
                return;
            }
            Vector3 delta = flat - prev;
            float dist = delta.magnitude;
            if (dist < StepSpacing) return;
            if (dist > 8f)
            {
                _lastPos[id] = flat;
                return;
            }

            _lastPos[id] = flat;
            Vector3 fwd = delta / dist;
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            int s = 1;
            _side.TryGetValue(id, out s);
            _side[id] = -s;

            Vector3 printPos = flat + right * (s * sideOffset);
            var m = _pool[_cursor];
            _cursor = (_cursor + 1) % _pool.Length;
            if (m.go == null) return;
            m.go.transform.position = printPos;
            m.go.transform.rotation = Quaternion.Euler(90f, Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg, 0f);
            m.spawnedAt = now;
            m.go.SetActive(true);
            _pool[(_cursor - 1 + _pool.Length) % _pool.Length] = m;
        }
    }
}

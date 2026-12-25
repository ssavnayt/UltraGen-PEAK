using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;

namespace UltraGen
{
    public static class HazardUtil
    {
        private static readonly System.Reflection.FieldInfo FiCharIsScoutmaster =
            typeof(Character).GetField("isScoutmaster", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        private static readonly System.Reflection.PropertyInfo PiCharIsScoutmaster =
            typeof(Character).GetProperty("isScoutmaster", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        private static readonly System.Reflection.FieldInfo FiDataIsScoutmaster =
            typeof(CharacterData).GetField("isScoutmaster", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

        /// <summary>True for the vanilla Scoutmaster or any bot/AI Character that must not trigger player hazards, drops, or counters.</summary>
        public static bool IsScoutmasterOrBot(Character c)
        {
            if (c == null) return false;
            try { if (c.isBot) return true; } catch { }
            try
            {
                if (FiCharIsScoutmaster != null && FiCharIsScoutmaster.GetValue(c) is bool cb && cb) return true;
                if (PiCharIsScoutmaster != null && PiCharIsScoutmaster.GetValue(c, null) is bool cp && cp) return true;
            }
            catch { }
            try
            {
                if (c.data != null && FiDataIsScoutmaster != null && FiDataIsScoutmaster.GetValue(c.data) is bool db && db) return true;
            }
            catch { }
            try { if (c.GetComponent<Scoutmaster>() != null) return true; } catch { }
            try
            {
                if (c.name != null && c.name.IndexOf("Scoutmaster", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            catch { }
            return false;
        }

        public static bool IsRealPlayer(Character c) => c != null && !IsScoutmasterOrBot(c);

        public static Character CharacterFromCollider(Collider other)
        {
            if (other == null) return null;
            try
            {
                if (CharacterRagdoll.TryGetCharacterFromCollider(other, out var c) && c != null) return c;
            }
            catch { }
            var p = other.GetComponentInParent<Character>();
            return p;
        }

        /// <summary>Room-synchronized clock so blinking/moving obstacles stay in phase across all clients.</summary>
        private static double _lastPhotonTime = -1.0;
        private static double _lastPhotonLocal = -1.0;
        public static double SyncTime()
        {
            try
            {
                if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
                {
                    double pt = PhotonNetwork.Time;
                    double lt = Time.timeAsDouble;
                    if (_lastPhotonTime < 0.0 || pt > _lastPhotonTime + 0.0001 || (lt - _lastPhotonLocal) < 0.35)
                    {
                        if (pt != _lastPhotonTime) { _lastPhotonTime = pt; _lastPhotonLocal = lt; }
                        if (pt > 0.001) return pt;
                    }
                }
            }
            catch { }
            return Time.timeAsDouble;
        }
    }

    /// <summary>Marks a respawn point for the current stage (obby, tower, lava, train stations...).</summary>
    public class UltraCheckpoint : MonoBehaviour
    {
        public Vector3 respawnPoint;
        public float yaw;
        public string label = "Чекпоинт";
        /// <summary>If true, each player receives one vanilla Bandage on the ground under their feet when activating this checkpoint (host-authoritative, once per player per stage).</summary>
        public bool giveBandage;
        private readonly HashSet<int> _bandagedActors = new HashSet<int>();
        private float _lastNotify;
        private BoxCollider _box;
        private float _nextScan;

        private void Awake() { _box = GetComponent<BoxCollider>(); }

        private AudioSource _driveLoop;
        private void Start()
        {
            try
            {
                _driveLoop = AssetLib.CreateLoop(gameObject, "sfx_car_drive.wav", 0.24f);
                if (_driveLoop != null)
                {
                    _driveLoop.spatialBlend = 1f;
                    _driveLoop.rolloffMode = AudioRolloffMode.Logarithmic;
                    _driveLoop.minDistance = 4f;
                    _driveLoop.maxDistance = 30f;
                    _driveLoop.dopplerLevel = 0f;
                    _driveLoop.time = UnityEngine.Random.Range(0f, Mathf.Max(0.1f, _driveLoop.clip != null ? _driveLoop.clip.length : 1f));
                }
            }
            catch { }
        }

        private void OnTriggerEnter(Collider other) { Touch(other); }
        private void OnTriggerStay(Collider other) { Touch(other); }

        private void Update()
        {
            if (_box == null || Time.time < _nextScan) return;
            _nextScan = Time.time + 0.12f;
            var c = Character.localCharacter;
            if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead || !c.photonView.IsMine) return;
            Vector3 center = c.Center;
            if (ContainsPoint(center) || ContainsPoint(center + Vector3.down * 0.55f))
                ActivateFor(c);
        }

        private bool ContainsPoint(Vector3 worldPos)
        {
            Vector3 d = transform.InverseTransformPoint(worldPos) - _box.center;
            Vector3 h = _box.size * 0.5f;
            return Mathf.Abs(d.x) <= h.x && Mathf.Abs(d.y) <= h.y && Mathf.Abs(d.z) <= h.z;
        }

        private void Touch(Collider other)
        {
            var c = HazardUtil.CharacterFromCollider(other);
            if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead || !c.photonView.IsMine) return;
            ActivateFor(c);
        }

        private void ActivateFor(Character c)
        {
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            if (Time.time - _lastNotify < 0.5f) return;
            _lastNotify = Time.time;
            ctl.SetCheckpoint(respawnPoint, yaw, label);
            int actor = c.photonView.OwnerActorNr;
            if (giveBandage && !_bandagedActors.Contains(actor) && ctl.GrantBandage(c, respawnPoint))
            {
                _bandagedActors.Add(actor);
                ctl.Toast("Чекпоинт: " + label + " · +1 бинт на земле", new Color(0.55f, 1f, 0.62f));
            }
        }
    }

    /// <summary>Instantly fails a parkour/tower obstacle: warps the player back to the stage checkpoint.</summary>
    public class UltraKillZone : MonoBehaviour
    {
        public string message = "Ай! Возврат к чекпоинту";
        /// <summary>Optional HP damage as a 0..1 fraction (0.025 = 2.5 HP). Applied before the checkpoint warp.</summary>
        public float damage = 0f;
        private BoxCollider _box;
        private float _nextScan;

        private void Awake()
        {
            _box = GetComponent<BoxCollider>();
        }

        private void OnTriggerEnter(Collider other) { Touch(other); }
        private void OnTriggerStay(Collider other) { Touch(other); }

        private void Update()
        {
            // Fallback local-space check so remote clients reliably hit killbricks and spinner bars
            // even if Unity trigger callbacks are skipped for their ragdoll/capsule colliders.
            if (_box == null) return;
            if (Time.time < _nextScan && _nextScan - Time.time < 1f) return;
            _nextScan = Time.time + 0.06f;
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead || (c.photonView != null && !c.photonView.IsMine)) return;
            Vector3 center = c.Center;
            if (ContainsPoint(center) || ContainsPoint(center + Vector3.down * 0.55f))
                ctl.OnObstacleKill(c, message, damage);
        }

        private bool ContainsPoint(Vector3 worldPos)
        {
            Vector3 d = transform.InverseTransformPoint(worldPos) - _box.center;
            Vector3 h = _box.size * 0.5f;
            return Mathf.Abs(d.x) <= h.x && Mathf.Abs(d.y) <= h.y && Mathf.Abs(d.z) <= h.z;
        }

        private void Touch(Collider other)
        {
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            var c = HazardUtil.CharacterFromCollider(other);
            if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead || !c.photonView.IsMine) return;
            ctl.OnObstacleKill(c, message, damage);
        }
    }

    /// <summary>Rotates around a local axis (spinning kill bars, decorative fan blades...).</summary>
    public class UltraSpinner : MonoBehaviour
    {
        public Vector3 axis = Vector3.up;
        public float degreesPerSecond = 90f;
        private Quaternion _baseLocalRot;
        private bool _hasBaseRot;

        private void Awake()
        {
            _baseLocalRot = transform.localRotation;
            _hasBaseRot = true;
        }

        private void Update()
        {
            if (!_hasBaseRot) { _baseLocalRot = transform.localRotation; _hasBaseRot = true; }
            Vector3 ax = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.up;
            float angle = (float)((HazardUtil.SyncTime() * degreesPerSecond) % 360.0);
            transform.localRotation = _baseLocalRot * Quaternion.AngleAxis(angle, ax);
        }
    }

    /// <summary>Oscillates local position around a center (crushers, platforms, monster parts...).</summary>
    public class UltraOscillator : MonoBehaviour
    {
        public Vector3 center;
        public Vector3 amplitude = new Vector3(0f, 2f, 0f);
        public float speed = 1f;
        public float phase = 0f;
        public bool worldSpace = false;
        private void Update()
        {
            float s = Mathf.Sin((float)((HazardUtil.SyncTime() + phase) * speed));
            Vector3 off = amplitude * s;
            if (worldSpace)
            {
                if (center == Vector3.zero) center = transform.position;
                transform.position = center + off;
            }
            else
            {
                if (center == Vector3.zero) center = transform.localPosition;
                transform.localPosition = center + off;
            }
        }
    }

    /// <summary>Toggles objects on/off periodically (laser grids, blinking lights).</summary>
    public class UltraBlinker : MonoBehaviour
    {
        public GameObject[] targets;
        public float onTime = 1.2f;
        public float offTime = 1.2f;
        public float offset = 0f;
        public bool startOn = true;

        private void Update()
        {
            if (targets == null || targets.Length == 0) return;
            double period = Mathf.Max(0.05f, onTime + offTime);
            double t = (HazardUtil.SyncTime() + offset) % period;
            if (t < 0.0) t += period;
            bool on = startOn ? (t < onTime) : !(t < onTime);
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null && targets[i].activeSelf != on) targets[i].SetActive(on);
            }
        }
    }

    /// <summary>
    /// Step-triggered crumbling platform (Roblox chapter 11 and Tower of Hell traps).
    /// Shakes briefly when a character stands on top, drops away, then respawns at its original pose.
    /// Simulation is deterministic on every client because it inspects the synced Character.AllCharacters list.
    /// </summary>
    public class UltraFallingPlatform : MonoBehaviour
    {
        public float preFallDelay = 0.34f;
        public float fallSpeed = 13f;
        public float respawnDelay = 2.6f;
        public float fallDistance = 14f;
        public float edgeMargin = 0.12f;
        public float jitter = 0.045f;
        public bool onlyLocalPlayer = false;

        private Vector3 _basePos;
        private Quaternion _baseRot;
        private Renderer[] _rends;
        private Collider[] _cols;
        private bool _armed;
        private bool _dropped;
        private float _triggeredAt = -1f;
        private float _respawnAt = -1f;
        private float _fallingSince;
        private float _nextScan;

        private void Start()
        {
            _basePos = transform.position;
            _baseRot = transform.rotation;
            _rends = GetComponentsInChildren<Renderer>(true);
            _cols = GetComponentsInChildren<Collider>(true);
            _armed = true;
        }

        private bool CharacterOnTop(Collider col, Character c)
        {
            if (c == null || c.data == null || c.data.dead || c.data.passedOut) return false;
            Vector3 p = c.Center;
            Bounds b = col.bounds;
            if (p.x < b.min.x + edgeMargin || p.x > b.max.x - edgeMargin) return false;
            if (p.z < b.min.z + edgeMargin || p.z > b.max.z - edgeMargin) return false;
            // torso center sits roughly 0.9-1.6 m above the feet when standing on the top surface
            return p.y > b.max.y + 0.30f && p.y < b.max.y + 1.95f;
        }

        private bool AnyCharacterOnTop()
        {
            if (_cols == null || _cols.Length == 0) return false;
            Collider box = _cols[0];
            var list = Character.AllCharacters;
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c == null) continue;
                if (onlyLocalPlayer && c != Character.localCharacter) continue;
                for (int k = 0; k < _cols.Length; k++)
                {
                    if (_cols[k] != null && _cols[k].enabled && CharacterOnTop(_cols[k], c)) return true;
                }
            }
            return false;
        }

        private void Update()
        {
            if (!_armed) return;
            if (_dropped)
            {
                float dt = Time.deltaTime;
                float fallen = (_basePos.y - transform.position.y);
                if (fallen < fallDistance)
                {
                    transform.position += Vector3.down * (fallSpeed * (0.6f + (Time.time - _fallingSince) * 1.8f) * dt);
                }
                else if (_respawnAt < 0f)
                {
                    _respawnAt = Time.time + respawnDelay;
                    SetVisible(false);
                }
                if (_respawnAt > 0f && Time.time >= _respawnAt)
                    Respawn();
                return;
            }
            if (_triggeredAt > 0f)
            {
                float t = Time.time - _triggeredAt;
                if (t >= preFallDelay)
                {
                    _triggeredAt = -1f;
                    _dropped = true;
                    _fallingSince = Time.time;
                    _respawnAt = -1f;
                }
                else
                {
                    transform.position = _basePos + Vector3.up * (Mathf.Sin(Time.time * 58f) * jitter) + Vector3.right * (Mathf.Cos(Time.time * 47f) * jitter * 0.6f);
                }
                return;
            }
            if (Time.time < _nextScan) return;
            _nextScan = Time.time + 0.05f;
            if (AnyCharacterOnTop())
            {
                _triggeredAt = Time.time;
            }
        }

        private void SetVisible(bool on)
        {
            if (_rends != null) for (int i = 0; i < _rends.Length; i++) if (_rends[i] != null) _rends[i].enabled = on;
            if (_cols != null) for (int i = 0; i < _cols.Length; i++) if (_cols[i] != null) _cols[i].enabled = on;
        }

        private void Respawn()
        {
            transform.position = _basePos;
            transform.rotation = _baseRot;
            _dropped = false;
            _triggeredAt = -1f;
            _respawnAt = -1f;
            SetVisible(true);
        }
    }

    /// <summary>Moving hazard vehicle: cars on Crossy Road, trains and cars in Train Tunnels. Moves along one axis and wraps around.</summary>
    public class UltraVehicle : MonoBehaviour
    {
        public static readonly List<UltraVehicle> All = new List<UltraVehicle>();
        public int axis = 0; // 0 = X, 2 = Z
        public float minPos = -40f;
        public float maxPos = 40f;
        public float speed = 8f; // signed
        public float damage = 0.5f;
        public float hitCooldown = 1.0f;
        public float knockback = 9f;
        public string message = "Машина сбила! −50 HP";
        public bool onlyWhenMoving = true;
        // vehicle kind and traffic behaviour (Long Road)
        public VehicleKind kind = VehicleKind.Car;
        public float halfLength = 2.2f;
        public bool useSpawnCycle = false;
        public float firstSpawnDelay = 0f;
        public float respawnDelayMin = 2.5f;
        public float respawnDelayMax = 9f;
        public bool roadMode = false;          // car-following so mixed speeds never collide
        public bool accidentEnabled = false;
        public float accidentChance = 0.02f;
        public int rngSeed = 0;
        // optional lane change: smooth lateral shift after part of the route (Long Road)
        public int lateralAxis = -1;
        public float lateralDelta = 0f;
        public float lateralStart = 0.26f;
        public float lateralEnd = 0.52f;

        private float _coord;
        private float _lateralBase;
        private Rigidbody _rb;
        private BoxCollider _box;
        private Renderer[] _rends;
        private Collider[] _cols;
        private bool _inited;
        private bool _hasPrev;
        private bool _waiting;
        private bool _accidentRolled;
        private bool _accidentSpinning;
        private float _nextSpawnAt = -1f;
        private float _accidentAt = 0.5f;
        private float _accidentYaw;
        private Quaternion _baseRot = Quaternion.identity;
        private System.Random _rng;
        private Vector3 _prevPos;

        private void EnsureInit()
        {
            if (_inited) return;
            _inited = true;
            _rb = GetComponent<Rigidbody>();
            if (_rb == null)
            {
                _rb = gameObject.AddComponent<Rigidbody>();
            }
            _rb.isKinematic = true;
            _rb.useGravity = false;
            _box = GetComponent<BoxCollider>();
            _rends = GetComponentsInChildren<Renderer>(true);
            _cols = GetComponentsInChildren<Collider>(true);
            _baseRot = transform.rotation;
            _coord = transform.position[axis];
            if (lateralAxis >= 0) _lateralBase = transform.position[lateralAxis];
            _prevPos = transform.position;
            _hasPrev = true;
            if (!All.Contains(this)) All.Add(this);
            _rng = new System.Random(rngSeed != 0 ? rngSeed : name.GetHashCode());
            if (useSpawnCycle)
            {
                _nextSpawnAt = Time.time + Mathf.Max(0f, firstSpawnDelay);
                if (firstSpawnDelay > 0.05f)
                {
                    _waiting = true;
                    SetActiveVisualCollide(false);
                }
            }
            if (accidentEnabled)
            {
                _accidentAt = 0.30f + (float)_rng.NextDouble() * 0.45f;
                _accidentSpinning = _rng.NextDouble() < accidentChance;
            }
        }

        private void OnDestroy()
        {
            All.Remove(this);
        }

        private void SetActiveVisualCollide(bool on)
        {
            if (_rends != null)
                for (int i = 0; i < _rends.Length; i++) if (_rends[i] != null) _rends[i].enabled = on;
            if (_cols != null)
                for (int i = 0; i < _cols.Length; i++) if (_cols[i] != null) _cols[i].enabled = on;
        }

        private void SpawnNow()
        {
            // Don't pop in on top of another vehicle in the same lane: wait ~1 s and try again.
            Vector3 myPos = transform.position;
            float entry = speed >= 0f ? minPos : maxPos;
            float safeGap = halfLength * 2f + 7f;
            for (int i = 0; i < All.Count; i++)
            {
                var v = All[i];
                if (v == null || v == this || !v._inited || v._waiting) continue;
                if (v.axis != axis || Mathf.Sign(v.speed) != Mathf.Sign(speed)) continue;
                if (Mathf.Abs(v.transform.position.z - myPos.z) > 3.0f) continue;
                if (Mathf.Abs(v._coord - entry) < safeGap)
                {
                    _nextSpawnAt = Time.time + 1.0f;
                    return;
                }
            }
            _waiting = false;
            _accidentSpinning = false;
            _accidentRolled = false;
            _accidentYaw = 0f;
            if (accidentEnabled && _rng != null)
            {
                _accidentSpinning = _rng.NextDouble() < accidentChance;
                _accidentAt = 0.25f + (float)_rng.NextDouble() * 0.55f;
            }
            _coord = speed >= 0f ? minPos : maxPos;
            Vector3 pos = transform.position;
            pos[axis] = _coord;
            if (lateralAxis >= 0) pos[lateralAxis] = _lateralBase;
            transform.position = pos;
            transform.rotation = _baseRot;
            transform.localScale = transform.localScale; // keep scale untouched
            SetActiveVisualCollide(true);
            _prevPos = pos;
            _hasPrev = false;
            _nextSpawnAt = -1f;
        }

        private void BeginWait(float delay)
        {
            _waiting = true;
            _nextSpawnAt = Time.time + Mathf.Max(0.4f, delay);
            SetActiveVisualCollide(false);
            _hasPrev = false;
        }

        private float FollowingSpeedMultiplier(float loopSpan, float dir)
        {
            float best = float.MaxValue;
            Vector3 myPos = transform.position;
            for (int i = 0; i < All.Count; i++)
            {
                var v = All[i];
                if (v == null || v == this || !v._inited || v._waiting) continue;
                if (Mathf.Sign(v.speed) != Mathf.Sign(speed)) continue;
                if (v.axis != axis) continue;
                // Same physical lane (allows for a vehicle that is mid lane-change).
                if (Mathf.Abs(v.transform.position.z - myPos.z) > 3.0f) continue;
                float ahead = (v._coord - _coord) * dir;
                if (loopSpan > 0.001f)
                {
                    if (ahead < -loopSpan * 0.5f) ahead += loopSpan;
                    if (ahead > loopSpan * 0.5f) ahead -= loopSpan;
                }
                if (ahead > 0.01f && ahead < best) best = ahead;
            }
            float safe = halfLength + 2.2f + 4.0f;
            if (best < safe * 2.2f)
            {
                float mul = Mathf.Clamp01((best - safe * 0.85f) / (safe * 0.9f));
                return mul;
            }
            return 1f;
        }

        private void FixedUpdate()
        {
            EnsureInit();
            if (_waiting)
            {
                if (_nextSpawnAt < 0f || Time.time < _nextSpawnAt) return;
                SpawnNow();
            }
            Vector3 before = transform.position;
            float loopSpan = maxPos - minPos;
            float dir = Mathf.Sign(speed);
            float moveSpeed = speed;
            float progress = loopSpan > 0.001f
                ? (dir > 0f ? (_coord - minPos) / loopSpan : (maxPos - _coord) / loopSpan)
                : 0f;
            if (roadMode && _inited)
            {
                float mult = FollowingSpeedMultiplier(loopSpan, dir);
                moveSpeed *= mult;
            }
            if (_accidentSpinning && !_accidentRolled && progress >= _accidentAt)
            {
                _accidentRolled = true;
                // Spin-out accident: the car loses control and crawls to a sideways stop.
                moveSpeed *= 0.22f;
            }
            if (_accidentRolled)
            {
                _accidentYaw += 260f * Time.fixedDeltaTime;
                transform.rotation = _baseRot * Quaternion.Euler(0f, _accidentYaw, 0f);
                moveSpeed *= 0.25f;
            }
            _coord += moveSpeed * Time.fixedDeltaTime;
            bool wrapped = false;
            if (loopSpan > 0.001f)
            {
                if (_coord > maxPos) { _coord -= loopSpan; wrapped = true; }
                else if (_coord < minPos) { _coord += loopSpan; wrapped = true; }
            }
            Vector3 p = before;
            p[axis] = _coord;
            if (lateralAxis >= 0 && Mathf.Abs(lateralDelta) > 0.001f && maxPos - minPos > 0.5f)
            {
                float prog = speed >= 0f ? (_coord - minPos) / (maxPos - minPos) : (maxPos - _coord) / (maxPos - minPos);
                float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(lateralStart, lateralEnd, prog));
                p[lateralAxis] = _lateralBase + lateralDelta * k;
            }
            transform.position = p;
            if (wrapped && useSpawnCycle)
            {
                float delay = respawnDelayMin + (float)(_rng != null ? _rng.NextDouble() : 0.5) * Mathf.Max(0f, respawnDelayMax - respawnDelayMin);
                BeginWait(delay);
                return;
            }
            // Transform teleports can skip Unity trigger callbacks on fast vehicles, so also run a
            // swept OBB-vs-character test from the previous pose to the new pose every fixed tick.
            if (_box != null && _hasPrev) SweepCharacters(before, p, wrapped);
            _prevPos = p;
            _hasPrev = true;
        }

        private static bool SegmentIntersectsAabb(Vector3 a, Vector3 b, Vector3 min, Vector3 max)
        {
            float tmin = 0f, tmax = 1f;
            for (int i = 0; i < 3; i++)
            {
                float start = a[i], delta = b[i] - a[i];
                if (Mathf.Abs(delta) < 1e-6f)
                {
                    if (start < min[i] || start > max[i]) return false;
                    continue;
                }
                float t1 = (min[i] - start) / delta;
                float t2 = (max[i] - start) / delta;
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                if (t1 > tmin) tmin = t1;
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) return false;
            }
            return true;
        }

        private void SweepCharacters(Vector3 fromPos, Vector3 toPos, bool wrapped)
        {
            List<Character> list = null;
            try { list = Character.AllCharacters; } catch { }
            if (list == null || list.Count == 0) return;
            Vector3 scale = transform.lossyScale;
            float sx = Mathf.Max(1e-4f, Mathf.Abs(scale.x));
            float sy = Mathf.Max(1e-4f, Mathf.Abs(scale.y));
            float sz = Mathf.Max(1e-4f, Mathf.Abs(scale.z));
            Quaternion invRot = Quaternion.Inverse(transform.rotation);
            Vector3 localCenter = _box.center;
            Vector3 half = _box.size * 0.5f;
            Vector3 extMin = localCenter - half - new Vector3(0.42f / sx, 0.90f / sy, 0.42f / sz);
            Vector3 extMax = localCenter + half + new Vector3(0.42f / sx, 0.90f / sy, 0.42f / sz);
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead || c.photonView == null) continue;
                Vector3 center = c.Center;
                // Character sweep relative to the moving vehicle, in the vehicle's local (scaled) space.
                Vector3 a = invRot * (center - fromPos);
                Vector3 b = invRot * (center - toPos);
                a = new Vector3(a.x / sx, a.y / sy, a.z / sz);
                b = new Vector3(b.x / sx, b.y / sy, b.z / sz);
                if (wrapped) a = b; // wrap is a teleport across the whole road, not a real sweep
                if (!SegmentIntersectsAabb(a, b, extMin, extMax)) continue;
                TouchCharacter(c);
            }
        }

        private void TouchCharacter(Character c)
        {
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active || !HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead) return;
            Vector3 dir = Vector3.zero;
            dir[axis] = Mathf.Sign(speed);
            AssetLib.Play("sfx_car_crash.wav", transform.position, 0.65f, UnityEngine.Random.Range(0.93f, 1.07f));
            AssetLib.Play("sfx_car_after_crash.wav", transform.position, 0.60f, 1.0f);
            AssetLib.Play(UnityEngine.Random.value < 0.5f ? "sfx_car_screech.wav" : "sfx_car_horn.wav", transform.position, 0.35f);
            ctl.VehicleHit(c, this, dir);
        }

        private void OnTriggerEnter(Collider other) { Touch(other); }
        private void OnTriggerStay(Collider other) { Touch(other); }

        private void Touch(Collider other)
        {
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            var c = HazardUtil.CharacterFromCollider(other);
            if (!HazardUtil.IsRealPlayer(c) || c.data == null || c.data.dead) return;
            TouchCharacter(c);
        }
    }

    /// <summary>Quick procedural explosion visual (no custom assets needed).</summary>
    public class UltraExplosion : MonoBehaviour
    {
        public float duration = 0.6f;
        public float radius = 4f;
        private float _t;
        private Transform _core, _flash, _ring;
        private Light _light;

        private static GameObject _vanillaExplosionPrefab;
        private static bool _vanillaExplosionSearched;
        public static bool HasVanillaPrefab => FindVanillaExplosionPrefab() != null;

        private static GameObject FindVanillaExplosionPrefab()
        {
            if (_vanillaExplosionSearched) return _vanillaExplosionPrefab;
            _vanillaExplosionSearched = true;
            try
            {
                var dyns = Resources.FindObjectsOfTypeAll<Dynamite>();
                if (dyns != null)
                {
                    for (int i = 0; i < dyns.Length; i++)
                    {
                        if (dyns[i] != null && dyns[i].explosionPrefab != null)
                        {
                            _vanillaExplosionPrefab = dyns[i].explosionPrefab;
                            break;
                        }
                    }
                }
            }
            catch { }
            return _vanillaExplosionPrefab;
        }

        public static void Spawn(Vector3 pos, float radius = 4f)
        {
            var prefab = FindVanillaExplosionPrefab();
            if (prefab != null)
            {
                try
                {
                    var fx = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
                    // Strip vanilla AOE damage components so mines only apply damage once (via ApplyMineBlastLocal)
                    foreach (var aoe in fx.GetComponentsInChildren<AOE>(true))
                    {
                        aoe.enabled = false;
                        UnityEngine.Object.Destroy(aoe);
                    }
                    float scale = Mathf.Clamp(radius / 4.2f, 0.5f, 2.2f);
                    fx.transform.localScale = Vector3.one * scale;
                    UnityEngine.Object.Destroy(fx, 6f);
                    return;
                }
                catch { }
            }
            var go = new GameObject("UltraExplosion");
            go.transform.position = pos;
            var ex = go.AddComponent<UltraExplosion>();
            ex.radius = radius;
            ex.Build();
        }

        private void Build()
        {
            var mat = Kit.Emissive("explosion_core", new Color(1f, 0.72f, 0.18f), 4f);
            var flashMat = Kit.Emissive("explosion_flash", new Color(1f, 0.92f, 0.55f), 6f);
            _core = Kit.Sphere(transform, "Core", transform.position, 0.6f, mat, null, false).transform;
            _flash = Kit.Sphere(transform, "Flash", transform.position, 0.3f, flashMat, null, false).transform;
            _light = Kit.PointLight(transform, transform.position, new Color(1f, 0.65f, 0.2f), 4f, radius * 2.5f, "BoomLight");
        }

        private void Update()
        {
            _t += Time.deltaTime;
            float k = Mathf.Clamp01(_t / duration);
            float s = Mathf.Lerp(0.6f, radius * 1.4f, Mathf.Sqrt(k));
            if (_core != null) _core.localScale = Vector3.one * s;
            if (_flash != null) _flash.localScale = Vector3.one * (s * 0.55f);
            if (_light != null) _light.intensity = Mathf.Lerp(4f, 0f, k);
            if (k >= 1f) Destroy(gameObject);
        }
    }

    /// <summary>Find The Button interactable. Hold-to-press time is exactly 1 second.</summary>
    public class UltraButton : MonoBehaviour, IInteractibleConstant, IInteractible
    {
        public const float PressTime = 1.0f;

        public int id;
        public Renderer capRenderer;
        public Material capOffMat;
        public Material capPressedMat;
        public Material capCorrectMat;
        public bool pressed;
        public bool correct;
        public bool pending;
        public bool locked;
        private float _pendingAt;
        private Vector3 _capScale;
        private Transform _cap;

        public bool holdOnFinish => false;

        public void Setup(int buttonId, Renderer cap, Transform capT, Material offMat, Material wrongMat, Material rightMat)
        {
            id = buttonId;
            capRenderer = cap;
            _cap = capT;
            capOffMat = offMat;
            capPressedMat = wrongMat;
            capCorrectMat = rightMat;
            if (_cap != null) _capScale = _cap.localScale;
            ApplyMaterial();
        }

        public void ApplyMaterial()
        {
            if (capRenderer == null) return;
            if (!pressed) capRenderer.sharedMaterial = capOffMat;
            else capRenderer.sharedMaterial = correct ? capCorrectMat : capPressedMat;
        }

        /// <summary>Locks this button while its press request is being validated by the host.</summary>
        public bool RequestLock()
        {
            if (pressed || pending || locked) return false;
            pending = true;
            _pendingAt = Time.time;
            return true;
        }

        public void ClearPending()
        {
            pending = false;
            if (_cap != null) _cap.localScale = _capScale;
            ApplyMaterial();
        }

        /// <summary>Applies the single authoritative outcome: pressed buttons are either wrong (red) or the unique correct (green).</summary>
        public void MarkPressed(bool isCorrect)
        {
            pressed = true;
            correct = isCorrect;
            pending = false;
            ApplyMaterial();
            if (_cap != null) _cap.localScale = _capScale;
        }

        public void LockAfterOpen()
        {
            locked = true;
            pending = false;
            if (_cap != null) _cap.localScale = _capScale;
            ApplyMaterial();
        }

        private void Update()
        {
            // Never leave a button permanently unclickable if a request was lost.
            if (pending && Time.time - _pendingAt > 4f) ClearPending();
        }

        public bool IsInteractible(Character interactor) => !pressed && !pending && !locked;
        public bool IsConstantlyInteractable(Character interactor) => !pressed && !pending && !locked;

        public float GetInteractTime(Character interactor) => PressTime;

        // Instant press does nothing: activation happens only after holding for PressTime.
        public void Interact(Character interactor) { }
        public void CancelCast(Character interactor) { }
        public void ReleaseInteract(Character interactor) { }

        public void Interact_CastFinished(Character interactor)
        {
            if (pressed || pending || locked) return;
            try { AssetLib.Play2D("sfx_mc_click.wav", 0.65f, 1.0f); } catch { }
            var ctl = UltraRunController.Instance;
            if (ctl != null && ctl.Active) ctl.OnButtonPressed(this, interactor);
        }

        public void HoverEnter()
        {
            if (!pressed && !pending && !locked && _cap != null) _cap.localScale = _capScale * 1.15f;
        }

        public void HoverExit()
        {
            if (_cap != null) _cap.localScale = _capScale;
        }

        public Vector3 Center() => transform.position;
        public Transform GetTransform() => transform;
        public string GetInteractionText() => "Нажать (удерживайте 1 с)";
        public string GetName() => "Кнопка";
    }

    /// <summary>
    /// Co-op pressure platform: several players must stand on it together to unlock a gate / energy barrier.
    /// Host-authoritative, synced through UltraRunController event 11. In solo runs required collapses to 1.
    /// </summary>
    public class UltraCoopPlatform : MonoBehaviour
    {
        public static readonly Dictionary<int, UltraCoopPlatform> All = new Dictionary<int, UltraCoopPlatform>();
        public int netId;
        public int required = 2;
        public int lobbyPlayers = 1;
        public Vector3 center;
        public Vector3 area = new Vector3(4.6f, 2.8f, 4.2f);
        public GameObject[] unlockTargets = new GameObject[0];
        public Renderer[] padRenderers = new Renderer[0];
        public Material lockedMat;
        public Material unlockedMat;
        public bool unlocked;
        public string label = "Кооп-платформа";
        private float _nextCheck;
        private int _lastCount = -1;

        public static int RequiredFor(int players)
        {
            int p = Mathf.Clamp(players, 1, 20);
            if (p <= 1) return 1;
            return Mathf.Clamp(Mathf.CeilToInt(p * 0.4f), 2, 8);
        }

        public void Bind(int id, Vector3 topCenter, Vector3 bounds, int req, int players, GameObject[] targets, Renderer[] pads, Material locked, Material openMat)
        {
            netId = id;
            center = topCenter;
            area = bounds;
            required = Mathf.Max(1, req);
            lobbyPlayers = Mathf.Clamp(players, 1, 20);
            unlockTargets = targets ?? new GameObject[0];
            padRenderers = pads ?? new Renderer[0];
            lockedMat = locked;
            unlockedMat = openMat;
            All[id] = this;
        }

        private void OnDestroy()
        {
            UltraCoopPlatform cur;
            if (All.TryGetValue(netId, out cur) && cur == this) All.Remove(netId);
        }

        public int CountStanding()
        {
            int n = 0;
            try
            {
                var list = Character.AllCharacters;
                if (list == null) return 0;
                for (int i = 0; i < list.Count; i++)
                {
                    var c = list[i];
                    if (c == null || c.data == null || c.data.dead || c.data.passedOut || c.data.fullyPassedOut) continue;
                    if (c.photonView == null) continue;
                    Vector3 p = c.Center;
                    if (Mathf.Abs(p.x - center.x) > area.x * 0.5f) continue;
                    if (Mathf.Abs(p.z - center.z) > area.z * 0.5f) continue;
                    if (p.y < center.y - 0.5f || p.y > center.y + area.y) continue;
                    n++;
                }
            }
            catch { }
            return n;
        }

        private int LivePlayers()
        {
            try
            {
                var list = Character.AllCharacters;
                if (list != null && list.Count > 0)
                {
                    int alive = 0;
                    for (int i = 0; i < list.Count; i++)
                    {
                        var ch = list[i];
                        if (ch == null || ch.data == null) continue;
                        if (ch.data.dead || ch.data.passedOut || ch.data.fullyPassedOut) continue;
                        alive++;
                    }
                    if (alive > 0) return Mathf.Clamp(alive, 1, 20);
                }
            }
            catch { }
            try
            {
                if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && PhotonNetwork.CurrentRoom != null)
                    return Mathf.Clamp(PhotonNetwork.CurrentRoom.PlayerCount, 1, 20);
            }
            catch { }
            return 1;
        }

        private void Update()
        {
            if (unlocked) return;
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            if (Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.15f;
            int n = CountStanding();
            if (n != _lastCount) _lastCount = n;
            // Requirement adapts to who is actually in the room (players may leave mid-run).
            int liveReq = RequiredFor(LivePlayers());
            if (liveReq != required) required = liveReq;
            if (ctl.IsHostAuthority && n >= required) ApplyUnlocked(true);
        }

        public void ApplyUnlocked(bool broadcast)
        {
            if (unlocked) return;
            unlocked = true;
            try
            {
                for (int i = 0; i < unlockTargets.Length; i++)
                    if (unlockTargets[i] != null) unlockTargets[i].SetActive(false);
                if (unlockedMat != null)
                    for (int i = 0; i < padRenderers.Length; i++)
                        if (padRenderers[i] != null) padRenderers[i].sharedMaterial = unlockedMat;
                UltraVfx.Burst(center + Vector3.up * 1.1f, new Color(0.35f, 1f, 0.55f), 28, 4.2f, 0.95f);
                try { AssetLib.Play("sfx_coop_btn.wav", center, 0.85f, 1.0f); } catch { }
                var ctl = UltraRunController.Instance;
                if (ctl != null)
                {
                    ctl.Toast(label + ": активировано!", new Color(0.55f, 1f, 0.65f));
                    if (broadcast) ctl.NetStageEvent(11, netId, 1);
                }
            }
            catch { }
        }

        public static UltraCoopPlatform Find(int id)
        {
            UltraCoopPlatform c;
            return All.TryGetValue(id, out c) ? c : null;
        }

        public static void ClearRegistry() { All.Clear(); }
    }

    /// <summary>
    /// Sweeping laser bar hazard used by Roblox / Minecraft parkour laser corridors.
    /// Deterministic sine motion from Time.time + phase; only the local client tests its own character
    /// and calls OnObstacleKill (damage + checkpoint warp), so latency cannot cause disagreements.
    /// Visual beams are non-colliding; beams span the X axis and sweep along <see cref="axis"/>.
    /// </summary>
    public class UltraLaser : MonoBehaviour
    {
        public Vector3 basePos;
        public Vector3 axis = Vector3.up;
        public float amplitude = 0.72f;
        public float speed = 1.8f;
        public float phase = 0f;
        public float halfLength = 2.4f;
        public float halfDepth = 0.42f;
        public float halfHeight = 0.72f;
        public float damage = 0.05f;
        public string message = "Лазер! −5 HP · возврат к чекпоинту";
        private float _nextHit;

        private void Update()
        {
            float s = Mathf.Sin((float)((HazardUtil.SyncTime() + phase) * speed));
            Vector3 pos = basePos + axis * (amplitude * s);
            transform.position = pos;
            if (Time.time < _nextHit) return;
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead || c.photonView == null || !c.photonView.IsMine) return;
            Vector3 p = c.Center;
            if (Mathf.Abs(p.x - pos.x) > halfLength) return;
            if (Mathf.Abs(p.z - pos.z) > halfDepth) return;
            if (Mathf.Abs(p.y - pos.y) > halfHeight) return;
            _nextHit = Time.time + 0.9f;
            ctl.OnObstacleKill(c, message, damage);
        }
    }

    /// <summary>Builds synchronized vertical-sweep laser gates for laser corridors.</summary>
    public static class LaserKit
    {
        public static void VerticalGate(Transform root, string name, float centerX, float floorTop, float z, float width,
            Material beamMat, Material emitterMat, Material postMat, float speed, float phase,
            float minOffset = 0.18f, float maxOffset = 1.9f, float damage = 0.05f)
        {
            float midOff = (minOffset + maxOffset) * 0.5f;
            float amp = (maxOffset - minOffset) * 0.5f;
            var beam = Kit.Box(root, name + "_Beam", new Vector3(centerX, floorTop + midOff, z),
                new Vector3(width, 0.14f, 0.14f), beamMat, null, false);
            var laser = beam.AddComponent<UltraLaser>();
            laser.basePos = new Vector3(centerX, floorTop + midOff, z);
            laser.axis = Vector3.up;
            laser.amplitude = amp;
            laser.speed = Mathf.Max(0.2f, speed);
            laser.phase = phase;
            laser.halfLength = width * 0.5f + 0.1f;
            laser.halfDepth = 0.36f;
            laser.halfHeight = 0.55f;
            laser.damage = damage;
            laser.message = "Лазер! −" + Mathf.RoundToInt(damage * 100f) + " HP · возврат к чекпоинту";
            // emitter pylons at both ends (visual only)
            for (int s = -1; s <= 1; s += 2)
            {
                float ex = centerX + s * (width * 0.5f + 0.16f);
                Kit.Box(root, name + "_Post", new Vector3(ex, floorTop + 1.35f, z), new Vector3(0.26f, 2.7f, 0.26f), postMat, null, false);
                Kit.Box(root, name + "_PostGlowTop", new Vector3(ex, floorTop + 2.66f, z), new Vector3(0.34f, 0.16f, 0.34f), emitterMat, null, false);
                Kit.Box(root, name + "_PostGlowMid", new Vector3(ex, floorTop + 0.72f, z), new Vector3(0.32f, 0.12f, 0.32f), beamMat, null, false);
                Kit.Box(root, name + "_PostBase", new Vector3(ex, floorTop + 0.09f, z), new Vector3(0.52f, 0.18f, 0.52f), emitterMat, null, false);
            }
            // warning chevrons painted on the floor on both sides of the beam (non-colliding)
            for (int s = -1; s <= 1; s += 2)
                Kit.Box(root, name + "_Warn", new Vector3(centerX, floorTop + 0.032f, z + s * 0.46f),
                    new Vector3(width * 0.86f, 0.03f, 0.16f), emitterMat, null, false);
        }
    }

    /// <summary>Base class for per-stage runtime behaviours (lava rise, find-the-button logic).</summary>
    public class UltraStageRuntime : MonoBehaviour
    {
        public UltraRunController controller;
        public bool IsCurrent;
        public virtual void OnStageStart(UltraRunController ctl) { controller = ctl; IsCurrent = true; }
        public virtual void OnStageEnd() { IsCurrent = false; }
        public virtual void OnNetEvent(byte type, int a, int b) { }
        public virtual void OnButtonPressed(UltraButton button, Character character) { }
        public virtual void OnButtonRequest(int buttonId) { }
        public virtual void OnCheckpointReached(Vector3 pos, string label) { }
        public virtual void OnControllerUpdate() { }
    }

    /// <summary>Minecraft-style ore block: hold-to-mine interactable that drops vanilla loot and becomes a spent block.</summary>
    public class McOreBlock : MonoBehaviour, IInteractibleConstant, IInteractible
    {
        public static readonly Dictionary<int, McOreBlock> All = new Dictionary<int, McOreBlock>();
        public int netId;
        public int oreIndex;
        public LootKind dropKind = LootKind.Food;
        public int dropCountMin = 1;
        public int dropCountMax = 1;
        public float timeToMine = 0.9f;
        public string oreName = "Уголь";
        public bool mined;
        public Material minedMat;
        private Renderer _rend;
        private GameObject _spark;
        private Vector3 _baseScale;

        public bool holdOnFinish => false;

        public void Bind(int id, int index, string name, LootKind kind, int min, int max, Material minedMaterial, GameObject spark = null)
        {
            netId = id;
            oreIndex = index;
            oreName = name;
            dropKind = kind;
            dropCountMin = Mathf.Max(1, min);
            dropCountMax = Mathf.Max(dropCountMin, max);
            minedMat = minedMaterial;
            _spark = spark;
            _rend = GetComponent<Renderer>();
            _baseScale = transform.localScale;
            All[id] = this;
        }

        public bool IsInteractible(Character interactor) => !mined;
        public bool IsConstantlyInteractable(Character interactor) => !mined;
        public float GetInteractTime(Character interactor) => timeToMine;
        public void Interact(Character interactor) { }
        public void CancelCast(Character interactor) { }
        public void ReleaseInteract(Character interactor) { }
        public void Interact_CastFinished(Character interactor)
        {
            if (mined) return;
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            ctl.MineOre(this, interactor);
        }
        public void HoverEnter() { }
        public void HoverExit() { }
        public Vector3 Center() => transform.position;
        public Transform GetTransform() => transform;
        public string GetInteractionText() => "Добыть " + oreName + " (удерживайте " + timeToMine.ToString("0.#") + " с)";
        public string GetName() => oreName;

        /// <summary>Host-side mine: drops loot at the block and switches to the mined visual.</summary>
        public void MineHost()
        {
            if (mined) return;
            mined = true;
            try
            {
                var rng = new System.Random(netId * 7919 + 17);
                int n = dropCountMin + rng.Next(0, Mathf.Max(1, dropCountMax - dropCountMin + 1));
                Vector3 c = transform.position + Vector3.up * 0.55f;
                for (int i = 0; i < n; i++)
                {
                    float a = (i / (float)Mathf.Max(1, n)) * Mathf.PI * 2f + (float)rng.NextDouble();
                    Vector3 p = c + new Vector3(Mathf.Cos(a) * 0.45f, 0.25f + i * 0.05f, Mathf.Sin(a) * 0.45f);
                    LootSpawner.Spawn(dropKind, rng, p, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                }
                UltraVfx.Burst(transform.position + Vector3.up * 0.4f, OreColor(oreIndex), 14, 2.2f);
            }
            catch (System.Exception e) { Plugin.Log?.LogWarning("[McOre] mine: " + e.Message); }
            ApplyMinedVisual();
        }

        public void ApplyRemoteMined()
        {
            if (mined) return;
            mined = true;
            ApplyMinedVisual();
        }

        private static Color OreColor(int idx)
        {
            switch (idx)
            {
                case 1: return new Color(0.86f, 0.82f, 0.76f);
                case 2: return new Color(1f, 0.84f, 0.25f);
                case 3: return new Color(0.25f, 0.95f, 0.48f);
                case 4: return new Color(0.45f, 0.9f, 1f);
                case 5: return new Color(1f, 0.28f, 0.22f);
                default: return new Color(0.25f, 0.25f, 0.28f);
            }
        }

        private void ApplyMinedVisual()
        {
            try
            {
                AssetLib.Play("sfx_pickaxe_hit.wav", transform.position, 0.55f, UnityEngine.Random.Range(0.92f, 1.08f));
                if (_rend != null && minedMat != null) _rend.sharedMaterial = minedMat;
                if (_spark != null) _spark.SetActive(false);
                transform.localScale = _baseScale * 0.86f;
            }
            catch { }
        }

        private void OnDestroy()
        {
            McOreBlock cur;
            if (All.TryGetValue(netId, out cur) && cur == this) All.Remove(netId);
        }

        public static void ClearRegistry() { All.Clear(); }
        public static McOreBlock Find(int id) { All.TryGetValue(id, out var o); return o; }
    }

    public enum MineType : byte
    {
        HE = 0,
        Cluster = 1,
        Incendiary = 2,
        Concussion = 3,
        Fragmentation = 4
    }

    /// <summary>Hidden anti-personnel mine on the Minefield stage.</summary>
    public class UltraMine : MonoBehaviour
    {
        public float damage = 0.5f;
        public float blastRadius = 4.2f;
        public float knockback = 20f;
        public MineType mineType = MineType.HE;
        public bool exploded;
        public int netId;
        public GameObject visual;
        private float _lastRequestAt = -99f;

        private void OnTriggerEnter(Collider other) { Check(other); }
        private void OnTriggerStay(Collider other) { Check(other); }

        private void Update()
        {
            // Proximity + BoxCollider fallback in case Unity physics layer matrix skips OnTriggerEnter for Character colliders.
            if (exploded) return;
            if (Time.time - _lastRequestAt < 0.35f) return;
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            var c = Character.localCharacter;
            if (c == null || c.data == null || c.data.dead || (c.photonView != null && !c.photonView.IsMine)) return;
            Vector3 p = transform.position;
            Vector3 cp = c.Center;
            float dx = cp.x - p.x, dz = cp.z - p.z, dy = cp.y - p.y;
            bool hit = (dx * dx + dz * dz <= 1.25f * 1.25f && dy >= -1.0f && dy <= 2.4f);
            if (!hit)
            {
                var box = GetComponent<BoxCollider>();
                if (box != null)
                {
                    Vector3 d = transform.InverseTransformPoint(cp) - box.center;
                    Vector3 h = box.size * 0.5f;
                    hit = Mathf.Abs(d.x) <= h.x + 0.15f && Mathf.Abs(d.y) <= h.y + 0.45f && Mathf.Abs(d.z) <= h.z + 0.15f;
                }
            }
            if (hit)
            {
                _lastRequestAt = Time.time;
                ctl.MineExplode(this, c);
            }
        }

        private void Check(Collider other)
        {
            if (exploded) return;
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            var c = HazardUtil.CharacterFromCollider(other);
            if (c != null)
            {
                if (c.data == null || c.data.dead || !c.photonView.IsMine) return;
                if (Time.time - _lastRequestAt < 0.4f) return;
                _lastRequestAt = Time.time;
                ctl.MineExplode(this, c);
                return;
            }
            // Thrown / dropped items (Item in Ground state) also trip the mine.
            Item item = null;
            try { if (!Item.TryGetItemFromCollider(other, out item)) item = null; } catch { item = null; }
            if (item == null)
            {
                try { item = other.GetComponentInParent<Item>(); } catch { item = null; }
            }
            if (item == null || item.itemState != ItemState.Ground) return;
            if (Time.time - _lastRequestAt < 0.4f) return;
            _lastRequestAt = Time.time;
            ctl.MineExplodeByItem(this);
        }
    }

    /// <summary>Backrooms entity: wanders the yellow rooms and hunts the local player with grid pathfinding. During blackouts it always knows the player's position.</summary>
    public class BackroomsMonster : MonoBehaviour
    {
        public float cellSize = 7f;
        public int gridSize = 17;
        public float wanderSpeed = 1.65f;
        public float chaseSpeed = 3.3f;
        public float blackoutChaseSpeed = 3.95f;
        public float chaseRange = 14.5f;
        public float hearRange = 6.2f;
        public float catchDistance = 1.3f;
        public float catchCooldown = 7f;
        /// <summary>Set every frame by BackroomsRuntime: while true the entity knows exactly where the player is.</summary>
        public bool blackoutActive;

        private Vector3 home;
        private Vector3 wanderTarget;
        private float nextWanderAt;
        private float lastCatch = -99f;
        private bool inited;
        private float bob;

        // Smarter awareness
        private Vector3 _lastKnownPos;
        private float _lastSeenAt = -99f;
        private bool _hasKnownPos;

        // Grid navigation (cell graph from the maze openings)
        private bool _navReady;
        private int _navW = 17, _navH = 17;
        private float _navOriginX, _navOriginZ;
        private bool[] _openE, _openN;
        private int[] _bfsDist;
        private float _nextPathAt = -99f;
        private int _pathGoalCell = -1;
        private Vector3 _pathGoalWorld;
        private bool _hasPathGoal;

        // Host-authoritative multiplayer position sync (event 21)
        private bool _hasNetPos;
        private Vector3 _netTargetPos;
        private float _nextNetSendAt;

        public void SetNetworkPosition(float x, float z)
        {
            _netTargetPos = new Vector3(x, transform.position.y, z);
            _hasNetPos = true;
        }

        private Character FindNearestAliveTarget(Vector3 pos)
        {
            Character best = null;
            float bestD2 = float.MaxValue;
            int bestActor = int.MaxValue;
            try
            {
                var list = Character.AllCharacters;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var ch = list[i];
                        if (ch == null || ch.data == null || ch.data.dead) continue;
                        Vector3 d = ch.Center - pos; d.y = 0f;
                        float d2 = d.sqrMagnitude;
                        int actor = ch.photonView != null ? ch.photonView.OwnerActorNr : int.MaxValue;
                        if (d2 < bestD2 - 0.0025f || (Mathf.Abs(d2 - bestD2) <= 0.0025f && actor < bestActor))
                        {
                            bestD2 = d2;
                            best = ch;
                            bestActor = actor;
                        }
                    }
                }
            }
            catch { }
            return best ?? Character.localCharacter;
        }

        private void Start()
        {
            home = transform.position;
            wanderTarget = home;
            inited = true;
        }

        public void ConfigureNav(int w, int h, float cell, float originX, float originZ, bool[] openE, bool[] openN)
        {
            _navW = Mathf.Max(1, w);
            _navH = Mathf.Max(1, h);
            cellSize = Mathf.Max(0.5f, cell);
            gridSize = Mathf.Max(_navW, _navH);
            _navOriginX = originX;
            _navOriginZ = originZ;
            _openE = openE;
            _openN = openN;
            _bfsDist = new int[_navW * _navH];
            _navReady = openE != null && openN != null;
        }

        public void Banish()
        {
            if (!inited) home = transform.position;
            transform.position = home;
            wanderTarget = home;
            nextWanderAt = 0f;
            _hasKnownPos = false;
            _lastSeenAt = -99f;
            _hasPathGoal = false;
            _pathGoalCell = -1;
            _nextPathAt = -99f;
        }

        private Vector3 CellCenter(int cx, int cz)
        {
            return new Vector3(_navOriginX + cx * cellSize, transform.position.y, _navOriginZ + cz * cellSize);
        }

        private bool WorldToCell(Vector3 p, out int cx, out int cz)
        {
            cx = Mathf.Clamp(Mathf.RoundToInt((p.x - _navOriginX) / cellSize), 0, _navW - 1);
            cz = Mathf.Clamp(Mathf.RoundToInt((p.z - _navOriginZ) / cellSize), 0, _navH - 1);
            return true;
        }

        private bool EdgeOpen(int x, int z, int dx, int dz)
        {
            if (_openE == null || _openN == null) return false;
            if (dx > 0) return x < _navW - 1 && z >= 0 && z < _navH && _openE[x + z * _navW];
            if (dx < 0) return x > 0 && z >= 0 && z < _navH && _openE[(x - 1) + z * _navW];
            if (dz > 0) return z < _navH - 1 && x >= 0 && x < _navW && _openN[x + z * _navW];
            if (dz < 0) return z > 0 && x >= 0 && x < _navW && _openN[x + (z - 1) * _navW];
            return false;
        }

        /// <summary>BFS over the room graph from the goal cell; fills _bfsDist with step distance to goal.</summary>
        private void ComputeBfs(int goalX, int goalZ)
        {
            if (_bfsDist == null || _bfsDist.Length != _navW * _navH) _bfsDist = new int[_navW * _navH];
            for (int i = 0; i < _bfsDist.Length; i++) _bfsDist[i] = -1;
            var qx = new int[_navW * _navH];
            var qz = new int[_navW * _navH];
            int head = 0, tail = 0;
            qx[tail] = goalX; qz[tail] = goalZ; tail++;
            _bfsDist[goalX + goalZ * _navW] = 0;
            while (head < tail)
            {
                int x = qx[head], z = qz[head]; head++;
                int d = _bfsDist[x + z * _navW];
                for (int k = 0; k < 4; k++)
                {
                    int dx = k == 0 ? 1 : (k == 1 ? -1 : 0);
                    int dz = k == 2 ? 1 : (k == 3 ? -1 : 0);
                    if (!EdgeOpen(x, z, dx, dz)) continue;
                    int nx = x + dx, nz = z + dz;
                    int ni = nx + nz * _navW;
                    if (_bfsDist[ni] >= 0) continue;
                    _bfsDist[ni] = d + 1;
                    qx[tail] = nx; qz[tail] = nz; tail++;
                }
            }
        }

        /// <summary>Returns the world point to walk toward along the cell graph; direct goal when in the same room.</summary>
        private Vector3 NavToward(Vector3 pos, Vector3 goal)
        {
            if (!_navReady) return goal;
            int gx, gz, mx, mz;
            WorldToCell(goal, out gx, out gz);
            WorldToCell(pos, out mx, out mz);
            if (gx == mx && gz == mz) return goal;
            int goalIdx = gx + gz * _navW;
            if (Time.time >= _nextPathAt || !_hasPathGoal || _pathGoalCell != goalIdx ||
                (goal - _pathGoalWorld).sqrMagnitude > 0.35f)
            {
                ComputeBfs(gx, gz);
                _nextPathAt = Time.time + 0.25f;
                _pathGoalCell = goalIdx;
                _pathGoalWorld = goal;
                _hasPathGoal = true;
            }
            int cur = _bfsDist[mx + mz * _navW];
            if (cur < 0)
            {
                // Unreachable according to the grid (should not happen): fall back to direct pursuit.
                return goal;
            }
            int bestX = mx, bestZ = mz, bestD = cur;
            for (int k = 0; k < 4; k++)
            {
                int dx = k == 0 ? 1 : (k == 1 ? -1 : 0);
                int dz = k == 2 ? 1 : (k == 3 ? -1 : 0);
                if (!EdgeOpen(mx, mz, dx, dz)) continue;
                int nx = mx + dx, nz = mz + dz;
                int nd = _bfsDist[nx + nz * _navW];
                if (nd >= 0 && nd < bestD) { bestD = nd; bestX = nx; bestZ = nz; }
            }
            if (bestX == mx && bestZ == mz) return goal;
            return CellCenter(bestX, bestZ);
        }

        private void PickWander()
        {
            float half = gridSize * cellSize * 0.5f - cellSize;
            Vector3 anchor = home;
            int mx, mz;
            WorldToCell(transform.position, out mx, out mz);
            // On a connected grid, head to another room a few graph steps away (never a random point inside a wall).
            if (_navReady)
            {
                int gx, gz;
                if (UnityEngine.Random.value < 0.55f && _hasKnownPos)
                {
                    WorldToCell(_lastKnownPos, out gx, out gz);
                }
                else
                {
                    gx = UnityEngine.Random.Range(0, _navW);
                    gz = UnityEngine.Random.Range(0, _navH);
                }
                ComputeBfs(gx, gz);
                int minD = 2, maxD = 8;
                int chosen = -1;
                int bestScore = -1;
                for (int z = 0; z < _navH; z++)
                {
                    for (int x = 0; x < _navW; x++)
                    {
                        int d = _bfsDist[x + z * _navW];
                        if (d < minD || d > maxD) continue;
                        int score = UnityEngine.Random.Range(0, 1000);
                        if (score > bestScore) { bestScore = score; chosen = x + z * _navW; }
                    }
                }
                if (chosen >= 0)
                {
                    wanderTarget = CellCenter(chosen % _navW, chosen / _navW);
                    nextWanderAt = Time.time + UnityEngine.Random.Range(3f, 6f);
                    return;
                }
            }
            // Fallback (no nav): original local random wander
            var c = Character.localCharacter;
            if (c != null && UnityEngine.Random.value < 0.55f) anchor = Vector3.Lerp(home, c.Center, 0.6f);
            float ox = (UnityEngine.Random.value * 2f - 1f) * cellSize * 3.5f;
            float oz = (UnityEngine.Random.value * 2f - 1f) * cellSize * 3.5f;
            float cx = Mathf.Clamp(anchor.x + ox, home.x - half, home.x + half);
            float cz = Mathf.Clamp(anchor.z + oz, home.z - half, home.z + half);
            wanderTarget = new Vector3(cx, transform.position.y, cz);
            nextWanderAt = Time.time + UnityEngine.Random.Range(3f, 6f);
        }

        private bool HasLineOfSight(Vector3 from, Vector3 target)
        {
            try
            {
                // Backrooms walls are moved to layer 0 by Kit.NoClimb; include Default so they still block sight.
                int mask = (1 << Kit.MapLayer) | 1;
                Vector3 a = new Vector3(from.x, 1.4f, from.z);
                Vector3 b = new Vector3(target.x, Mathf.Clamp(target.y, 0.9f, 2.1f), target.z);
                return !Physics.Linecast(a, b, mask, QueryTriggerInteraction.Ignore);
            }
            catch { return true; }
        }

        private void Update()
        {
            var ctl = UltraRunController.Instance;
            if (ctl == null || !ctl.Active) return;
            var localChar = Character.localCharacter;
            if (localChar == null) return;
            Vector3 pos = transform.position;
            bool isHost = ctl.IsHostAuthority;

            // Clients follow the host-authoritative position smoothly and only check catch locally.
            if (!isHost)
            {
                if (_hasNetPos)
                {
                    Vector3 target = new Vector3(_netTargetPos.x, pos.y, _netTargetPos.z);
                    Vector3 delta = target - pos;
                    if (delta.sqrMagnitude > 256f) transform.position = target; // teleport/banish snap
                    else
                    {
                        transform.position = Vector3.Lerp(pos, target, Mathf.Clamp01(Time.deltaTime * 11f));
                        if (delta.sqrMagnitude > 0.0025f)
                        {
                            Vector3 f = delta; f.y = 0f;
                            if (f.sqrMagnitude > 0.0001f)
                                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(f.normalized), Time.deltaTime * 10f);
                        }
                    }
                }
                // Pure visual sync on clients: catch detection is 100% host-authoritative (anti-cheat).
                Animate(blackoutActive);
                return;
            }

            // Host drives AI targeting the nearest alive player and broadcasts quantized x/z at ~8 Hz.
            var targetChar = FindNearestAliveTarget(pos);
            bool hunting = false;
            if (targetChar == null || targetChar.data == null || targetChar.data.dead)
            {
                if (Time.time > nextWanderAt || Vector3.Distance(new Vector3(pos.x, 0f, pos.z), new Vector3(wanderTarget.x, 0f, wanderTarget.z)) < 1.1f) PickWander();
                Vector3 w = NavToward(pos, wanderTarget);
                MoveToward(w, wanderSpeed);
            }
            else
            {
                Vector3 cp = targetChar.Center;
                Vector3 flat = cp - pos; flat.y = 0f;
                float dist = flat.magnitude;
                bool sees = dist < chaseRange && HasLineOfSight(pos, cp);
                // Sharp hearing through nearby walls makes it much harder to hide in adjacent rooms.
                bool hears = dist < hearRange;
                bool knows = blackoutActive || sees || hears;
                if (knows)
                {
                    _lastKnownPos = cp;
                    _lastSeenAt = Time.time;
                    _hasKnownPos = true;
                }
                bool recent = _hasKnownPos && (Time.time - _lastSeenAt) < 4.0f;
                hunting = knows || recent;
                if (hunting)
                {
                    Vector3 goal = knows ? cp : _lastKnownPos;
                    Vector3 step = NavToward(pos, goal);
                    float sp = blackoutActive ? blackoutChaseSpeed : chaseSpeed;
                    MoveToward(step, sp);
                }
                else
                {
                    if (Time.time > nextWanderAt || Vector3.Distance(new Vector3(pos.x, 0f, pos.z), new Vector3(wanderTarget.x, 0f, wanderTarget.z)) < 1.1f) PickWander();
                    Vector3 step = NavToward(pos, wanderTarget);
                    MoveToward(step, wanderSpeed);
                }
            }
            // Host-authoritative catch check across ALL alive players (anti-cheat: clients cannot report/banish).
            if (Time.time - lastCatch > catchCooldown)
            {
                try
                {
                    var list = Character.AllCharacters;
                    if (list != null)
                    {
                        Vector3 mpos = transform.position;
                        for (int i = 0; i < list.Count; i++)
                        {
                            var ch = list[i];
                            if (ch == null || ch.data == null || ch.data.dead) continue;
                            Vector3 cpC = ch.Center;
                            Vector3 flatC = cpC - mpos; flatC.y = 0f;
                            if (flatC.magnitude < catchDistance && HasLineOfSight(mpos, cpC))
                            {
                                lastCatch = Time.time;
                                int victimActor = ch.photonView != null ? ch.photonView.OwnerActorNr : -1;
                                Banish();
                                Vector3 hp = transform.position;
                                try { ctl.NetStageEvent(21, Mathf.RoundToInt(hp.x * 100f), Mathf.RoundToInt(hp.z * 100f)); } catch { }
                                if (ch == localChar)
                                {
                                    ctl.MonsterCatch(localChar, this);
                                }
                                else if (victimActor > 0)
                                {
                                    try { ctl.NetStageEvent(22, victimActor, 0); } catch { }
                                }
                                break;
                            }
                        }
                    }
                }
                catch { }
            }
            if (Time.time >= _nextNetSendAt)
            {
                _nextNetSendAt = Time.time + 0.12f;
                Vector3 p = transform.position;
                try { ctl.NetStageEvent(21, Mathf.RoundToInt(p.x * 100f), Mathf.RoundToInt(p.z * 100f)); } catch { }
            }
            Animate(hunting);
        }

        private void Animate(bool hunting)
        {
            bob += Time.deltaTime * (hunting ? 9f : 4f);
            var head = transform.Find("Head");
            if (head != null) head.localPosition = new Vector3(0f, 2.22f + Mathf.Sin(bob) * 0.04f, 0.05f);
        }

        private Vector3 SteerAroundWalls(Vector3 pos, Vector3 dir)
        {
            try
            {
                int mask = (1 << Kit.MapLayer) | 1;
                Vector3 origin = new Vector3(pos.x, 1.25f, pos.z);
                const float probe = 0.9f;
                if (!Physics.Raycast(origin, dir, probe, mask, QueryTriggerInteraction.Ignore)) return dir;
                for (float ang = 30f; ang <= 120f; ang += 30f)
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector3 alt = Quaternion.Euler(0f, s * ang, 0f) * dir;
                        if (!Physics.Raycast(origin, alt, probe, mask, QueryTriggerInteraction.Ignore)) return alt;
                    }
                }
            }
            catch { }
            return dir;
        }

        private void MoveToward(Vector3 goal, float speed)
        {
            Vector3 pos = transform.position;
            Vector3 d = goal - pos; d.y = 0f;
            if (d.sqrMagnitude < 0.02f) return;
            Vector3 dir = SteerAroundWalls(pos, d.normalized);
            transform.position = pos + dir * (speed * Time.deltaTime);
            Quaternion look = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, look, Time.deltaTime * 6f);
        }
    }

    /// <summary>
    /// Interactive ancient campfire idol modeled on vanilla RespawnChest.
    /// Revives all dead or passed-out scouts via RPCA_ReviveAtPosition when interacted with.
    /// </summary>
    public class UltraAncientIdol : MonoBehaviour, IInteractibleConstant, IInteractible
    {
        public bool used;
        public float interactTime = 1.2f;
        public bool holdOnFinish => false;

        public bool IsInteractible(Character interactor) => !used;
        public bool IsConstantlyInteractable(Character interactor) => !used;
        public float GetInteractTime(Character interactor) => interactTime;
        public void Interact(Character interactor) { }
        public void CancelCast(Character interactor) { }
        public void ReleaseInteract(Character interactor) { }
        public void HoverEnter() { }
        public void HoverExit() { }
        public Vector3 Center() => transform.position + Vector3.up * 1.1f;
        public Transform GetTransform() => transform;
        public string GetName() => "Древний идол";

        public string GetInteractionText()
        {
            if (Character.PlayerIsDeadOrDown())
            {
                try
                {
                    string t = LocalizedText.GetText("REVIVESCOUTS");
                    if (!string.IsNullOrEmpty(t)) return t;
                }
                catch { }
                return "Воскресить союзников";
            }
            return "Древний идол";
        }

        public void Interact_CastFinished(Character interactor)
        {
            if (used) return;
            used = true;
            try
            {
                int revived = 0;
                var list = Character.AllCharacters;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var ch = list[i];
                        if (ch == null || ch.data == null) continue;
                        if (ch.data.dead || ch.data.fullyPassedOut)
                        {
                            Vector3 rp = transform.position + Vector3.up * 2.8f + UnityEngine.Random.Range(1f, 2f) * UnityEngine.Random.onUnitSphere;
                            if (rp.y < transform.position.y + 1.2f) rp.y = transform.position.y + 1.2f;
                            if (ch.photonView != null)
                            {
                                ch.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, rp, true, -1);
                                revived++;
                            }
                        }
                    }
                }
                UltraVfx.Burst(transform.position + Vector3.up * 1.6f, new Color(0.55f, 1f, 0.85f), 32, 4.2f, 1.0f);
                try { AssetLib.Play("impact_explosion_03", transform.position + Vector3.up * 1.0f, 0.45f, 1.6f); } catch { }
                var ctl = UltraRunController.Instance;
                if (revived > 0)
                {
                    if (ctl != null) ctl.Toast("Древний идол воскресил союзников: " + revived, new Color(0.55f, 1f, 0.85f));
                }
                else
                {
                    var target = interactor != null ? interactor : Character.localCharacter;
                    if (target != null && target.refs != null && target.refs.afflictions != null)
                    {
                        float inj = target.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);
                        target.refs.afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Injury, Mathf.Max(0f, inj - 0.25f), true);
                    }
                    if (ctl != null) ctl.Toast("Древний идол активирован: −25 Injury", new Color(0.55f, 1f, 0.85f));
                }
                Plugin.Log?.LogInfo($"[AncientIdol] activated revived={revived} at {transform.position}");
            }
            catch (System.Exception e)
            {
                used = false;
                Plugin.Log?.LogWarning("[AncientIdol] activation failed: " + e.Message);
            }
        }
    }
}

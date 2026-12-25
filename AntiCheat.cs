using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace UltraGen
{
    /// <summary>
    /// Host-authoritative anti-cheat for modded stages only (never active on vanilla segments).
    /// Low-false-positive heuristics: sustained horizontal speed, teleport jumps, upward flight,
    /// out-of-bounds altitude and wall-clipping linecasts. Legitimate warps, knockback, mine/vehicle
    /// launches, climbing and stage transitions are exempted through grace timers.
    /// First violations roll the offender back to the stage checkpoint; the third strike kicks via
    /// PlayerHandler.Kick (host only). All detections are logged.
    /// </summary>
    public class ModAntiCheat
    {
        public const int CodeSpeed = 1;
        public const int CodeFly = 2;
        public const int CodeTeleport = 3;
        public const int CodeNoclip = 4;
        public const int CodeOutOfBounds = 5;
        public const int KickStrikes = 3;

        private sealed class Track
        {
            public Character ch;
            public Vector3 lastPos;
            public float lastTime;
            public Vector3 speedPos;
            public float speedPosTime;
            public int speedStrikes;
            public bool airborne;
            public float airborneStart;
            public float airborneBaseY;
            public int noclipStrikes;
            public int flyStrikes;
            public float ceilingStart;
            public Vector3 linePos;
            public float linePosTime;
            public float cooldownUntil;
            public float bannedUntil;
            public int strikes;
        }

        private readonly Dictionary<int, Track> _tracks = new Dictionary<int, Track>();
        private readonly Dictionary<int, float> _grace = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _lastGraceReq = new Dictionary<int, float>();
        private float _stageStartTime;
        private float _startGraceUntil;
        private bool _wasModded;
        private int _totalViolations;

        public int TotalViolations => _totalViolations;

        public static string CodeName(int code)
        {
            switch (code)
            {
                case CodeSpeed: return Loc.T("ac.code.speed");
                case CodeFly: return Loc.T("ac.code.fly");
                case CodeTeleport: return Loc.T("ac.code.teleport");
                case CodeNoclip: return Loc.T("ac.code.noclip");
                case CodeOutOfBounds: return Loc.T("ac.code.oob");
                default: return Loc.T("ac.code.default");
            }
        }

        public void ResetStage(float now, bool allowRun)
        {
            _tracks.Clear();
            _grace.Clear();
            _lastGraceReq.Clear();
            _stageStartTime = now;
            _startGraceUntil = now + 5.0f;
            _wasModded = allowRun;
        }

        public void MarkGrace(int actor, float seconds)
        {
            if (actor <= 0 || seconds <= 0f) return;
            seconds = Mathf.Min(seconds, 8f);
            float until = Time.time + seconds;
            float cur;
            if (_grace.TryGetValue(actor, out cur) && cur > until) return;
            _grace[actor] = until;
        }

        /// <summary>
        /// Host-side handler for grace notifications forwarded by the affected client (event 15).
        /// Throttled per actor so a hacked client cannot keep itself permanently in grace.
        /// </summary>
        public void AcceptGraceRequest(int actor, float seconds, float now)
        {
            if (actor <= 0 || seconds <= 0f) return;
            float last;
            if (_lastGraceReq.TryGetValue(actor, out last) && now - last < 0.30f) return;
            _lastGraceReq[actor] = now;
            MarkGrace(actor, Mathf.Clamp(seconds, 0.25f, 8f));
        }

        private bool InGrace(int actor, float now)
        {
            float until;
            if (!_grace.TryGetValue(actor, out until)) return false;
            if (now < until) return true;
            _grace.Remove(actor);
            return false;
        }

        public void Tick(UltraRunController ctl, bool moddedStage, float maxLegalY)
        {
            if (ctl == null || !ctl.Active) { _tracks.Clear(); return; }
            if (!moddedStage)
            {
                if (_wasModded) { _tracks.Clear(); _grace.Clear(); }
                _wasModded = false;
                return;
            }
            _wasModded = true;

            // Host-only, real online room only (offline / solo has nobody else to check).
            if (!ctl.IsHostAuthority) return;
            if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode) return;

            float now = Time.time;
            if (now < _startGraceUntil) return;
            int localActor = -1;
            try { if (PhotonNetwork.LocalPlayer != null) localActor = PhotonNetwork.LocalPlayer.ActorNumber; } catch { }

            var list = Character.AllCharacters;
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c == null || c.data == null || c.photonView == null) continue;
                int actor = c.photonView.OwnerActorNr;
                if (actor <= 0 || actor == localActor) continue;

                if (c.data.dead || c.data.passedOut || c.data.fullyPassedOut || c.warping)
                {
                    _tracks.Remove(actor);
                    continue;
                }

                Vector3 pos = c.Center;
                Track t;
                if (!_tracks.TryGetValue(actor, out t))
                {
                    t = new Track
                    {
                        ch = c, lastPos = pos, lastTime = now,
                        speedPos = pos, speedPosTime = now,
                        linePos = pos, linePosTime = now
                    };
                    _tracks[actor] = t;
                    continue;
                }
                t.ch = c;

                if (InGrace(actor, now) || now < t.bannedUntil)
                {
                    t.lastPos = pos; t.lastTime = now;
                    t.speedPos = pos; t.speedPosTime = now;
                    t.speedStrikes = 0;
                    t.noclipStrikes = 0;
                    t.flyStrikes = 0;
                    t.airborne = false;
                    t.ceilingStart = 0f;
                    t.linePos = pos; t.linePosTime = now;
                    continue;
                }

                float dt = now - t.lastTime;
                if (dt <= 0.0005f) continue;
                Vector3 delta = pos - t.lastPos;
                float dist = delta.magnitude;
                float horiz = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
                bool climbing = false;
                try
                {
                    climbing = c.data.isClimbing || c.data.isRopeClimbing || c.data.isVineClimbing;
                }
                catch { }

                // 1) Instant teleport jump (ignore obvious downward fall/respawn).
                bool downwardDrop = delta.y < -6f && horiz < 10f;
                if (dt < 0.9f && dist > 24f && !downwardDrop)
                {
                    Violation(ctl, t, actor, CodeTeleport);
                    ResetSamples(t, pos, now);
                    continue;
                }

                // 2) Sustained sprint/speed hack: two consecutive 1 s windows above threshold.
                if (now - t.speedPosTime >= 1.0f)
                {
                    float elapsed = now - t.speedPosTime;
                    Vector3 sd = pos - t.speedPos;
                    float hspeed = Mathf.Sqrt(sd.x * sd.x + sd.z * sd.z) / Mathf.Max(0.1f, elapsed);
                    if (!climbing && hspeed > 19f)
                    {
                        t.speedStrikes++;
                        if (t.speedStrikes >= 2 || hspeed > 32f)
                        {
                            Violation(ctl, t, actor, CodeSpeed);
                            t.speedStrikes = 0;
                        }
                    }
                    else t.speedStrikes = 0;
                    t.speedPos = pos;
                    t.speedPosTime = now;
                }

                // 3) Noclip / wall clip: require a thick vertical wall (bidirectional hit at chest height)
                // and 2 consecutive detections so thin edges, moving bars, stairs and lag spikes never false-flag.
                float ldt = now - t.linePosTime;
                if (!climbing && ldt > 0.02f && ldt <= 0.35f)
                {
                    Vector3 hd = pos - t.linePos; hd.y = 0f;
                    float hdist = hd.magnitude;
                    if (hdist > 5.2f && Mathf.Abs(delta.y) < 3.5f)
                    {
                        float py = Mathf.Max(pos.y, t.linePos.y) + 0.35f;
                        Vector3 a = new Vector3(t.linePos.x, py, t.linePos.z);
                        Vector3 b = new Vector3(pos.x, py, pos.z);
                        int mask = 1 << Kit.MapLayer;
                        RaycastHit h1 = default, h2 = default;
                        bool hitFwd = Physics.Linecast(a, b, out h1, mask, QueryTriggerInteraction.Ignore);
                        bool hitRev = hitFwd && Physics.Linecast(b, a, out h2, mask, QueryTriggerInteraction.Ignore);
                        bool solidWall = hitFwd && hitRev
                            && Mathf.Abs(h1.normal.y) < 0.30f && Mathf.Abs(h2.normal.y) < 0.30f
                            && (h1.collider == h2.collider)
                            && h1.collider != null
                            && h1.collider.GetComponentInParent<UltraSpinner>() == null
                            && h1.collider.GetComponentInParent<UltraOscillator>() == null
                            && h1.collider.GetComponentInParent<UltraFallingPlatform>() == null
                            && h1.collider.GetComponentInParent<UltraKillZone>() == null
                            && h1.collider.GetComponentInParent<UltraCheckpoint>() == null
                            && h1.collider.GetComponentInParent<UltraMine>() == null;
                        if (solidWall)
                        {
                            t.noclipStrikes++;
                            if (t.noclipStrikes >= 2)
                            {
                                t.noclipStrikes = 0;
                                Violation(ctl, t, actor, CodeNoclip);
                                t.linePos = pos; t.linePosTime = now;
                                t.lastPos = pos; t.lastTime = now;
                                continue;
                            }
                        }
                        else t.noclipStrikes = 0;
                    }
                    else t.noclipStrikes = 0;
                }
                if (ldt > 0.35f || (pos - t.linePos).sqrMagnitude > 25f)
                {
                    t.linePos = pos; t.linePosTime = now;
                }

                // 4) Flight: sustained upward rise while truly airborne (verify with downward raycast because
                // remote clients' isGrounded/sinceGrounded flags lag during parkour and climbs).
                bool nearGround = false;
                try
                {
                    nearGround = c.data.isGrounded || c.data.sinceGrounded < 1.2f
                        || Physics.Raycast(pos, Vector3.down, 2.4f, 1 << Kit.MapLayer, QueryTriggerInteraction.Ignore);
                }
                catch { }
                if (!climbing && !nearGround)
                {
                    if (!t.airborne)
                    {
                        t.airborne = true;
                        t.airborneStart = now;
                        t.airborneBaseY = pos.y;
                    }
                    if (pos.y < t.airborneBaseY) t.airborneBaseY = pos.y;
                    float rise = pos.y - t.airborneBaseY;
                    if (rise > 15.0f && now - t.airborneStart > 2.8f)
                    {
                        t.flyStrikes++;
                        t.airborne = false;
                        if (t.flyStrikes >= 2)
                        {
                            t.flyStrikes = 0;
                            Violation(ctl, t, actor, CodeFly);
                        }
                    }
                }
                else
                {
                    t.airborne = false;
                    t.flyStrikes = 0;
                }

                // 5) Out-of-bounds altitude ceiling.
                float limit = Mathf.Max(30f, maxLegalY) + 10f;
                if (pos.y > limit)
                {
                    if (t.ceilingStart <= 0f) t.ceilingStart = now;
                    else if (now - t.ceilingStart > 2.0f)
                    {
                        Violation(ctl, t, actor, CodeOutOfBounds);
                        t.ceilingStart = now;
                    }
                }
                else t.ceilingStart = 0f;

                t.lastPos = pos;
                t.lastTime = now;
            }
        }

        private static void ResetSamples(Track t, Vector3 pos, float now)
        {
            t.lastPos = pos; t.lastTime = now;
            t.speedPos = pos; t.speedPosTime = now;
            t.speedStrikes = 0;
            t.noclipStrikes = 0;
            t.flyStrikes = 0;
            t.airborne = false;
            t.ceilingStart = 0f;
            t.linePos = pos; t.linePosTime = now;
        }

        private void Violation(UltraRunController ctl, Track t, int actor, int code)
        {
            float now = Time.time;
            if (now < t.cooldownUntil) return;
            t.cooldownUntil = now + 2.2f;
            t.strikes++;
            _totalViolations++;

            string name = "actor " + actor;
            try { if (t.ch != null && t.ch.photonView != null && t.ch.photonView.Owner != null) name = t.ch.photonView.Owner.NickName + " (" + actor + ")"; } catch { }

            if (t.strikes >= KickStrikes)
            {
                Plugin.Log.LogWarning($"[UltraGen][AntiCheat] KICK {name}: {CodeName(code)} (strike {t.strikes}/{KickStrikes}, stage={ctl.StageIndex + 1}, violations={_totalViolations})");
                try { ctl.Toast("Античит: " + name + " исключён (" + CodeName(code) + ")", new Color(1f, 0.35f, 0.3f)); } catch { }
                t.strikes = 0;
                t.bannedUntil = now + 2f;
                // Host-only kick path: PlayerHandler.Kick requires host; we only run on host.
                try
                {
                    if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && PhotonNetwork.IsMasterClient)
                        PlayerHandler.Kick(actor);
                }
                catch (System.Exception e) { Plugin.Log.LogWarning("[UltraGen][AntiCheat] kick failed: " + e.Message); }
            }
            else
            {
                Plugin.Log.LogWarning($"[UltraGen][AntiCheat] WARN {name}: {CodeName(code)} (strike {t.strikes}/{KickStrikes}, stage={ctl.StageIndex + 1})");
                try { ctl.Toast("Античит: " + name + " — " + CodeName(code) + " (" + t.strikes + "/" + KickStrikes + ")", new Color(1f, 0.72f, 0.3f)); } catch { }
            }

            try { ctl.NetStageEvent(13, actor, code); } catch { }
        }

        /// <summary>Called on every client when event 13 arrives (host included via ApplyNetStageEvent).</summary>
        public void HandleEvent(UltraRunController ctl, int actor, int code)
        {
            if (ctl == null) return;
            try
            {
                int local = -1;
                if (PhotonNetwork.LocalPlayer != null) local = PhotonNetwork.LocalPlayer.ActorNumber;
                if (local == actor)
                {
                    MarkGrace(actor, 3f);
                    ctl.WarpLocalToCheckpoint("Античит: " + CodeName(code) + " — возврат к чекпоинту");
                    ctl.Toast("Античит: " + CodeName(code) + " — возврат к чекпоинту", new Color(1f, 0.45f, 0.35f));
                }
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("[UltraGen][AntiCheat] HandleEvent: " + e.Message); }
        }
    }
}

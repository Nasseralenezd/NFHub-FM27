using System;
using FM.UI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace FM27CAPA
{
    /// 1.0.1, Faster Continue (the user, 21 Dec 2026: "Faster continue and add option inside the settings to toggle off/on",
    /// switch inside NFHub). While FM shows its Processing card after Continue, FM's frame cap (vsync, target frame rate)
    /// is lifted, and put back as FM wants it when processing ends. Found with FM27SkipIntro the same day: FM's start-up
    /// does one step of work per frame, and lifting the cap there cut ~30 small steps from 0.95 s to 0.24 s. Whether day
    /// processing gains too is what the log measures (seconds per in-game day, on and off).
    ///
    /// FM's state, two ways (first build: which one is reliable is not known yet, so both are logged):
    ///  - hook: ContinueManagerModule.SetContinueState(newState) (Harmony postfix)
    ///  - poll: the module's m_continueState.m_value, read every frame from the module instance the hooks saw (or found)
    /// The poll drives the boost whenever the module is known and alive, so a missed hook can never leave FM uncapped;
    /// a destroyed module (quit to menu, save load) counts as not processing.
    static class ContinueBoost
    {
        public static bool Enabled = true;

        static ContinueManagerModule _mod;
        static bool _hookProcessing;          // what the last SetContinueState said
        static bool _processing, _active;
        static int _wantVsync, _wantFps;     // what FM wants (kept up to date while the cap is lifted)
        static float _nextFind;
        static string _lastPollState;
        // the processing spell being timed
        static float _t0;
        static int _f0;
        static bool _spellBoosted, _spellMixed;
        static DateTime? _d0;
        static string _dateHow0, _idleHow;
        static DateTime? _idleDate;   // FM's date while it was last not processing
        // totals per mode, for the averages in the log
        static double _secOn, _secOff;
        static int _daysOn, _daysOff, _spellsOn, _spellsOff;
        static int _stateLogs, _pollLogs, _disagreeLogs, _spells;
        static float _disagreeSince = -1f;

        /// FM set its Continue state (Harmony postfix, inside FM: no exceptions out).
        internal static void OnState(ContinueManagerModule inst, ContinueManagerModule.ContinueFlowState s)
        {
            try
            {
                Keep(inst, "SetContinueState");
                _hookProcessing = s == ContinueManagerModule.ContinueFlowState.Processing;
                if (_stateLogs++ < 300) Log.W($"fast continue: hook state {s}");
            }
            catch (Exception e) { Log.ErrOnce("fast continue state", e); }
        }

        /// FM's game-processing binding changed (Harmony postfix): logged, and the module kept.
        internal static void OnProcessingChanged(ContinueManagerModule inst)
        {
            try
            {
                Keep(inst, "OnGameProcessingChanged");
                if (_stateLogs++ < 300) Log.W($"fast continue: FM processing binding changed (poll state {PollState() ?? "?"})");
            }
            catch (Exception e) { Log.ErrOnce("fast continue processing", e); }
        }

        static void Keep(ContinueManagerModule inst, string how)
        {
            if (inst is null || ReferenceEquals(inst, _mod)) return;
            if (!(_mod is null) && _mod.Pointer == inst.Pointer) return;
            _mod = inst;
            _idleDate = null;   // another module: another save may be loaded
            Log.W($"fast continue: FM's continue module found ({how})");
        }

        /// The module's state as FM holds it, null when there is no live module.
        static string PollState()
        {
            var s = Poll();
            return s.HasValue ? s.Value.ToString() : null;
        }

        static ContinueManagerModule.ContinueFlowState? Poll()
        {
            if (_mod is null) return null;
            try
            {
                if (_mod == null)   // Unity's check: the module was destroyed
                {
                    _mod = null;
                    // 1.0.1 (S28): what its last hook said went with it (FM destroys it after a match while that is still
                    // Processing): not processing until the next module says so
                    _hookProcessing = false;
                    _disagreeSince = -1f;
                    return null;
                }
                // 1.0.1 first run: the interop getter (boxed generic struct) gave garbage (-2141202896). Read FM's field
                // itself: ValueWithChangeNotify<ContinueFlowState> starts with its m_value (an int enum)
                if (_fieldOffset == 0)
                {
                    var f = IL2CPP.GetIl2CppField(Il2CppClassPointerStore<ContinueManagerModule>.NativeClassPtr, "m_continueState");
                    _fieldOffset = f == IntPtr.Zero ? -1 : (int)IL2CPP.il2cpp_field_get_offset(f);
                    Log.W($"fast continue: FM's state field at +0x{_fieldOffset:X}");
                }
                if (_fieldOffset <= 0) return null;
                int v = System.Runtime.InteropServices.Marshal.ReadInt32(_mod.Pointer + _fieldOffset);
                if (v < 0 || v > (int)ContinueManagerModule.ContinueFlowState.AttendMatch)
                {
                    if (_badReads++ < 3) Log.W($"fast continue: FM's state field reads {v} - not a state; the hook decides");
                    return null;
                }
                return (ContinueManagerModule.ContinueFlowState)v;
            }
            catch (Exception e) { Log.ErrOnce("fast continue poll", e); _mod = null; return null; }
        }

        static int _fieldOffset, _badReads;

        /// Every frame (Runner.Update).
        public static void Tick()
        {
            if (_mod is null && Time.realtimeSinceStartup >= _nextFind)
            {
                _nextFind = Time.realtimeSinceStartup + 10f;
                try
                {
                    var o = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<ContinueManagerModule>());
                    if (!(o is null)) Keep(o.Cast<ContinueManagerModule>(), "search");
                }
                catch (Exception e) { Log.ErrOnce("fast continue search", e); }
            }

            var polled = Poll();
            bool processing = polled.HasValue ? polled.Value == ContinueManagerModule.ContinueFlowState.Processing : _hookProcessing;
            if (polled.HasValue)
            {
                string ps = polled.Value.ToString();
                if (ps != _lastPollState) { if (_pollLogs++ < 300) Log.W($"fast continue: poll state {ps}"); _lastPollState = ps; }
                // the hook and FM's field should agree; say so (a few times) when they don't for more than a second
                bool hookP = _hookProcessing;
                if (hookP != processing)
                {
                    if (_disagreeSince < 0f) _disagreeSince = Time.realtimeSinceStartup;
                    else if (Time.realtimeSinceStartup - _disagreeSince > 1f && _disagreeLogs++ < 5)
                    {
                        Log.W($"fast continue: hook says {(hookP ? "processing" : "not processing")}, FM's field says {ps} (the field counts)");
                        _disagreeSince = float.MaxValue;
                    }
                }
                else _disagreeSince = -1f;
            }
            // 1.0.1 run 2: FM moves its date on before it says Processing, so a spell keeps the date seen while FM was idle
            if (!processing) { try { var d = Today(out string h); if (d.HasValue) { _idleDate = d; _idleHow = h; } } catch { } }
            if (processing != _processing)
            {
                _processing = processing;
                if (processing) SpellStart(); else SpellEnd();
            }

            bool want = Enabled && _processing;
            if (want && !_active) Lift();
            else if (!want && _active) Restore();
            if (!_active) return;
            // FM may set its cap again while processing: take it as what it wants and keep the cap lifted
            if (QualitySettings.vSyncCount != 0) { _wantVsync = QualitySettings.vSyncCount; QualitySettings.vSyncCount = 0; }
            if (Application.targetFrameRate != -1) { _wantFps = Application.targetFrameRate; Application.targetFrameRate = -1; }
        }

        /// The switch in NFHub's top bar (config FasterContinue).
        public static void SetEnabled(bool on)
        {
            if (on == Enabled) return;
            Enabled = on;
            if (_processing) _spellMixed = true;   // switched during a spell: that spell counts for neither mode
            Log.W("fast continue: switched " + (on ? "on" : "off") + Averages());
            bool want = Enabled && _processing;
            if (want && !_active) Lift();
            else if (!want && _active) Restore();
        }

        static void Lift()
        {
            _wantVsync = QualitySettings.vSyncCount;
            _wantFps = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _active = true;
        }

        static void Restore()
        {
            QualitySettings.vSyncCount = _wantVsync;
            Application.targetFrameRate = _wantFps;
            _active = false;
        }

        static void SpellStart()
        {
            _t0 = Time.realtimeSinceStartup;
            _f0 = Time.frameCount;
            _spellBoosted = Enabled;
            _spellMixed = false;
            if (_idleDate.HasValue) { _d0 = _idleDate; _dateHow0 = _idleHow; } else _d0 = Today(out _dateHow0);
            if (_spells++ < 5)
                Log.W($"fast continue: processing starts (FM wants vsync {QualitySettings.vSyncCount}, {Application.targetFrameRate} fps; " +
                      $"boost {(Enabled ? "on" : "off")}; date {(_d0.HasValue ? _d0.Value.ToString("d MMM yyyy") : "?")} from {_dateHow0})");
        }

        static void SpellEnd()
        {
            float sec = Time.realtimeSinceStartup - _t0;
            int frames = Time.frameCount - _f0;
            var d1 = Today(out string how1);
            int days = _d0.HasValue && d1.HasValue ? (int)Math.Round((d1.Value - _d0.Value).TotalDays) : -1;
            string mode = _spellMixed ? "switched during it" : _spellBoosted ? "boost on" : "boost off";
            // every spell counts (a day takes several: processing, messages, processing again); its days are the date steps
            if (!_spellMixed && days >= 0 && days < 400)
            {
                if (_spellBoosted) { _secOn += sec; _daysOn += days; _spellsOn++; }
                else { _secOff += sec; _daysOff += days; _spellsOff++; }
            }
            string dates = _d0.HasValue && d1.HasValue ? $"{_d0.Value:d MMM} -> {d1.Value:d MMM yyyy}" : "date unknown";
            Log.W($"fast continue: processed {(days >= 0 ? days + (days == 1 ? " day" : " days") : "? days")} in {sec:F2} s " +
                  $"({dates}, {(_dateHow0 == how1 ? how1 : _dateHow0 + "/" + how1)}), " +
                  $"{frames:N0} frames ({(sec > 0 ? frames / sec : 0):N0} fps), {mode}" + Averages());
        }

        static string Averages()
        {
            string a = "";
            if (_daysOn > 0) a += $" | on: {_secOn / _daysOn:F2} s/day over {_daysOn} days";
            if (_daysOff > 0) a += $" | off: {_secOff / _daysOff:F2} s/day over {_daysOff} days";
            return a;
        }

        /// FM's in-game date: from memory on a known FM build (exact, at once), else the top-bar date NFHub reads (may lag).
        static DateTime? Today(out string how)
        {
            try
            {
                if (MemReader.ReadGameDateAt(MemReader.GameDateAddr(), out int y, out int d))
                {
                    how = "memory";
                    return new DateTime(y, 1, 1).AddDays(d - 1);
                }
            }
            catch { }
            how = "top bar";
            return GameDate.Today;
        }
    }

    [HarmonyPatch]
    static class ContinueHooks
    {
        [HarmonyPatch(typeof(ContinueManagerModule), nameof(ContinueManagerModule.SetContinueState))]
        [HarmonyPostfix]
        static void SetContinueStatePost(ContinueManagerModule __instance, ContinueManagerModule.ContinueFlowState newState) =>
            ContinueBoost.OnState(__instance, newState);

        [HarmonyPatch(typeof(ContinueManagerModule), nameof(ContinueManagerModule.OnGameProcessingChanged))]
        [HarmonyPostfix]
        static void OnGameProcessingChangedPost(ContinueManagerModule __instance) => ContinueBoost.OnProcessingChanged(__instance);
    }
}

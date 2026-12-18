using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EllenJoe
{
    /// <summary>
    /// Applies the "fieldOfView" preference and keeps the BepInEx config in sync with the game's
    /// native Field of View slider. The game's CameraController already listens to the pref and
    /// updates Camera.fieldOfView / defaultFov live, so applying the pref is all that is needed.
    /// </summary>
    internal static class FovController
    {
        internal const string PrefKey = "fieldOfView";
        internal const float VanillaFov = 105f;
        internal const float MinAllowed = 45f;   // native slider min
        internal const float MaxAllowed = 160f;  // native slider max

        private static PrefsManager _prefs;
        private static bool _subscribed;
        private static bool _setting;
        private static float _lastApplied = -1f;
        private static Exception _lastEx;
        private static bool _sawTick;
        private static float _pendingCameraLog = -1f;
        private static int _lastTickFrame = -1;

        internal static void Reset()
        {
            _lastApplied = -1f;
        }

        public static void OptionsUpdatePostfix()
        {
            Tick();
        }

        /// <summary>
        /// Harmony prefix on CameraController.Update: removes the previous frame's camera lowering
        /// offset (only if the camera still holds the exact value we wrote) so the game's own
        /// MoveTowards logic never accumulates our offset.
        /// </summary>
        public static void CameraUpdatePrefix()
        {
            EllenBody.CameraPreTick();
        }

        /// <summary>
        /// Harmony postfix on CameraController.Update: runs the per-frame Tick (deduped, may already
        /// have run from OptionsManager.Update) and then unconditionally performs the camera-dependent
        /// work (camera lowering, rig binding, right-arm IK, weapon mount) after the game moved the camera.
        /// </summary>
        public static void CameraUpdatePostfix()
        {
            Tick();
            EllenBody.CameraPostTick();
        }

        private static void Tick()
        {
            try
            {
                // Both OptionsManager.Update and CameraController.Update call Tick; run once per frame.
                int frame = Time.frameCount;
                if (frame == _lastTickFrame) return;
                _lastTickFrame = frame;

                // Stage 6: full Ellen body (has its own try/catch, never throws into FOV logic).
                EllenBody.Tick();

                // Stage 7: UI theming (driven mainly by EllenUIDriver.Update; deduped per frame).
                EllenUI.Tick();

                // Stage 8: cold VFX (driven mainly by EllenVfxDriver.Update; deduped per frame).
                EllenVfx.Tick();

                // Stage 9: music replacement (hotkey F4, per-frame checks; never throws into FOV logic).
                EllenMusic.Tick();

                PrefsManager prefs = null;
                try { prefs = PrefsManager.Instance; }
                catch (Exception e)
                {
                    if (_lastEx == null || _lastEx.Message != e.Message)
                    {
                        _lastEx = e;
                        Plugin.Log.LogError("PrefsManager.Instance threw: " + e);
                    }
                }
                if (prefs == null) return;
                if (_lastEx != null)
                {
                    _lastEx = null;
                    Plugin.Log.LogInfo("PrefsManager.Instance available again.");
                }

                if (!ReferenceEquals(prefs, _prefs))
                {
                    _prefs = prefs;
                    _lastApplied = -1f;
                    if (!_subscribed)
                    {
                        PrefsManager.onPrefChanged += OnPrefChanged;
                        _subscribed = true;
                    }
                    if (!_sawTick)
                    {
                        _sawTick = true;
                        Plugin.Log.LogInfo("PrefsManager ready (scene '" + SceneManager.GetActiveScene().name
                            + "'), stored fieldOfView=" + _prefs.GetFloat(PrefKey, -1f));
                    }
                }

                float desired = Plugin.FovEnabled.Value ? Plugin.DefaultFov : VanillaFov;
                if (Mathf.Abs(_lastApplied - desired) > 0.001f)
                {
                    Apply(desired);
                }

                if (_pendingCameraLog > 0f && Time.unscaledTime >= _pendingCameraLog)
                {
                    _pendingCameraLog = -1f;
                    LogCamera("after pref change");
                }

                bool verbose = Plugin.Verbose.Value;
                if (verbose && Input.GetKeyDown(KeyCode.F10))
                {
                    LogCamera("F10");
                }
                if (verbose && Input.GetKeyDown(KeyCode.F9))
                {
                    float target = Mathf.Abs(_prefs.GetFloat(PrefKey, VanillaFov) - 110f) < 0.5f ? 100f : 110f;
                    // Same call the native slider makes (SettingsItemBuilder.ValueChanged ->
                    // PreferenceKey.SetFloatValue -> PrefsManager.SetFloat), so this exercises the
                    // full live-update + config-sync path.
                    _prefs.SetFloat(PrefKey, target);
                    Plugin.Log.LogInfo("[Debug] SetFloat(fieldOfView, " + target + ") (simulated slider change)");
                    _pendingCameraLog = Time.unscaledTime + 0.1f;
                }
            }
            catch (Exception e)
            {
                if (_lastEx == null || _lastEx.Message != e.Message)
                {
                    _lastEx = e;
                    Plugin.Log.LogError("FovController.Tick failed: " + e);
                }
            }
        }

        private static void Apply(float value)
        {
            _setting = true;
            try
            {
                _prefs.SetFloat(PrefKey, value);
                _lastApplied = value;
                Plugin.Log.LogInfo("Applied pref fieldOfView=" + value
                    + (Plugin.FovEnabled.Value ? " (Ellen mod)" : " (vanilla restore, FOV module disabled)"));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("SetFloat(fieldOfView) failed: " + e);
            }
            finally
            {
                _setting = false;
            }
        }

        private static void OnPrefChanged(string key, object value)
        {
            if (key != PrefKey) return;
            if (!(value is float)) return;
            float f = (float)value;
            if (_setting) return;
            if (!Plugin.FovEnabled.Value) return;
            float clamped = Mathf.Clamp(f, MinAllowed, MaxAllowed);
            if (Mathf.Abs(clamped - Plugin.FovDefault.Value) > 0.05f)
            {
                Plugin.FovDefault.Value = clamped;
                _lastApplied = clamped;
                Plugin.SaveConfig();
                Plugin.Log.LogInfo("fieldOfView changed in game to " + f + "; saved to config as " + clamped);
            }
        }

        private static void LogCamera(string reason)
        {
            try
            {
                float pref = _prefs != null ? _prefs.GetFloat(PrefKey, -1f) : -1f;
                Camera main = Camera.main;
                Plugin.Log.LogInfo("[Diag " + reason + "] pref fieldOfView=" + pref
                    + ", Camera.main=" + (main != null ? main.name : "null")
                    + ", camera.fieldOfView=" + (main != null ? main.fieldOfView.ToString("F2") : "-")
                    + ", config DefaultFov=" + Plugin.FovDefault.Value);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[Diag] failed: " + e);
            }
        }
    }
}

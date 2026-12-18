using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EllenJoe
{
    // ---------------------------------------- credits ----------------------------------------
    // ULTRAKILL (the base game) is a game by Arsi "Hakita" Patala (New Blood Interactive) and its
    // team; Ellen Joe (Zenless Zone Zero) is owned by HoYoverse.
    // This mod is a non-commercial FAN-MADE modification for personal use, written with an AI
    // assistant; it is NOT affiliated with, endorsed by or connected to HoYoverse, New Blood
    // Interactive, Arsi Patala or any member of the ULTRAKILL team.
    // -----------------------------------------------------------------------------------------
    /// <summary>
    /// Ellen Joe mod plugin.
    /// Fan-made ULTRAKILL modification written with an AI assistant; not affiliated with the
    /// ULTRAKILL team (Arsi "Hakita" Patala / New Blood Interactive) or HoYoverse (owner of
    /// Ellen Joe / Zenless Zone Zero). Fan art and assets are used for personal use only.
    /// Stage 5: Field of View 100 by default, synced with the game's native Field of View slider.
    /// Stage 6: full Ellen Joe body in first person under the Player root (head geometry cut
    /// offline, V1 FP arms hidden while active, procedural state animations). Per-frame work is
    /// driven by Harmony patches (FovController -> EllenBody.Tick / CameraPreTick / CameraPostTick)
    /// because components created before the first scene load do not receive Unity messages in
    /// this game. Revision 3 (0.6.2) lowers the camera to the model eye height and mounts the
    /// game's "Guns" transform to the right hand solved by IK. Revision 5 (0.6.3): wider/lower
    /// hand and weapon position, draw animation on weapon switch, dash hand adjustment.
    /// Revision 6 (0.6.4): "Guns" is physically parented to the right wrist bone, the grip anchor
    /// sits in the fist pocket, the hand tilts per weapon and all mounts are re-tuned lower.
    /// Revision 7 (0.6.5): two-handed hold for every weapon except the Revolver: the right hand
    /// sits slightly closer to the camera (HoldScale), the left arm is solved by a second 2-bone
    /// IK onto the weapon support anchor with per-weapon left finger curls, and the torso/left
    /// clavicle lean into a bladed support stance while a two-handed weapon is active.
    /// Revision 8 (0.6.6): realistic two-handed hold: modest centered stance with neck counter-yaw
    /// and run/dash/land pitch compensation, explicit per-weapon hold point, inward TwoYaw of the
    /// whole right-hand + gun + support assembly about the grip point, and gun-frame support
    /// anchors; Revolver stays on the approved rev 6 one-handed path.
    /// Stage 7 (0.7.0): light Ellen Joe UI theming (EllenUI): runtime swap of selected UI art
    /// (chibi Ellen, cold palette masks, level tiles, ranks, wordmark, circuit background)
    /// with clean restore when [UI] Enabled=false or F6 is pressed.
    /// Stage 8 (0.8.0): cold VFX retint (EllenVfx): a few vanilla VFX materials get cold-palette
    /// textures from assets\vfx, warm explosion flashes / lights are recoloured; clean restore
    /// when [VFX] Enabled=false or F5 is pressed.
    /// Stage 9 (0.9.0): music replacement (EllenMusic): the normal-game music clips are swapped at
    /// runtime to the 8 user-supplied tracks (which the user controls from the audio folder);
    /// frozone / chalice of mind are used only for boss themes. [Music] Enabled=false or F4 restores
    /// the original clips.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInProcess("ULTRAKILL.exe")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.ivan.ellenjoe";
        public const string Name = "Ellen Joe Fan Mod (fan-made, AI-written; not affiliated with ULTRAKILL or HoYoverse)";
        public const string Version = "0.9.0";

        internal static ManualLogSource Log;
        internal static Plugin Instance;
        internal static ConfigEntry<bool> FovEnabled;
        internal static ConfigEntry<float> FovDefault;
        internal static ConfigEntry<bool> ModelEnabled;
        internal static ConfigEntry<float> ModelEyeHeight;
        internal static ConfigEntry<float> ModelForwardOffset;
        internal static ConfigEntry<bool> UIEnabled;
        internal static ConfigEntry<bool> VfxEnabled;
        internal static ConfigEntry<bool> MusicEnabled;
        internal static ConfigEntry<bool> Verbose;
        internal static string AssetDir;

        public static float DefaultFov
        {
            get { return Mathf.Clamp(FovDefault.Value, FovController.MinAllowed, FovController.MaxAllowed); }
        }

        internal static void SaveConfig()
        {
            try
            {
                if (Instance != null && Instance.Config != null) Instance.Config.Save();
            }
            catch (Exception e)
            {
                if (Log != null) Log.LogWarning("Config.Save failed: " + e.Message);
            }
        }

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            try
            {
                string dllPath = Info != null ? Info.Location : null;
                string baseDir = !string.IsNullOrEmpty(dllPath) ? Path.GetDirectoryName(dllPath) : Paths.PluginPath;
                AssetDir = Path.Combine(baseDir, "assets");
            }
            catch (Exception e)
            {
                Log.LogWarning("Could not resolve asset directory: " + e.Message);
            }

            FovEnabled = Config.Bind("FOV", "Enabled", true,
                "[Fan-made ULTRAKILL modification, written with an AI assistant. ULTRAKILL is by Arsi \"Hakita\" Patala, "
                + "New Blood Interactive and the ULTRAKILL team; Ellen Joe / Zenless Zone Zero belongs to HoYoverse. "
                + "This mod is not affiliated with or endorsed by them.] "
                + "Apply the Ellen Joe Field of View default and sync the game's Field of View slider with the config. "
                + "When disabled, the vanilla FOV (105) is restored.");
            FovDefault = Config.Bind("FOV", "DefaultFov", 100f,
                "Field of view applied on startup (vanilla default is 105). "
                + "Moving the in-game Field of View slider updates this value automatically.");
            ModelEnabled = Config.Bind("Model", "Enabled", true,
                "Show the full Ellen Joe body in first person under the Player root. While enabled, the "
                + "vanilla V1 first-person arm renderers are hidden (weapons stay visible). When disabled, "
                + "the vanilla arms are restored and the Ellen body is removed.");
            ModelEyeHeight = Config.Bind("Model", "EyeHeight", 1.30f,
                "Height (metres above the body root) of the first-person eye point the camera is bound "
                + "to. The camera is lowered from the vanilla 1.40 m by (1.40 - EyeHeight) so the body's "
                + "feet stay exactly on the ground. 0 or an invalid value falls back to 1.30.");
            ModelForwardOffset = Config.Bind("Model", "ForwardOffset", 0.18f,
                "Forward offset (metres) of the first-person eye point from the body centre. "
                + "Automatically raised to at least (1.48 - EyeHeight) so the collar never clips the "
                + "camera when looking down; valid range 0.08..0.30.");
            UIEnabled = Config.Bind("UI", "Enabled", true,
                "Stage 7 light UI theming: replaces selected game UI art (chibi Ellen art on the main menu, "
                + "difficulty select, level tiles, ranks, locked cards, wordmark, circuit background and "
                + "cold-palette UI masks) at runtime. Game texts, layout and behaviour are untouched; "
                + "when disabled the original sprites are restored. F6 toggles live (saved to config).");
            VfxEnabled = Config.Bind("VFX", "Enabled", true,
                "Stage 8 cold VFX: replaces a few vanilla VFX textures (muzzle flash, sparks, "
                + "shockwave, flame, blood) with cold blue / ice-white versions and recolours warm "
                + "explosion flashes and lights. Gameplay reads (enemy spawn telegraphs, projectiles, "
                + "charge beams, checkpoint, HUD, health) are untouched; when disabled the original "
                + "textures / colours are restored. F5 toggles live (saved to config).");
            MusicEnabled = Config.Bind("Music", "Enabled", true,
                "Stage 9 music replacement: swaps the normal-game music clips (clean / battle / boss themes and "
                + "non-jingle music cues) to the user's 8 tracks at runtime. frozone and chalice of mind are used "
                + "only on boss themes. When disabled the original game music is restored. F4 toggles live "
                + "(saved to config).");
            Verbose = Config.Bind("Debug", "Verbose", false,
                "Verbose diagnostics: F10 logs current pref/camera FOV, F9 toggles 100/110 to test live update, "
                + "F8 logs the Ellen body state, F7 toggles Model.Enabled live, F6 toggles UI.Enabled live, "
                + "F5 toggles VFX.Enabled live (all saved to config). Also logs per-weapon renderer geometry once per weapon (used to tune weapon mounts).");

            _harmony = new Harmony(Guid);
            Patch("OptionsManager", "Update", null, "OptionsUpdatePostfix");
            Patch("CameraController", "Update", "CameraUpdatePrefix", "CameraUpdatePostfix");

            string prefsDir = null;
            try { prefsDir = Paths.ConfigPath; } catch { }
            string gameDir = null;
            try { gameDir = Paths.GameRootPath; } catch { }
            EllenMusic.Init(_harmony, prefsDir, gameDir);

            SceneManager.sceneLoaded += OnSceneLoaded;
            EllenUI.Init();
            EllenVfx.Init();
            Log.LogInfo(Name + " " + Version + " loaded. FOV enabled=" + FovEnabled.Value
                + ", default=" + DefaultFov + ", native slider range=" + FovController.MinAllowed + ".." + FovController.MaxAllowed
                + "; model enabled=" + ModelEnabled.Value + ", eyeHeight=" + ModelEyeHeight.Value
                + ", eyeForward=" + ModelForwardOffset.Value
                + "; ui enabled=" + UIEnabled.Value
                + "; vfx enabled=" + VfxEnabled.Value
                + "; music enabled=" + MusicEnabled.Value
                + ", assetDir=" + AssetDir);
        }

        private void Patch(string typeName, string methodName, string prefixName, string postfixName)
        {
            try
            {
                Type targetType = AccessTools.TypeByName(typeName);
                if (targetType == null)
                {
                    Log.LogWarning("Harmony: type " + typeName + " not found; " + methodName + " patch skipped.");
                    return;
                }
                MethodInfo target = AccessTools.Method(targetType, methodName);
                if (target == null)
                {
                    Log.LogWarning("Harmony: method " + typeName + "." + methodName + " not found; patch skipped.");
                    return;
                }
                MethodInfo prefix = null;
                MethodInfo postfix = null;
                if (!string.IsNullOrEmpty(prefixName))
                {
                    prefix = typeof(FovController).GetMethod(prefixName,
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (prefix == null)
                    {
                        Log.LogWarning("Harmony: prefix " + prefixName + " not found.");
                        return;
                    }
                }
                if (!string.IsNullOrEmpty(postfixName))
                {
                    postfix = typeof(FovController).GetMethod(postfixName,
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (postfix == null)
                    {
                        Log.LogWarning("Harmony: postfix " + postfixName + " not found.");
                        return;
                    }
                }
                _harmony.Patch(target,
                    prefix: prefix != null ? new HarmonyMethod(prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(postfix) : null);
                Log.LogInfo("Harmony patched " + typeName + "." + methodName + " ("
                    + (prefixName ?? "-") + " / " + (postfixName ?? "-") + ")");
            }
            catch (Exception e)
            {
                Log.LogError("Harmony patch " + typeName + "." + methodName + " failed: " + e);
            }
        }

        private void OnDestroy()
        {
            // Harmony patches stay applied for the lifetime of this assembly (the plugin component
            // itself is destroyed by BepInEx right after startup, before the first scene loads).
            try { SceneManager.sceneLoaded -= OnSceneLoaded; } catch { }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Log != null) Log.LogInfo("Scene loaded: " + scene.name);
            FovController.Reset();
            EllenUI.OnSceneLoaded();
            EllenVfx.OnSceneLoaded();
            EllenMusic.OnSceneLoaded(scene.name);
        }
    }
}

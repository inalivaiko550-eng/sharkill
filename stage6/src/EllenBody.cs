using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace EllenJoe
{
    // Fan-made ULTRAKILL modification written with an AI assistant. Not affiliated with the
    // ULTRAKILL team (Arsi "Hakita" Patala / New Blood Interactive) or HoYoverse (Ellen Joe, ZZZ).
    /// <summary>
    /// Stage 6: full Ellen Joe body attached under the Player root (feet at root, yaw follows the
    /// Player/CameraController rotation). The own head/neck skin geometry is cut offline and the
    /// first-person camera is bound to an invisible eye marker on the neck bone, so the body never
    /// shakes relative to the view while pitch/roll look stays free. V1 first-person arms are
    /// disabled (never destroyed) while the model is active, and a small procedural pose layer
    /// (idle / run / jump / fall / land / dash / slide) drives the skeleton.
    /// Revision 3 (0.6.2): the camera is lowered by (vanilla default camera height - EyeHeight)
    /// with a non-cumulative Harmony prefix/postfix offset, the eye marker is placed at the lower
    /// eye point, the right arm is solved with a 2-bone analytic IK so the palm holds the weapon
    /// in a camera-relative position, and the game's "Guns" transform is mounted to the right
    /// wrist (Revolver and Nailgun clones; other weapons keep their vanilla camera attachment).
    /// Revision 5 (0.6.3): the right hand is moved wider/lower, the weapon sits lower in the
    /// hand (all 5 weapon groups re-tuned for near-plane/frustum/crosshair safety), the hand
    /// plays a draw animation on every weapon switch (weapon comes up from below-left, pitched
    /// down) and shifts slightly inward/up while dashing to stay within arm reach.
    /// Revision 6 (0.6.4): the game's "Guns" transform is physically parented to the right wrist
    /// bone (手首.R) so the weapon follows the hand exactly; its grip anchor lands in the fist
    /// pocket, the hand tilts per weapon to match the handle slant, the hand sits lower/closer to
    /// the camera and all 5 mounts were re-tuned offline.
    /// Revision 7 (0.6.5): two-handed hold for Shotgun/Nailgun/Railcannon/Rocket (Revolver stays
    /// one-handed): per-weapon hold-point scale, support anchor/offset/roll and left finger
    /// curls; a second 2-bone IK solves the left arm onto the weapon support anchor, while the
    /// chest and left clavicle lean into a bladed support stance (skipped for Revolver).
    /// Revision 8 (0.6.6): realistic two-handed hold: modest centered bladed stance (chest pitch
    /// -10 / yaw +14 / clavicle 50, neck counter-yaw, run/dash/land pitch compensation), a lower
    /// central hold point per weapon, and the whole right-hand + gun + support assembly yaws
    /// inward by TwoYaw about the grip point (the gun keeps its exact relation to the right
    /// wrist, so the fist grip never changes). The left hand anchors on the gun in its own frame.
    /// Driven from FovController.Tick (Harmony postfix on OptionsManager.Update) for pose/state and
    /// EllenBody.CameraPostTick (Harmony postfix on CameraController.Update) for camera lowering,
    /// rig binding, arm IK and weapon mount, so all of it runs after the game moved the camera.
    /// </summary>
    internal static class EllenBody
    {
        private sealed class AnimBone
        {
            public string Name;
            public Transform T;
            public Quaternion RestRot;
            public Vector3 RestPos;
            public Quaternion InvParent;
            public Quaternion Delta;
            public Vector3 Offset;

            public void Reset()
            {
                Delta = Quaternion.identity;
                Offset = Vector3.zero;
            }

            public void Rotate(Vector3 axisChar, float deg)
            {
                if (T == null || Mathf.Abs(deg) < 1e-4f) return;
                Vector3 axisLocal = InvParent * axisChar;
                Delta = Quaternion.AngleAxis(deg, axisLocal) * Delta;
            }

            public void RotX(float deg) { Rotate(Vector3.right, deg); }
            public void RotY(float deg) { Rotate(Vector3.up, deg); }
            public void RotZ(float deg) { Rotate(Vector3.forward, deg); }

            public void Translate(Vector3 dChar)
            {
                if (T == null) return;
                Offset += InvParent * dChar;
            }

            public void Apply()
            {
                if (T == null) return;
                T.localRotation = Delta * RestRot;
                if (Offset.sqrMagnitude > 1e-12f) T.localPosition = RestPos + Offset;
            }
        }

        private static FullBodyData _data;
        private static bool _loadTried;
        private static GameObject _rigGo;
        private static SkinnedMeshRenderer _smr;
        private static Transform _player;
        private static Transform _eyeT;

        // camera-to-body binding clamps: the eye marker follows the camera exactly except for
        // extreme cases (camera shake pulling the view toward walls, the slide camera drop) where
        // dragging the whole body along would clip it into geometry or far under the floor
        private const float MaxFollowDown = 0.30f;   // deepest the body may sink below the feet plane
        private const float MaxFollowUp = 0.10f;
        private const float MaxFollowHorizontal = 0.25f;
        private static int _clampHits;

        // ---- revision 3: camera lowering, right-arm IK and weapon mount ----
        private const float DefaultEyeHeight = 1.30f;
        private const float DefaultEyeForward = 0.18f;
        private const float SafeEyeForwardSum = 1.48f;   // eyeForward >= 1.48 - eyeHeight avoids collar clipping
        private const float MinEyeHeight = 1.0f, MaxEyeHeight = 1.6f;
        private const float MinEyeForward = 0.08f, MaxEyeForward = 0.30f; // collar geometry ends at z=0.078
        private const float DefaultVanillaCamHeight = 1.40f;
        private const float MaxAimUp = 0f;               // no look-up gun pitch: arm stays in reach when looking up
        private const float MaxAimDown = 90f;            // no look-down clamp: weapon stays fixed relative to camera
        // hand grip point in aim (camera pitch) space: right, up, forward. Revision 6: closer to the
        // body and lower than rev 5 (was 0.26,-0.23,0.13); the hand tilts per weapon (Slant in the
        // mount table) so the fist channel follows the handle axis of the held weapon.
        private static readonly Vector3 HandCam = new Vector3(0.23f, -0.18f, 0.18f);
        // extra hand offset during dash (pulls the hand closer to the shoulder so IK never clamps)
        private static readonly Vector3 DashHandOffset = new Vector3(-0.06f, 0.08f, 0.01f);
        // draw animation: hand starts below-left and the weapon pitches down, then eases into aim
        private static readonly Vector3 DrawHandOffset = new Vector3(-0.04f, -0.05f, -0.01f);
        private const float DrawPitchDeg = 30f;
        private const float DrawDuration = 0.28f;
        // grip centre in right wrist-bone local coordinates (wrist rest axes: -z fingers, +x thumb, +y back of hand)
        private static readonly Vector3 GripLocal = new Vector3(0f, -0.035f, -0.06f);
        // fist pocket centre in right wrist-bone local coordinates (between the curled fingertips
        // and the palm, measured offline on the skinned hand): the weapon's grip anchor G lands
        // exactly here, so the handle sits inside the closed fist
        private static readonly Vector3 CavityLocal = new Vector3(0f, -0.023f, -0.056f);
        // elbow pole direction in character/rig space (outward, down, back)
        private static readonly Vector3 PoleRig = new Vector3(0.55f, -0.65f, -0.52f);
        // wrist local axes in aim space: local x -> +Y (thumb up), local y -> +X (back of hand), local z -> -Z
        private static readonly Quaternion RDes = new Quaternion(0.70710678f, 0.70710678f, 0f, 0f);
        private const float DefaultHandTilt = 25f;       // hand tilt used when no known weapon is active

        // ---- revision 7: two-handed support hold (offline model twohand_model.py) ----
        // left wrist local axes in aim space: local x -> +Z (barrel), local y -> +Y (palm up),
        // local z -> -X (fingers point right across the weapon). LDes = Euler(0,-90,0).
        private static readonly Quaternion LDes = Quaternion.Euler(0f, -90f, 0f);
        // left fist pocket centre in left wrist-bone local coordinates (mirror of CavityLocal)
        private static readonly Vector3 LCavity = new Vector3(0f, 0.023f, -0.056f);
        // left elbow pole direction in character/rig space (outward left, down, back)
        // rev 8: more outward/less backward so the support elbow stays left of the chest
        private static readonly Vector3 PoleL = new Vector3(-0.75f, -0.55f, -0.35f);
        // rev 8: modest centered bladed stance for two-handed weapons (degrees). Chest pitch is
        // negative = slight lean back (shoulders forward relative to the eye), yaw + = left
        // shoulder forward, left clavicle protracts slightly, neck counter-yaws to keep the head
        // centered. Extra chest pitch keeps the shoulders in reach while running / dashing /
        // landing / jumping; SlideKeepTwo is the fraction of chest assist kept while sliding
        // (the clavicle assist always stays). All scaled by the two-hand weight (Revolver = 0).
        private const float ChestPitchTwo = -10f;
        private const float ChestYawTwo = 14f;
        private const float ClavYawTwo = 50f;
        private const float NeckYawTwo = -7f;
        private const float SlideKeepTwo = 0.5f;
        private const float RunChestPitchTwo = -8f;
        private const float DashChestPitchTwo = -24f;
        private const float LandChestPitchTwo = -10f;
        private const float UpChestPitchTwo = -4f;
        private const float DownChestPitchTwo = -8f;
        private const float TwoHandWeightRate = 12f;     // weight/sec for entering/leaving the two-handed stance

        // per-weapon mount: grip anchor G (physical handle point in vanilla Guns-local coords),
        // uniform scale and grip slant (deg, handle axis leans forward at the top). The hand tilt
        // equals the slant so the curled fist wraps the handle; extra pitch/yaw/roll are aim-space
        // tweaks (Unity Euler order). Tuned offline (rev 6) for: handle in the fist pocket,
        // near-plane/frustum/crosshair safety over the full pitch range in base/dash/draw states,
        // and arm reach over the procedural body pose table.
        // Two-hand fields (rev 8): TwoHand = left arm supports the weapon, HoldPoint = right-hand
        // grip point in aim space (right, up, forward; rev 8 replaced the rev 7 HandCam * HoldScale),
        // TwoYaw = inward yaw (deg) of the whole right-hand + gun + support assembly about the
        // grip point (the gun keeps its exact relation to the right wrist), SupportS = support
        // anchor in scaled aim-rel-G coordinates (gun frame), SupportOff = extra support offset
        // in the yawed gun frame (zero in rev 8), SupportRoll = extra left-hand roll (deg),
        // LeftCurl1/2/3 + LeftThumb = left finger curls. HoldScale is kept for diagnostics.
        private struct WeaponMount
        {
            public Vector3 Grip;
            public float Scale;
            public float Slant;
            public float ExtraPitch;
            public float Yaw;
            public float Roll;
            public bool TwoHand;
            public float HoldScale;
            public Vector3 HoldPoint;
            public float TwoYaw;
            public Vector3 SupportS;
            public Vector3 SupportOff;
            public float SupportRoll;
            public float LeftCurl1, LeftCurl2, LeftCurl3, LeftThumb;
        }
        private static readonly WeaponMount RevolverMount = new WeaponMount { Grip = new Vector3(0.38f, -0.74f, 0.62f), Scale = 0.17f, Slant = 26f, ExtraPitch = 0f, Yaw = 0f, Roll = 0f, HoldScale = 1f };
        private static readonly WeaponMount ShotgunMount = new WeaponMount
        {
            Grip = new Vector3(0.44f, -1.30f, 0.60f), Scale = 0.16f, Slant = 26f,
            TwoHand = true, HoldScale = 1f, HoldPoint = new Vector3(0.108000f, -0.191753f, 0.173595f), TwoYaw = -18f,
            SupportS = new Vector3(0.008f, 0.030f, 0.095f), SupportOff = Vector3.zero,
            SupportRoll = 0f, LeftCurl1 = 25f, LeftCurl2 = 18f, LeftCurl3 = 12f, LeftThumb = -25f
        };
        private static readonly WeaponMount NailgunMount = new WeaponMount
        {
            Grip = new Vector3(0.395f, -0.88f, -0.05f), Scale = 0.165f, Slant = 12f,
            TwoHand = true, HoldScale = 1f, HoldPoint = new Vector3(0.108000f, -0.190832f, 0.173913f), TwoYaw = -18f,
            SupportS = new Vector3(-0.040f, 0.003f, 0.100f), SupportOff = Vector3.zero,
            SupportRoll = 20f, LeftCurl1 = 30f, LeftCurl2 = 20f, LeftCurl3 = 12f, LeftThumb = -10f
        };
        private static readonly WeaponMount RailcannonMount = new WeaponMount
        {
            Grip = new Vector3(0.60f, -0.93f, -0.22f), Scale = 0.14f, Slant = 30f,
            TwoHand = true, HoldScale = 1f, HoldPoint = new Vector3(0.108000f, -0.192000f, 0.173464f), TwoYaw = -15f,
            SupportS = new Vector3(0.024f, -0.038f, 0.070f), SupportOff = Vector3.zero,
            SupportRoll = 15f, LeftCurl1 = 50f, LeftCurl2 = 75f, LeftCurl3 = 40f, LeftThumb = -15f
        };
        private static readonly WeaponMount RocketMount = new WeaponMount
        {
            Grip = new Vector3(0.37f, -0.82f, 0.03f), Scale = 0.15f, Slant = 15f, Yaw = -4f,
            TwoHand = true, HoldScale = 1f, HoldPoint = new Vector3(0.108000f, -0.191035f, 0.173864f), TwoYaw = -14f,
            SupportS = new Vector3(0.020f, 0.018f, 0.085f), SupportOff = Vector3.zero,
            SupportRoll = 30f, LeftCurl1 = 45f, LeftCurl2 = 30f, LeftCurl3 = 18f, LeftThumb = -10f
        };
        private static readonly WeaponMount DefaultMount = new WeaponMount { Grip = Vector3.zero, Scale = 1f, Slant = DefaultHandTilt, HoldScale = 1f };

        private static float _eyeHeight = DefaultEyeHeight, _eyeForward = DefaultEyeForward, _camDrop = 0.10f;
        private static bool _camOffsetApplied;
        private static Transform _camT;
        private static Vector3 _camLastGame, _camLastFinal;

        private static Transform _shoulderR;
        private static Quaternion _restRotSho, _restRotWri, _restParentArm, _restParentElb, _restParentWri;
        private static Vector3 _restDirArm, _restDirFore;
        private static float _restLenArm, _restLenFore;
        private static bool _ikReady;
        private static int _ikClampHits;
        private static float _lastGripErr, _lastReach, _lastHandErr;
        private static float _diagCamGameY, _diagCamFinalY, _diagCamWorldY, _diagEyeDelta = -1f, _diagCamNear;
        private static string _diagCamName = "";

        // left (support) arm IK state (rev 7)
        private static Transform _shoulderL;
        private static Quaternion _restRotShoL, _restRotWriL, _restParentArmL, _restParentElbL, _restParentWriL;
        private static Vector3 _restDirArmL, _restDirForeL;
        private static float _restLenArmL, _restLenForeL;
        private static bool _ikReadyL;
        private static int _lClampHits;
        private static float _lastLReach, _lastLGripErr, _lastLHandErr;
        private static float _twoHandWeight, _lastTwoHandW;

        // per-frame right-hand/weapon frame shared with the left-arm IK (set in UpdateRightArmIk)
        private static bool _curHasWM, _curTwoHand;
        private static WeaponMount _curWM;
        private static Quaternion _curRAim = Quaternion.identity, _curRDraw = Quaternion.identity, _curRYaw = Quaternion.identity;
        private static Vector3 _curPocketRig;
        // last two-handed weapon frame, kept during the two-hand weight fade-out (weapon switch to
        // the Revolver) so the support hand lets go smoothly instead of popping
        private static WeaponMount _leftWM;
        private static Quaternion _leftRAim = Quaternion.identity, _leftRDraw = Quaternion.identity, _leftRYaw = Quaternion.identity;
        private static Vector3 _leftPocketRig;
        private static float _lastHoldK = 1f;

        private sealed class FingerCurl
        {
            public Transform T;
            public Quaternion RestLocal;
            public float Deg;
            public int Slot;   // left hand only: 0=curl1, 1=curl2, 2=curl3, 3=thumb
        }
        private static readonly List<FingerCurl> _fingerCurls = new List<FingerCurl>();
        private static readonly List<FingerCurl> _fingerCurlsL = new List<FingerCurl>();

        private static Transform _gunsT;
        private static bool _gunsSaved, _mountActive;
        private static Vector3 _gunsSavedPos, _gunsSavedScale;
        private static Quaternion _gunsSavedRot;
        private static Transform _gunsOrigParent;
        private static string _lastMountWeapon = "";
        private static float _nextMountLog;
        private static float _lastMountGripErr, _lastMountRotErr;
        private static float _lastMountTilt = DefaultHandTilt, _lastMountK = 1f;

        // draw animation state: timer counts down from DrawDuration after each weapon switch
        private static GameObject _drawWeapon;
        private static float _drawTimer, _lastDrawW;

        private static readonly List<AnimBone> _anim = new List<AnimBone>();
        private static AnimBone _hips, _upper, _upper1, _upper2, _neck;
        private static AnimBone _thighL, _thighR, _kneeL, _kneeR, _ankleL, _ankleR;
        private static AnimBone _armL, _armR, _elbowL, _elbowR, _wristL, _wristR;
        private static AnimBone _clavL;

        private static readonly List<SkinnedMeshRenderer> _hiddenArms = new List<SkinnedMeshRenderer>();
        private static readonly HashSet<int> _loggedHidden = new HashSet<int>();
        private static float _nextArmScan;

        private static float _runWeight, _slideWeight, _dashWeight, _airWeight, _upWeight, _downWeight;
        private static float _runPhase, _idleT, _landTimer, _landStrength, _prevVy;
        private static float _nextDiag;
        private static bool _wasGrounded = true;
        private static bool _prevDead;
        private static bool _prevSmrEnabled = true;
        private static Exception _lastError;

        public static void Tick()
        {
            try
            {
                bool enabled = Plugin.ModelEnabled != null && Plugin.ModelEnabled.Value;
                if (Plugin.Verbose != null && Plugin.Verbose.Value && Input.GetKeyDown(KeyCode.F7) && Plugin.ModelEnabled != null)
                {
                    Plugin.ModelEnabled.Value = !Plugin.ModelEnabled.Value;
                    Plugin.SaveConfig();
                    Plugin.Log.LogInfo("[Debug] Model.Enabled toggled to " + Plugin.ModelEnabled.Value);
                    enabled = Plugin.ModelEnabled.Value;
                }
                NewMovement nm = null;
                try { nm = NewMovement.Instance; }
                catch (Exception) { }

                if (!enabled)
                {
                    if (_rigGo != null || _hiddenArms.Count > 0 || _camOffsetApplied || _gunsSaved || _mountActive) Detach("model disabled in config");
                    return;
                }
                if (nm == null || !nm.activated || nm.transform == null)
                {
                    if (_rigGo != null || _hiddenArms.Count > 0 || _camOffsetApplied || _gunsSaved || _mountActive) Detach("player inactive or unavailable");
                    return;
                }

                Transform pt = nm.transform;
                if (_player != pt || _rigGo == null)
                {
                    if (_rigGo != null || _hiddenArms.Count > 0 || _camOffsetApplied || _gunsSaved || _mountActive) Detach("player changed");
                    Attach(pt, nm);
                }
                if (_rigGo == null || _smr == null) return;

                HideVanillaArms(pt);
                UpdatePose(nm);
                if (Plugin.Verbose != null && Plugin.Verbose.Value)
                {
                    if (Input.GetKeyDown(KeyCode.F8)) LogState(nm);
                    float now = Time.unscaledTime;
                    if (now >= _nextDiag)
                    {
                        _nextDiag = now + 1f;
                        LogState(nm);
                        LogWeaponDiag(nm);
                    }
                }
            }
            catch (Exception e)
            {
                if (_lastError == null || _lastError.Message != e.Message)
                {
                    _lastError = e;
                    Plugin.Log.LogError("EllenBody.Tick failed: " + e);
                }
            }
        }

        private static void ResetAnimState()
        {
            _runWeight = _slideWeight = _dashWeight = _airWeight = _upWeight = _downWeight = 0f;
            _runPhase = _idleT = _landTimer = _landStrength = _prevVy = 0f;
            _wasGrounded = true;
            _prevDead = false;
            _prevSmrEnabled = true;
            _nextDiag = 0f;
            _clampHits = 0;
            _drawWeapon = null;
            _drawTimer = 0f;
            _lastDrawW = 0f;
            _twoHandWeight = 0f;
            _lastTwoHandW = 0f;
            _leftWM = DefaultMount;
            _leftRAim = Quaternion.identity;
            _leftRDraw = Quaternion.identity;
            _leftRYaw = Quaternion.identity;
            _leftPocketRig = Vector3.zero;
            _lastHoldK = 1f;
            _lClampHits = 0;
            _lastLReach = _lastLGripErr = _lastLHandErr = 0f;
            _curHasWM = false;
            _curTwoHand = false;
        }

        private static void Detach(string reason)
        {
            RestoreCamera();
            RestoreGuns();
            RestoreArms();
            if (_rigGo != null)
            {
                try { UnityEngine.Object.Destroy(_rigGo); } catch (Exception) { }
                Plugin.Log.LogInfo("Ellen body detached (" + reason + ").");
            }
            _rigGo = null;
            _smr = null;
            _eyeT = null;
            _player = null;
            _anim.Clear();
            _hips = _upper = _upper1 = _upper2 = _neck = null;
            _thighL = _thighR = _kneeL = _kneeR = _ankleL = _ankleR = null;
            _armL = _armR = _elbowL = _elbowR = _wristL = _wristR = null;
            _shoulderR = null;
            _shoulderL = null;
            _clavL = null;
            _fingerCurls.Clear();
            _fingerCurlsL.Clear();
            _ikReady = false;
            _ikReadyL = false;
            _ikClampHits = 0;
            _lClampHits = 0;
            _lastGripErr = _lastReach = 0f;
            _lastLReach = _lastLGripErr = _lastLHandErr = 0f;
            _lastMountGripErr = _lastMountRotErr = 0f;
            _lastMountWeapon = "";
            _nextArmScan = 0f;
            ResetAnimState();
        }

        private static void ComputeEyeConfig(NewMovement nm, out float eyeH, out float eyeF, out float drop)
        {
            float rawH = Plugin.ModelEyeHeight != null ? Plugin.ModelEyeHeight.Value : DefaultEyeHeight;
            if (float.IsNaN(rawH) || rawH <= 0f) rawH = DefaultEyeHeight;
            eyeH = Mathf.Clamp(rawH, MinEyeHeight, MaxEyeHeight);
            float rawF = Plugin.ModelForwardOffset != null ? Plugin.ModelForwardOffset.Value : DefaultEyeForward;
            if (float.IsNaN(rawF)) rawF = DefaultEyeForward;
            eyeF = Mathf.Max(rawF, SafeEyeForwardSum - eyeH);
            eyeF = Mathf.Clamp(eyeF, MinEyeForward, MaxEyeForward);
            float baseY = DefaultVanillaCamHeight;
            if (nm != null && nm.cc != null && nm.cc.originalPos.y >= 1.0f && nm.cc.originalPos.y <= 1.6f)
            {
                baseY = nm.cc.originalPos.y;
            }
            drop = Mathf.Clamp(baseY - eyeH, -0.25f, 0.50f);
        }

        private static void Attach(Transform pt, NewMovement nm)
        {
            if (!_loadTried)
            {
                _loadTried = true;
                try
                {
                    Material baseMat = FindBaseMaterial(pt);
                    if (baseMat == null)
                    {
                        Plugin.Log.LogError("Ellen body: no ULTRAKILL/Master material found under Player; model not attached.");
                        return;
                    }
                    _data = FullBodyData.Load(Plugin.AssetDir, baseMat);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError("Ellen body load failed: " + e);
                    _data = null;
                    return;
                }
            }
            if (_data == null) return;

            _player = pt;
            _rigGo = new GameObject("EllenRig");
            _rigGo.layer = pt.gameObject.layer;
            _rigGo.transform.SetParent(pt, false);
            _rigGo.transform.localPosition = Vector3.zero;
            _rigGo.transform.localRotation = Quaternion.identity;
            _rigGo.transform.localScale = Vector3.one;

            int nb = _data.Bones.Length;
            var boneT = new Transform[nb];
            for (int i = 0; i < nb; i++)
            {
                BoneDef b = _data.Bones[i];
                var go = new GameObject(b.Name);
                go.layer = _rigGo.layer;
                Transform parentT = b.Parent >= 0 ? boneT[b.Parent] : _rigGo.transform;
                go.transform.SetParent(parentT, false);
                go.transform.localPosition = b.LocalPos;
                go.transform.localRotation = b.LocalRot;
                go.transform.localScale = b.LocalScale;
                boneT[i] = go.transform;
            }

            // invisible first-person eye marker on the neck bone: at rest it sits at
            // (0, EyeHeight, EyeForward) in rig space; pose animations move it with the body,
            // and BindRigToCamera keeps it exactly on the camera every frame
            _eyeT = null;
            int neckIdx;
            ComputeEyeConfig(nm, out _eyeHeight, out _eyeForward, out _camDrop);
            if (_data.BoneIndex.TryGetValue("首", out neckIdx))
            {
                var eyeGo = new GameObject("EllenEye");
                eyeGo.layer = _rigGo.layer;
                eyeGo.transform.SetParent(boneT[neckIdx], false);
                eyeGo.transform.localPosition = _data.Bones[neckIdx].Bindpose.MultiplyPoint3x4(new Vector3(0f, _eyeHeight, _eyeForward));
                eyeGo.transform.localRotation = Quaternion.identity;
                eyeGo.transform.localScale = Vector3.one;
                _eyeT = eyeGo.transform;
                Plugin.Log.LogInfo("Ellen body: eye point (0, " + _eyeHeight.ToString("F3") + ", " + _eyeForward.ToString("F3") + ") in rig space"
                    + " cameraDrop=" + _camDrop.ToString("F3")
                    + (nm != null && nm.cc != null ? " (camera defaultPos.y=" + nm.cc.originalPos.y.ToString("F3") + ")" : ""));
            }
            else
            {
                Plugin.Log.LogError("Ellen body: neck bone '首' missing; camera-to-body binding disabled.");
            }

            var meshGo = new GameObject("EllenBodyMesh");
            meshGo.layer = _rigGo.layer;
            meshGo.transform.SetParent(_rigGo.transform, false);
            _smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            _smr.sharedMesh = _data.Mesh;
            _smr.bones = boneT;
            _smr.rootBone = boneT[0];
            _smr.sharedMaterials = _data.Materials;
            _smr.localBounds = new Bounds(new Vector3(0f, 0.6f, -0.3f), new Vector3(2.6f, 2.8f, 3.6f));
            _smr.updateWhenOffscreen = false;
            _smr.shadowCastingMode = ShadowCastingMode.Off;
            _smr.receiveShadows = false;
            _smr.lightProbeUsage = LightProbeUsage.Off;
            _smr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _smr.allowOcclusionWhenDynamic = false;
            _smr.quality = SkinQuality.Bone4;
            _smr.enabled = true;

            _anim.Clear();
            _hips = AddAnim(boneT, "腰");
            _upper = AddAnim(boneT, "上半身");
            _upper1 = AddAnim(boneT, "上半身1");
            _upper2 = AddAnim(boneT, "上半身2");
            _neck = AddAnim(boneT, "首");
            _thighL = AddAnim(boneT, "足D.L");
            _thighR = AddAnim(boneT, "足D.R");
            _kneeL = AddAnim(boneT, "ひざD.L");
            _kneeR = AddAnim(boneT, "ひざD.R");
            _ankleL = AddAnim(boneT, "足首D.L");
            _ankleR = AddAnim(boneT, "足首D.R");
            _armL = AddAnim(boneT, "腕.L");
            _armR = AddAnim(boneT, "腕.R");
            _elbowL = AddAnim(boneT, "ひじ.L");
            _elbowR = AddAnim(boneT, "ひじ.R");
            _wristL = AddAnim(boneT, "手首.L");
            _wristR = AddAnim(boneT, "手首.R");
            _clavL = AddAnim(boneT, "肩.L");

            SetupArmIk(boneT);
            SetupLeftArmIk(boneT);
            SetupFingers(boneT);
            ResetAnimState();
            _nextArmScan = 0f;
            Plugin.Log.LogInfo("Ellen body attached under '" + GetPath(pt) + "': verts=" + _data.VertexCount
                + " tris=" + _data.TriangleCount + " bones=" + nb + " animated=" + _anim.Count
                + " submeshes=" + _data.Materials.Length + " eyeMarker=" + (_eyeT != null ? "yes" : "NO")
                + " eyeRest=" + (_eyeT != null ? _eyeT.position.ToString("F3") : "-")
                + " mats=[" + string.Join(",", _data.SubmeshKeys) + "]");
            if (_anim.Count != 18)
            {
                Plugin.Log.LogWarning("Ellen body: expected 18 animated bones, bound " + _anim.Count
                    + " (missing bone names in asset?).");
            }
        }

        private static AnimBone AddAnim(Transform[] boneT, string name)
        {
            int idx;
            if (!_data.BoneIndex.TryGetValue(name, out idx))
            {
                Plugin.Log.LogWarning("Ellen body: animated bone '" + name + "' not found in skeleton.");
                return new AnimBone { Name = name, T = null };
            }
            BoneDef b = _data.Bones[idx];
            var ab = new AnimBone();
            ab.Name = name;
            ab.T = boneT[idx];
            ab.RestRot = b.LocalRot;
            ab.RestPos = b.LocalPos;
            ab.InvParent = b.InvParentRestRot;
            ab.Reset();
            _anim.Add(ab);
            return ab;
        }

        private static Quaternion RestWorldRot(int i, Quaternion[] rot, bool[] done)
        {
            if (done[i]) return rot[i];
            BoneDef b = _data.Bones[i];
            Quaternion r = b.LocalRot;
            if (b.Parent >= 0) r = RestWorldRot(b.Parent, rot, done) * r;
            rot[i] = Quaternion.Normalize(r);
            done[i] = true;
            return rot[i];
        }

        private static Vector3 RestWorldPos(int i, Quaternion[] rot, Vector3[] pos, bool[] done)
        {
            if (done[i]) return pos[i];
            BoneDef b = _data.Bones[i];
            Vector3 p = b.LocalPos;
            if (b.Parent >= 0) p = RestWorldPos(b.Parent, rot, pos, done) + rot[b.Parent] * p;
            pos[i] = p;
            done[i] = true;
            return p;
        }

        private static void SetupArmIk(Transform[] boneT)
        {
            _ikReady = false;
            _shoulderR = null;
            int iSho, iArm, iElb, iWri;
            if (!_data.BoneIndex.TryGetValue("肩C.R", out iSho)
                || !_data.BoneIndex.TryGetValue("腕.R", out iArm)
                || !_data.BoneIndex.TryGetValue("ひじ.R", out iElb)
                || !_data.BoneIndex.TryGetValue("手首.R", out iWri))
            {
                Plugin.Log.LogWarning("Ellen body: right-arm IK bones missing (肩C.R/腕.R/ひじ.R/手首.R); IK disabled.");
                return;
            }
            // rest world rotations/positions from the skeleton hierarchy (matches offline pose_lib WR/WR_ROT);
            // the twist bones between 腕/ひじ/手首 have ~180 deg rest rotations, so each bone's delta must
            // be conjugated with the rest world rotation of its actual parent bone (肩C / 腕捩 / 手捩)
            int nb = _data.Bones.Length;
            var rw = new Quaternion[nb];
            var rdone = new bool[nb];
            var pw = new Vector3[nb];
            var pdone = new bool[nb];
            _restRotSho = RestWorldRot(iSho, rw, rdone);
            _restRotWri = RestWorldRot(iWri, rw, rdone);
            _restParentArm = _data.Bones[iArm].Parent >= 0 ? RestWorldRot(_data.Bones[iArm].Parent, rw, rdone) : Quaternion.identity;
            _restParentElb = _data.Bones[iElb].Parent >= 0 ? RestWorldRot(_data.Bones[iElb].Parent, rw, rdone) : Quaternion.identity;
            _restParentWri = _data.Bones[iWri].Parent >= 0 ? RestWorldRot(_data.Bones[iWri].Parent, rw, rdone) : Quaternion.identity;
            Vector3 pSho = RestWorldPos(iSho, rw, pw, pdone), pArm = RestWorldPos(iArm, rw, pw, pdone);
            Vector3 pElb = RestWorldPos(iElb, rw, pw, pdone), pWri = RestWorldPos(iWri, rw, pw, pdone);
            Vector3 d1 = pElb - pArm, d2 = pWri - pElb;
            _restLenArm = d1.magnitude;
            _restLenFore = d2.magnitude;
            if (_restLenArm < 1e-4f || _restLenFore < 1e-4f)
            {
                Plugin.Log.LogWarning("Ellen body: right-arm IK rest lengths invalid; IK disabled.");
                return;
            }
            _restDirArm = d1 / _restLenArm;
            _restDirFore = d2 / _restLenFore;
            _shoulderR = boneT[iSho];
            _ikReady = true;
            // sanity: hierarchy rest rotations vs bindpose-inverse rotations
            float shoErr = Quaternion.Angle(_restRotSho, Quaternion.Normalize(_data.Bones[iSho].Bindpose.inverse.rotation));
            float wriErr = Quaternion.Angle(_restRotWri, Quaternion.Normalize(_data.Bones[iWri].Bindpose.inverse.rotation));
            Plugin.Log.LogInfo("Ellen body: right-arm IK ready: L1=" + _restLenArm.ToString("F4") + " L2=" + _restLenFore.ToString("F4")
                + " reach=" + (_restLenArm + _restLenFore).ToString("F4")
                + " restArmDir=" + _restDirArm.ToString("F3") + " restForeDir=" + _restDirFore.ToString("F3")
                + " shoPos=" + pSho.ToString("F3") + " armPos=" + pArm.ToString("F3") + " elbPos=" + pElb.ToString("F3") + " wriPos=" + pWri.ToString("F3")
                + " shoRot=" + _restRotSho.eulerAngles.ToString("F1") + " pArmRot=" + _restParentArm.eulerAngles.ToString("F1")
                + " pElbRot=" + _restParentElb.eulerAngles.ToString("F1") + " pWriRot=" + _restParentWri.eulerAngles.ToString("F1")
                + " wriRot=" + _restRotWri.eulerAngles.ToString("F1") + " bindRotErr=" + shoErr.ToString("F2") + "/" + wriErr.ToString("F2"));
        }

        private static void SetupLeftArmIk(Transform[] boneT)
        {
            _ikReadyL = false;
            _shoulderL = null;
            int iSho, iArm, iElb, iWri;
            if (!_data.BoneIndex.TryGetValue("肩C.L", out iSho)
                || !_data.BoneIndex.TryGetValue("腕.L", out iArm)
                || !_data.BoneIndex.TryGetValue("ひじ.L", out iElb)
                || !_data.BoneIndex.TryGetValue("手首.L", out iWri))
            {
                Plugin.Log.LogWarning("Ellen body: left-arm IK bones missing (肩C.L/腕.L/ひじ.L/手首.L); left IK disabled.");
                return;
            }
            // same rest data layout as the right arm: rest world rotations/positions from the
            // skeleton hierarchy, deltas conjugated with the rest world rotation of each bone's
            // actual parent (肩C.L / 腕捩.L / 手捩.L)
            int nb = _data.Bones.Length;
            var rw = new Quaternion[nb];
            var rdone = new bool[nb];
            var pw = new Vector3[nb];
            var pdone = new bool[nb];
            _restRotShoL = RestWorldRot(iSho, rw, rdone);
            _restRotWriL = RestWorldRot(iWri, rw, rdone);
            _restParentArmL = _data.Bones[iArm].Parent >= 0 ? RestWorldRot(_data.Bones[iArm].Parent, rw, rdone) : Quaternion.identity;
            _restParentElbL = _data.Bones[iElb].Parent >= 0 ? RestWorldRot(_data.Bones[iElb].Parent, rw, rdone) : Quaternion.identity;
            _restParentWriL = _data.Bones[iWri].Parent >= 0 ? RestWorldRot(_data.Bones[iWri].Parent, rw, rdone) : Quaternion.identity;
            Vector3 pSho = RestWorldPos(iSho, rw, pw, pdone), pArm = RestWorldPos(iArm, rw, pw, pdone);
            Vector3 pElb = RestWorldPos(iElb, rw, pw, pdone), pWri = RestWorldPos(iWri, rw, pw, pdone);
            Vector3 d1 = pElb - pArm, d2 = pWri - pElb;
            _restLenArmL = d1.magnitude;
            _restLenForeL = d2.magnitude;
            if (_restLenArmL < 1e-4f || _restLenForeL < 1e-4f)
            {
                Plugin.Log.LogWarning("Ellen body: left-arm IK rest lengths invalid; left IK disabled.");
                return;
            }
            _restDirArmL = d1 / _restLenArmL;
            _restDirForeL = d2 / _restLenForeL;
            _shoulderL = boneT[iSho];
            _ikReadyL = true;
            float shoErr = Quaternion.Angle(_restRotShoL, Quaternion.Normalize(_data.Bones[iSho].Bindpose.inverse.rotation));
            float wriErr = Quaternion.Angle(_restRotWriL, Quaternion.Normalize(_data.Bones[iWri].Bindpose.inverse.rotation));
            Plugin.Log.LogInfo("Ellen body: left-arm IK ready: L1=" + _restLenArmL.ToString("F4") + " L2=" + _restLenForeL.ToString("F4")
                + " reach=" + (_restLenArmL + _restLenForeL).ToString("F4")
                + " restArmDir=" + _restDirArmL.ToString("F3") + " restForeDir=" + _restDirForeL.ToString("F3")
                + " armPos=" + pArm.ToString("F3") + " elbPos=" + pElb.ToString("F3") + " wriPos=" + pWri.ToString("F3")
                + " shoRot=" + _restRotShoL.eulerAngles.ToString("F1") + " wriRot=" + _restRotWriL.eulerAngles.ToString("F1")
                + " bindRotErr=" + shoErr.ToString("F2") + "/" + wriErr.ToString("F2"));
        }

        private static void SetupFingers(Transform[] boneT)
        {
            _fingerCurls.Clear();
            _fingerCurlsL.Clear();
            // curl the four fingers around the grip (negative local X bends into the palm, verified offline)
            AddFinger(boneT, "人指１.R", -50f); AddFinger(boneT, "人指２.R", -75f); AddFinger(boneT, "人指３.R", -40f);
            AddFinger(boneT, "中指１.R", -50f); AddFinger(boneT, "中指２.R", -75f); AddFinger(boneT, "中指３.R", -40f);
            AddFinger(boneT, "薬指１.R", -50f); AddFinger(boneT, "薬指２.R", -75f); AddFinger(boneT, "薬指３.R", -40f);
            AddFinger(boneT, "小指１.R", -50f); AddFinger(boneT, "小指２.R", -75f); AddFinger(boneT, "小指３.R", -40f);
            // thumb wraps over the grip from the side (+X moves the tip toward the palm)
            AddFinger(boneT, "親指１.R", 40f);
            // left (support) hand: positive local X curls into the palm; thumb is negative.
            // Degrees are per weapon (WeaponMount.LeftCurl*) and blended with the two-hand weight.
            AddFingerL(boneT, "人指１.L", 0); AddFingerL(boneT, "人指２.L", 1); AddFingerL(boneT, "人指３.L", 2);
            AddFingerL(boneT, "中指１.L", 0); AddFingerL(boneT, "中指２.L", 1); AddFingerL(boneT, "中指３.L", 2);
            AddFingerL(boneT, "薬指１.L", 0); AddFingerL(boneT, "薬指２.L", 1); AddFingerL(boneT, "薬指３.L", 2);
            AddFingerL(boneT, "小指１.L", 0); AddFingerL(boneT, "小指２.L", 1); AddFingerL(boneT, "小指３.L", 2);
            AddFingerL(boneT, "親指１.L", 3);
            Plugin.Log.LogInfo("Ellen body: finger curl bones bound=" + _fingerCurls.Count + "/13 right, " + _fingerCurlsL.Count + "/13 left");
        }

        private static void AddFinger(Transform[] boneT, string name, float deg)
        {
            int idx;
            if (!_data.BoneIndex.TryGetValue(name, out idx)) return;
            _fingerCurls.Add(new FingerCurl { T = boneT[idx], RestLocal = _data.Bones[idx].LocalRot, Deg = deg });
        }

        private static void AddFingerL(Transform[] boneT, string name, int slot)
        {
            int idx;
            if (!_data.BoneIndex.TryGetValue(name, out idx)) return;
            _fingerCurlsL.Add(new FingerCurl { T = boneT[idx], RestLocal = _data.Bones[idx].LocalRot, Deg = 0f, Slot = slot });
        }

        private static Material FindBaseMaterial(Transform player)
        {
            Material armMat = null;
            Material any = null;
            Renderer[] renderers = player.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int j = 0; j < mats.Length; j++)
                {
                    Material m = mats[j];
                    if (m == null || m.shader == null) continue;
                    if (m.shader.name != "ULTRAKILL/Master") continue;
                    if (any == null) any = m;
                    var smr = r as SkinnedMeshRenderer;
                    if (armMat == null && smr != null && IsVanillaArm(smr)) armMat = m;
                }
            }
            if (armMat != null) return armMat;
            if (any != null) return any;
            Shader sh = Shader.Find("ULTRAKILL/Master");
            if (sh != null)
            {
                Plugin.Log.LogWarning("Ellen body: no existing ULTRAKILL/Master material under Player, using Shader.Find fallback.");
                return new Material(sh);
            }
            return null;
        }

        private static bool IsVanillaArm(SkinnedMeshRenderer r)
        {
            Mesh m = r.sharedMesh;
            if (m == null) return false;
            string n = m.name;
            int v = m.vertexCount;
            if (n == "RightArm" && (v == 1906 || v == 1880)) return true;
            if (n == "arm_lp" && v == 1066) return true;
            if (n == "Arm" && v == 2507) return true;
            return false;
        }

        private static void HideVanillaArms(Transform player)
        {
            // keep already hidden renderers disabled even if the game re-enables them
            for (int i = _hiddenArms.Count - 1; i >= 0; i--)
            {
                SkinnedMeshRenderer r = _hiddenArms[i];
                if (r == null)
                {
                    _hiddenArms.RemoveAt(i);
                    continue;
                }
                if (r.enabled) r.enabled = false;
            }

            float now = Time.unscaledTime;
            if (now < _nextArmScan) return;
            _nextArmScan = now + 0.2f;

            SkinnedMeshRenderer[] all = player.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                SkinnedMeshRenderer r = all[i];
                if (r == null || r == _smr) continue;
                if (!IsVanillaArm(r)) continue;
                if (r.enabled) r.enabled = false;
                if (!_hiddenArms.Contains(r))
                {
                    _hiddenArms.Add(r);
                    if (_loggedHidden.Add(r.GetInstanceID()))
                    {
                        Plugin.Log.LogInfo("Hid vanilla FP arm renderer: " + GetPath(r.transform)
                            + " mesh=" + r.sharedMesh.name + " verts=" + r.sharedMesh.vertexCount);
                    }
                }
            }
        }

        private static void RestoreArms()
        {
            for (int i = 0; i < _hiddenArms.Count; i++)
            {
                SkinnedMeshRenderer r = _hiddenArms[i];
                if (r != null) r.enabled = true;
            }
            _hiddenArms.Clear();
            _loggedHidden.Clear();
        }

        private static void UpdatePose(NewMovement nm)
        {
            Rigidbody rb = nm.rb;
            Vector3 vel = rb != null ? rb.velocity : Vector3.zero;
            float hSpeed = Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z);
            bool grounded = nm.gc != null ? nm.gc.onGround : (nm.standing && !nm.falling && !nm.jumping);
            bool sliding = nm.sliding;
            bool air = nm.activated && !grounded && !sliding;
            bool dashing = nm.boost;
            bool dead = nm.dead;

            float dt = Time.deltaTime;
            if (dt < 0f) dt = 0f;
            if (dt > 0.05f) dt = 0.05f;

            // draw animation: restart whenever the active weapon changes (weapon switch, respawn)
            GameObject cw = null;
            try
            {
                GunControl gcDraw = GunControl.Instance;
                if (gcDraw != null) cw = gcDraw.currentWeapon;
            }
            catch (Exception) { }
            if (!ReferenceEquals(cw, _drawWeapon))
            {
                _drawWeapon = cw;
                _drawTimer = (cw != null && cw.activeInHierarchy && !dead) ? DrawDuration : 0f;
            }
            if (_drawTimer > 0f) _drawTimer = Mathf.Max(0f, _drawTimer - dt);

            // rev 7: two-hand stance weight follows the active weapon (Revolver / unknown = one-handed)
            bool twoHandCur = false;
            if (cw != null)
            {
                WeaponMount wmT;
                if (TryGetWeaponMount(cw.name, out wmT)) twoHandCur = wmT.TwoHand;
            }
            _twoHandWeight = Mathf.MoveTowards(_twoHandWeight, twoHandCur ? 1f : 0f, dt * TwoHandWeightRate);
            _lastTwoHandW = _twoHandWeight;

            float speedNorm = Mathf.Clamp01((hSpeed - 0.25f) / 4.2f);
            float runTarget = (grounded && !sliding) ? speedNorm : 0f;
            _runWeight = Mathf.MoveTowards(_runWeight, runTarget, dt * 5f);
            _slideWeight = Mathf.MoveTowards(_slideWeight, sliding ? 1f : 0f, dt * 8f);
            _dashWeight = Mathf.MoveTowards(_dashWeight, dashing ? 1f : 0f, dt * 10f);
            _airWeight = Mathf.MoveTowards(_airWeight, air ? 1f : 0f, dt * 7f);
            bool up = air && vel.y > 0.8f;
            bool down = air && vel.y <= 0.8f;
            _upWeight = Mathf.MoveTowards(_upWeight, up ? 1f : 0f, dt * 8f);
            _downWeight = Mathf.MoveTowards(_downWeight, down ? 1f : 0f, dt * 8f);

            if (grounded && !_wasGrounded)
            {
                float impact = -_prevVy;
                if (impact > 2.5f)
                {
                    _landTimer = 0.24f;
                    _landStrength = Mathf.Clamp01((impact - 2f) / 16f);
                }
            }
            _wasGrounded = grounded;
            _prevVy = vel.y;
            if (_landTimer > 0f) _landTimer = Mathf.Max(0f, _landTimer - dt);
            float lp = _landTimer / 0.24f;
            float landPulse = lp * lp * (3f - 2f * lp) * _landStrength;

            if (grounded && _runWeight > 0.03f)
            {
                float freq = Mathf.Clamp(1.1f + hSpeed * 0.26f, 1.5f, 4.6f);
                _runPhase += dt * 2f * Mathf.PI * freq;
                if (_runPhase > 2f * Mathf.PI) _runPhase -= 2f * Mathf.PI;
            }
            _idleT += dt;

            float s = Mathf.Sin(_runPhase);
            float c = Mathf.Cos(_runPhase);
            float runW = _runWeight * (1f - _airWeight) * (1f - _slideWeight);
            float upW = _upWeight;
            float downW = _downWeight;
            float slideW = _slideWeight;
            float dashW = _dashWeight;
            float busy = Mathf.Clamp01(runW + upW + downW + slideW + dashW);
            float idleW = 1f - busy;
            float breath = Mathf.Sin(_idleT * 1.7f);
            float breathSway = Mathf.Sin(_idleT * 1.7f + 0.5f);

            for (int i = 0; i < _anim.Count; i++) _anim[i].Reset();

            // ---- legs ----
            float thighL = 0f, thighR = 0f, kneeL = 6f, kneeR = 6f;
            thighL += -28f * s * runW;
            thighR += 28f * s * runW;
            kneeL += 38f * Mathf.Max(0f, c) * runW;
            kneeR += 38f * Mathf.Max(0f, -c) * runW;

            thighL += -28f * upW; kneeL += 45f * upW;
            thighR += 16f * upW; kneeR += 22f * upW;
            thighL += -12f * downW; kneeL += 30f * downW;
            thighR += -18f * downW; kneeR += 38f * downW;

            thighL += -72f * slideW; kneeL += 92f * slideW;
            thighR += -72f * slideW; kneeR += 92f * slideW;

            thighL += -20f * landPulse; thighR += -20f * landPulse;
            kneeL += 40f * landPulse; kneeR += 40f * landPulse;

            float ankleL = -(thighL + (kneeL - 6f)) * 0.55f;
            float ankleR = -(thighR + (kneeR - 6f)) * 0.55f;

            if (_thighL != null) _thighL.RotX(thighL);
            if (_thighR != null) _thighR.RotX(thighR);
            if (_kneeL != null) _kneeL.RotX(kneeL);
            if (_kneeR != null) _kneeR.RotX(kneeR);
            if (_ankleL != null) _ankleL.RotX(ankleL);
            if (_ankleR != null) _ankleR.RotX(ankleR);

            // ---- torso / neck ----
            float torsoX = 3f * runW + 1.5f * Mathf.Sin(2f * _runPhase) * runW
                + 4f * upW + 8f * downW + 10f * landPulse - 14f * slideW + 18f * dashW;
            float torsoY = -5f * s * runW;
            float chestX = 1.2f * breath * idleW + 0.8f * Mathf.Sin(2f * _runPhase) * runW
                + 8f * slideW + 8f * dashW;
            float neckX = -(torsoX + chestX) * 0.35f;
            if (_upper != null) { _upper.RotX(torsoX); _upper.RotY(torsoY); }
            if (_upper2 != null)
            {
                _upper2.RotX(chestX);
                // rev 8: modest centered bladed stance for two-handed weapons; extra chest pitch
                // keeps the shoulders in reach during run/dash/land/jump; chest assist fades to
                // SlideKeepTwo while sliding (the clavicle protraction always stays), matching
                // the offline rev 8 model.
                float twoW = _twoHandWeight;
                if (twoW > 1e-4f)
                {
                    float chestKeep = 1f - (1f - SlideKeepTwo) * slideW;
                    float chestPitch = ChestPitchTwo * chestKeep
                        + RunChestPitchTwo * runW + DashChestPitchTwo * dashW
                        + LandChestPitchTwo * landPulse + UpChestPitchTwo * upW + DownChestPitchTwo * downW;
                    _upper2.RotX(chestPitch * twoW);
                    _upper2.RotY(ChestYawTwo * chestKeep * twoW);
                }
            }
            float chestKeepW = _twoHandWeight * (1f - (1f - SlideKeepTwo) * slideW);
            if (_clavL != null && _twoHandWeight > 1e-4f) _clavL.RotY(ClavYawTwo * _twoHandWeight);
            if (_neck != null)
            {
                _neck.RotX(neckX);
                // rev 8: counter-yaw the neck against the chest yaw so the head stays centered
                if (chestKeepW > 1e-4f) _neck.RotY(NeckYawTwo * chestKeepW);
            }

            // ---- pelvis ----
            float pelvisY = -0.30f * slideW - 0.055f * landPulse + 0.004f * breath * idleW;
            float pelvisZ = -0.03f * slideW;
            if (_hips != null)
            {
                _hips.Translate(new Vector3(0f, pelvisY, pelvisZ));
                _hips.RotX(4f * dashW - 8f * slideW);
            }

            // ---- arms ----
            // left arm keeps the procedural swing when one-handed (Revolver); for two-handed
            // weapons these rotations are blended out by the left-arm IK in CameraPostTick. The
            // right arm is driven by analytic IK in CameraPostTick (weapon at camera-relative point)
            float armDownL = 45f + 1.5f * breathSway * idleW - 15f * upW - 10f * downW - 5f * slideW;
            float armSwingL = 24f * s * runW + 12f * upW + 20f * downW + 25f * slideW + 30f * dashW + 14f * landPulse;
            if (_armL != null) { _armL.RotZ(armDownL); _armL.RotX(armSwingL); }
            float elbowL = -12f - (10f + 14f * Mathf.Max(0f, -s)) * runW - 25f * upW - 15f * downW
                - 25f * slideW - 20f * dashW - 10f * landPulse;
            if (_elbowL != null) _elbowL.RotX(elbowL);
            if (_wristL != null) _wristL.RotX(-6f * runW - 8f * slideW);

            for (int i = 0; i < _anim.Count; i++) _anim[i].Apply();

            bool show = !dead;
            if (show != _prevSmrEnabled)
            {
                _prevSmrEnabled = show;
                Plugin.Log.LogInfo("Ellen body renderer " + (show ? "shown" : "hidden (player dead)") + ".");
            }
            if (dead != _prevDead)
            {
                _prevDead = dead;
                if (dead) Plugin.Log.LogInfo("Player died: Ellen body hidden until respawn.");
            }
            if (_smr.enabled != show) _smr.enabled = show;
        }

        /// <summary>
        /// Moves the rig so the invisible eye marker coincides with the camera. The marker is a
        /// child of the animated neck bone, so breathing/pose motion is carried into the view
        /// (the camera feels attached to the body). Called from the CameraController.Update
        /// postfix, i.e. after the game has placed the camera for this frame. Only the rig origin
        /// moves: yaw still follows the Player root and the camera keeps full free pitch/roll.
        /// </summary>
        private static void BindRigToCamera(NewMovement nm)
        {
            if (_eyeT == null || _rigGo == null || _player == null) return;
            Camera cam = nm.cc != null ? nm.cc.cam : Camera.main;
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            Vector3 delta = camPos - _eyeT.position;
            if (delta.y < -MaxFollowDown) { delta.y = -MaxFollowDown; _clampHits++; }
            else if (delta.y > MaxFollowUp) { delta.y = MaxFollowUp; _clampHits++; }
            Vector2 h = new Vector2(delta.x, delta.z);
            float hm = h.magnitude;
            if (hm > MaxFollowHorizontal)
            {
                h *= MaxFollowHorizontal / hm;
                delta.x = h.x;
                delta.z = h.y;
                _clampHits++;
            }
            if (delta.sqrMagnitude < 1e-10f) return;
            // rig is a direct child of the player root with identity local rotation, so adding
            // the parent-space delta moves the eye marker by exactly 'delta' (world)
            Vector3 lp = _rigGo.transform.localPosition;
            lp += _player.InverseTransformVector(delta);
            _rigGo.transform.localPosition = lp;
        }

        // ================= revision 3: camera lowering, IK, weapon mount =================

        /// <summary>Harmony prefix on CameraController.Update: strips last frame's lowering offset
        /// only if the camera still holds exactly the value we wrote, so the game's own MoveTowards
        /// camera logic never accumulates our offset.</summary>
        public static void CameraPreTick()
        {
            try
            {
                if (!_camOffsetApplied) return;
                if (_camT == null) { _camOffsetApplied = false; return; }
                Vector3 lp = _camT.localPosition;
                if ((lp - _camLastFinal).sqrMagnitude < 1e-8f)
                {
                    _camT.localPosition = _camLastGame;
                }
            }
            catch (Exception e)
            {
                if (_lastError == null || _lastError.Message != e.Message)
                {
                    _lastError = e;
                    Plugin.Log.LogError("EllenBody.CameraPreTick failed: " + e);
                }
            }
        }

        /// <summary>Harmony postfix on CameraController.Update: camera-dependent work that must run
        /// after the game placed the camera for this frame (lowering, rig binding, arm IK, mount).</summary>
        public static void CameraPostTick()
        {
            try
            {
                bool enabled = Plugin.ModelEnabled != null && Plugin.ModelEnabled.Value;
                NewMovement nm = null;
                try { nm = NewMovement.Instance; } catch (Exception) { }
                if (!enabled || nm == null || !nm.activated || _rigGo == null || _smr == null || _player != nm.transform)
                {
                    RestoreCamera();
                    RestoreGuns();
                    return;
                }
                Camera cam = nm.cc != null ? nm.cc.cam : Camera.main;
                if (cam == null)
                {
                    RestoreCamera();
                    RestoreGuns();
                    return;
                }
                ApplyCameraOffset(cam);
                BindRigToCamera(nm);
                UpdateRightArmIk(nm, cam);
                UpdateWeaponMount(nm);
                UpdateLeftArmIk(nm, cam);
                // post-frame diagnostics (values as they are left for rendering this frame)
                _diagCamName = cam.name + (ReferenceEquals(cam, Camera.main) ? "[main]" : "[other]");
                _diagCamWorldY = cam.transform.position.y;
                _diagEyeDelta = _eyeT != null ? Vector3.Distance(cam.transform.position, _eyeT.position) : -1f;
                _diagCamNear = cam.nearClipPlane;
            }
            catch (Exception e)
            {
                if (_lastError == null || _lastError.Message != e.Message)
                {
                    _lastError = e;
                    Plugin.Log.LogError("EllenBody.CameraPostTick failed: " + e);
                }
            }
        }

        private static void ApplyCameraOffset(Camera cam)
        {
            Transform ct = cam.transform;
            if (ct != _camT)
            {
                RestoreCamera();
                _camT = ct;
            }
            Vector3 gameLp = ct.localPosition;
            Vector3 offset = new Vector3(0f, -_camDrop, 0f); // camera parent is Player root (yaw only)
            Vector3 finalLp = gameLp + offset;
            ct.localPosition = finalLp;
            _camLastGame = gameLp;
            _camLastFinal = finalLp;
            _camOffsetApplied = true;
            _diagCamGameY = gameLp.y;
            _diagCamFinalY = finalLp.y;
        }

        private static void RestoreCamera()
        {
            if (_camOffsetApplied && _camT != null)
            {
                Vector3 lp = _camT.localPosition;
                if ((lp - _camLastFinal).sqrMagnitude < 1e-6f) _camT.localPosition = _camLastGame;
            }
            _camOffsetApplied = false;
            _camT = null;
        }

        private static float NormalizeAngle(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a < -180f) a += 360f;
            return a;
        }

        private static void UpdateRightArmIk(NewMovement nm, Camera cam)
        {
            _curHasWM = false;
            if (!_ikReady || _rigGo == null || _eyeT == null || _shoulderR == null
                || _armR == null || _armR.T == null || _elbowR == null || _elbowR.T == null
                || _wristR == null || _wristR.T == null) return;

            Transform rig = _rigGo.transform;
            Vector3 le = cam.transform.localEulerAngles;
            float camPitch = NormalizeAngle(le.x);
            float camRoll = NormalizeAngle(le.z);
            float aimPitch = Mathf.Clamp(camPitch, -MaxAimUp, MaxAimDown);
            Quaternion rAim = Quaternion.Euler(aimPitch, 0f, camRoll);

            Quaternion invRig = Quaternion.Inverse(rig.rotation);
            Vector3 eyeRig = rig.InverseTransformPoint(_eyeT.position);
            float drawW = 0f;
            if (_drawTimer > 0f && DrawDuration > 1e-4f)
            {
                float p = 1f - Mathf.Clamp01(_drawTimer / DrawDuration);
                float e = 1f - p;
                drawW = e * e * (3f - 2f * e);
            }
            _lastDrawW = drawW;
            float dashW = Mathf.Clamp01(_dashWeight);
            // rev 6: the hand tilts with the active weapon's grip slant (RDesT = rx(tilt) * RDes)
            WeaponMount wm;
            if (!TryGetWeaponMount(CurrentWeaponName(), out wm)) wm = DefaultMount;
            _lastMountTilt = wm.Slant;
            // rev 8: two-handed weapons use an explicit per-weapon hold point in aim space and
            // still skip the dash pull; the whole right-hand + gun + support assembly yaws
            // inward about the grip point by wm.TwoYaw (zero for Revolver / unknown weapons, so
            // the one-handed rev 6 path is unchanged).
            float holdK = wm.TwoHand ? wm.HoldScale : 1f;
            _lastHoldK = holdK;
            Vector3 baseHand = wm.TwoHand ? wm.HoldPoint : HandCam * holdK;
            Vector3 handCam = baseHand
                + DashHandOffset * (dashW * (wm.TwoHand ? 0f : 1f))
                + DrawHandOffset * drawW;
            Vector3 gripDes = eyeRig + rAim * handCam;
            Quaternion rDraw = drawW > 1e-4f ? Quaternion.Euler(DrawPitchDeg * drawW, 0f, 0f) : Quaternion.identity;
            Quaternion rDesT = Quaternion.Euler(wm.Slant, 0f, 0f) * RDes;
            Quaternion rYaw = Quaternion.Euler(0f, wm.TwoYaw, 0f);
            Quaternion rWDes = rAim * rDraw * rYaw * rDesT;
            Vector3 wristTarget = gripDes - rWDes * GripLocal;
            // frame shared with the left-arm IK (the support anchor is relative to the right pocket)
            _curHasWM = true;
            _curTwoHand = wm.TwoHand;
            _curWM = wm;
            _curRAim = rAim;
            _curRDraw = rDraw;
            _curRYaw = rYaw;
            _curPocketRig = gripDes + rWDes * (CavityLocal - GripLocal);
            if (wm.TwoHand)
            {
                _leftWM = wm;
                _leftRAim = rAim;
                _leftRDraw = rDraw;
                _leftRYaw = rYaw;
                _leftPocketRig = _curPocketRig;
            }
            Vector3 S = rig.InverseTransformPoint(_armR.T.position);
            Quaternion rShoCur = invRig * _shoulderR.rotation;
            Quaternion dP = rShoCur * Quaternion.Inverse(_restRotSho);

            Vector3 v = wristTarget - S;
            float d = v.magnitude;
            _lastReach = d;
            if (d < 1e-5f) return;
            Vector3 dirv = v / d;
            float reach = _restLenArm + _restLenFore;
            float dc = d;
            if (d > reach - 1e-4f) { dc = reach - 1e-4f; _ikClampHits++; }
            float a = (_restLenArm * _restLenArm - _restLenFore * _restLenFore + dc * dc) / (2f * dc);
            float h2 = _restLenArm * _restLenArm - a * a;
            float h = h2 > 0f ? Mathf.Sqrt(h2) : 0f;
            Vector3 pole = PoleRig - Vector3.Dot(PoleRig, dirv) * dirv;
            float pn = pole.magnitude;
            if (pn < 1e-5f) { pole = Vector3.Cross(dirv, Vector3.right); pn = pole.magnitude; }
            if (pn < 1e-5f) { pole = Vector3.Cross(dirv, Vector3.up); pn = pole.magnitude; }
            Vector3 perp = pn > 1e-5f ? pole / pn : Vector3.zero;
            Vector3 E = S + a * dirv + h * perp;
            Vector3 wristClamped = S + dc * dirv;
            Vector3 dirU = (E - S) / _restLenArm;
            Vector3 dirF = (wristClamped - E) / _restLenFore;

            Quaternion dU = Quaternion.FromToRotation(_restDirArm, Quaternion.Inverse(dP) * dirU);
            Quaternion dE = Quaternion.FromToRotation(_restDirFore, Quaternion.Inverse(dU) * (Quaternion.Inverse(dP) * dirF));
            Quaternion dW = Quaternion.Inverse(dP * dU * dE) * rWDes * Quaternion.Inverse(_restRotWri);

            // each delta is conjugated with the rest world rotation of the bone's ACTUAL parent
            // (腕.R <- 肩C.R, ひじ.R <- 腕捩.R, 手首.R <- 手捩.R)
            _armR.T.localRotation = (Quaternion.Inverse(_restParentArm) * dU * _restParentArm) * _armR.RestRot;
            _elbowR.T.localRotation = (Quaternion.Inverse(_restParentElb) * dE * _restParentElb) * _elbowR.RestRot;
            _wristR.T.localRotation = (Quaternion.Inverse(_restParentWri) * dW * _restParentWri) * _wristR.RestRot;

            for (int i = 0; i < _fingerCurls.Count; i++)
            {
                FingerCurl fc = _fingerCurls[i];
                if (fc.T != null) fc.T.localRotation = fc.RestLocal * Quaternion.AngleAxis(fc.Deg, Vector3.right);
            }

            Transform wt = _wristR.T;
            Vector3 gripWorldDes = rig.TransformPoint(gripDes);
            Vector3 gripWorld = wt.position + wt.rotation * GripLocal;
            _lastGripErr = Vector3.Distance(gripWorld, gripWorldDes);
            Vector3 wristWorldDes = rig.TransformPoint(wristTarget);
            _lastHandErr = Vector3.Distance(wt.position, wristWorldDes);
        }

        /// <summary>Revision 7: solves the left (support) arm with a second 2-bone analytic IK so
        /// the left fist pocket lands on the active two-handed weapon's support anchor. The support
        /// anchor lives in the weapon frame attached to the right hand, so the left hand follows the
        /// weapon through draw, dash, run and body animations exactly. The result is blended with
        /// the procedural left-arm pose by the two-hand weight (Revolver = weight 0).</summary>
        private static void UpdateLeftArmIk(NewMovement nm, Camera cam)
        {
            float twoW = Mathf.Clamp01(_twoHandWeight);
            WeaponMount lm = _curTwoHand ? _curWM : _leftWM;
            // left fingers: rest when one-handed, per-weapon curls scaled by the two-hand weight
            for (int i = 0; i < _fingerCurlsL.Count; i++)
            {
                FingerCurl fc = _fingerCurlsL[i];
                if (fc.T == null) continue;
                float deg = 0f;
                if (twoW > 1e-4f)
                {
                    switch (fc.Slot)
                    {
                        case 0: deg = lm.LeftCurl1; break;
                        case 1: deg = lm.LeftCurl2; break;
                        case 2: deg = lm.LeftCurl3; break;
                        default: deg = lm.LeftThumb; break;
                    }
                    deg *= twoW;
                }
                fc.T.localRotation = fc.RestLocal * Quaternion.AngleAxis(deg, Vector3.right);
            }
            if (!_ikReadyL || _rigGo == null || _eyeT == null || _shoulderL == null
                || _armL == null || _armL.T == null || _elbowL == null || _elbowL.T == null
                || _wristL == null || _wristL.T == null) return;
            if (twoW <= 1e-4f || !_curHasWM)
            {
                _lastLReach = _lastLGripErr = _lastLHandErr = 0f;
                return;
            }
            Transform rig = _rigGo.transform;
            Quaternion invRig = Quaternion.Inverse(rig.rotation);
            // weapon frame: current frame while two-handed, last two-handed frame while fading out
            Quaternion rAimL = _curTwoHand ? _curRAim : _leftRAim;
            Quaternion rDrawL = _curTwoHand ? _curRDraw : _leftRDraw;
            Quaternion rYawL = _curTwoHand ? _curRYaw : _leftRYaw;
            Vector3 pocketRig = _curTwoHand ? _curPocketRig : _leftPocketRig;
            Quaternion rG = Quaternion.Euler(lm.ExtraPitch, lm.Yaw, lm.Roll);
            Vector3 supportRig = pocketRig + rAimL * (rDrawL * (rYawL * (rG * lm.SupportS + lm.SupportOff)));
            Quaternion rWL = rAimL * rDrawL * rYawL * Quaternion.Euler(0f, 0f, lm.SupportRoll) * LDes;
            Vector3 wristTarget = supportRig - rWL * LCavity;

            Vector3 S = rig.InverseTransformPoint(_armL.T.position);
            Quaternion rShoCur = invRig * _shoulderL.rotation;
            Quaternion dP = rShoCur * Quaternion.Inverse(_restRotShoL);
            Vector3 v = wristTarget - S;
            float d = v.magnitude;
            _lastLReach = d;
            if (d < 1e-5f) return;
            Vector3 dirv = v / d;
            float reach = _restLenArmL + _restLenForeL;
            float dc = d;
            if (d > reach - 1e-4f) { dc = reach - 1e-4f; _lClampHits++; }
            float a = (_restLenArmL * _restLenArmL - _restLenForeL * _restLenForeL + dc * dc) / (2f * dc);
            float h2 = _restLenArmL * _restLenArmL - a * a;
            float h = h2 > 0f ? Mathf.Sqrt(h2) : 0f;
            Vector3 pole = PoleL - Vector3.Dot(PoleL, dirv) * dirv;
            float pn = pole.magnitude;
            if (pn < 1e-5f) { pole = Vector3.Cross(dirv, Vector3.right); pn = pole.magnitude; }
            if (pn < 1e-5f) { pole = Vector3.Cross(dirv, Vector3.up); pn = pole.magnitude; }
            Vector3 perp = pn > 1e-5f ? pole / pn : Vector3.zero;
            Vector3 E = S + a * dirv + h * perp;
            Vector3 wristClamped = S + dc * dirv;
            Vector3 dirU = (E - S) / _restLenArmL;
            Vector3 dirF = (wristClamped - E) / _restLenForeL;

            Quaternion dU = Quaternion.FromToRotation(_restDirArmL, Quaternion.Inverse(dP) * dirU);
            Quaternion dE = Quaternion.FromToRotation(_restDirForeL, Quaternion.Inverse(dU) * (Quaternion.Inverse(dP) * dirF));
            Quaternion dW = Quaternion.Inverse(dP * dU * dE) * rWL * Quaternion.Inverse(_restRotWriL);

            Quaternion armRot = (Quaternion.Inverse(_restParentArmL) * dU * _restParentArmL) * _armL.RestRot;
            Quaternion elbRot = (Quaternion.Inverse(_restParentElbL) * dE * _restParentElbL) * _elbowL.RestRot;
            Quaternion wriRot = (Quaternion.Inverse(_restParentWriL) * dW * _restParentWriL) * _wristL.RestRot;
            if (twoW >= 0.9999f)
            {
                _armL.T.localRotation = armRot;
                _elbowL.T.localRotation = elbRot;
                _wristL.T.localRotation = wriRot;
            }
            else
            {
                // blend from the procedural left-arm pose (applied in UpdatePose) into the IK pose
                _armL.T.localRotation = Quaternion.Slerp(_armL.T.localRotation, armRot, twoW);
                _elbowL.T.localRotation = Quaternion.Slerp(_elbowL.T.localRotation, elbRot, twoW);
                _wristL.T.localRotation = Quaternion.Slerp(_wristL.T.localRotation, wriRot, twoW);
            }

            Transform wl = _wristL.T;
            Vector3 cavWorldDes = rig.TransformPoint(supportRig);
            Vector3 cavWorld = wl.position + wl.rotation * LCavity;
            _lastLGripErr = Vector3.Distance(cavWorld, cavWorldDes);
            _lastLHandErr = Vector3.Distance(wl.position, rig.TransformPoint(wristTarget));
        }

        private static string CurrentWeaponName()
        {
            try
            {
                GunControl gc = GunControl.Instance;
                if (gc != null && gc.currentWeapon != null) return gc.currentWeapon.name;
            }
            catch (Exception) { }
            return null;
        }

        private static bool TryGetWeaponMount(string name, out WeaponMount mount)
        {
            mount = DefaultMount;
            if (string.IsNullOrEmpty(name)) return false;
            if (name.StartsWith("Revolver", StringComparison.OrdinalIgnoreCase))
            {
                mount = RevolverMount; return true;
            }
            if (name.StartsWith("Shotgun", StringComparison.OrdinalIgnoreCase))
            {
                mount = ShotgunMount; return true;
            }
            if (name.StartsWith("Nailgun", StringComparison.OrdinalIgnoreCase))
            {
                mount = NailgunMount; return true;
            }
            if (name.StartsWith("Railcannon", StringComparison.OrdinalIgnoreCase))
            {
                mount = RailcannonMount; return true;
            }
            if (name.StartsWith("Rocket Launcher", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("RocketLauncher", StringComparison.OrdinalIgnoreCase))
            {
                mount = RocketMount; return true;
            }
            return false;
        }

        private static void UpdateWeaponMount(NewMovement nm)
        {
            GunControl gc = null;
            try { gc = GunControl.Instance; } catch (Exception) { }
            if (gc == null) { RestoreGuns(); return; }
            Transform guns = gc.transform;
            if (guns == null) { RestoreGuns(); return; }
            if (!ReferenceEquals(guns, _gunsT))
            {
                RestoreGuns();
                _gunsT = guns;
                _gunsSaved = false;
            }
            GameObject cw = gc.currentWeapon;
            bool alive = nm != null && !nm.dead;
            if (!alive || cw == null || !cw.activeInHierarchy || _wristR == null || _wristR.T == null || _rigGo == null)
            {
                RestoreGuns();
                return;
            }
            WeaponMount wm;
            if (!TryGetWeaponMount(cw.name, out wm))
            {
                RestoreGuns();
                return;
            }
            if (!_gunsSaved)
            {
                // remember the game's own Guns placement (parent + local TRS) so the mount can be
                // removed cleanly (death, model disabled, player/scene change)
                _gunsSavedPos = guns.localPosition;
                _gunsSavedRot = guns.localRotation;
                _gunsSavedScale = guns.localScale;
                _gunsOrigParent = guns.parent;
                _gunsSaved = true;
            }
            Transform wt = _wristR.T;
            // physical attachment: the game's Guns transform becomes a child of the right wrist
            // bone, so the weapon moves with the hand (including draw/dash/body animation) and
            // can never drift relative to the fist
            if (!ReferenceEquals(guns.parent, wt))
            {
                guns.SetParent(wt, false);
            }
            // wrist-local mount transform: gun point G lands at CavityLocal (fist pocket centre),
            // gun orientation relative to the wrist is Inverse(RDesT) * Rg (Rg = aim-space tweak)
            Quaternion rDesT = Quaternion.Euler(wm.Slant, 0f, 0f) * RDes;
            Quaternion rG = Quaternion.Euler(wm.ExtraPitch, wm.Yaw, wm.Roll);
            Quaternion localRot = Quaternion.Inverse(rDesT) * rG;
            Vector3 localScale = new Vector3(wm.Scale, wm.Scale, wm.Scale);
            Vector3 localPos = CavityLocal - localRot * (wm.Grip * wm.Scale);
            guns.localRotation = localRot;
            guns.localScale = localScale;
            guns.localPosition = localPos;
            _mountActive = true;

            Vector3 gripWorld = wt.position + wt.rotation * GripLocal;
            Vector3 cavityWorld = wt.TransformPoint(CavityLocal);
            Vector3 gunGripWorld = guns.TransformPoint(wm.Grip);
            _lastMountGripErr = Vector3.Distance(gunGripWorld, cavityWorld);
            _lastMountRotErr = Quaternion.Angle(guns.rotation, wt.rotation * localRot);
            _lastMountK = wt.lossyScale.x;

            if (Plugin.Verbose != null && Plugin.Verbose.Value)
            {
                float now = Time.unscaledTime;
                if (_lastMountWeapon != cw.name || now >= _nextMountLog)
                {
                    _lastMountWeapon = cw.name;
                    _nextMountLog = now + 2f;
                    Plugin.Log.LogInfo("[Mount] weapon='" + cw.name + "' G=" + wm.Grip.ToString("F3") + " scale=" + wm.Scale.ToString("F3")
                        + " slant=" + wm.Slant.ToString("F1") + " tilt=" + wm.Slant.ToString("F1") + " yaw=" + wm.Yaw.ToString("F1")
                        + " parent='" + (guns.parent != null ? guns.parent.name : "null") + "' k=" + _lastMountK.ToString("F3")
                        + " localPos=" + guns.localPosition.ToString("F4") + " localRot=" + guns.localEulerAngles.ToString("F1")
                        + " localScale=" + guns.localScale.ToString("F3") + " gripWorld=" + gripWorld.ToString("F3")
                        + " cavityWorld=" + cavityWorld.ToString("F3") + " err=" + _lastMountGripErr.ToString("F6")
                        + " rotErr=" + _lastMountRotErr.ToString("F4"));
                }
            }
        }

        private static void RestoreGuns()
        {
            if (_gunsSaved && _gunsT != null)
            {
                try
                {
                    if (!ReferenceEquals(_gunsT.parent, _gunsOrigParent))
                    {
                        // put Guns back under its original parent (null = scene root fallback if
                        // the original parent was destroyed by a scene/player teardown)
                        _gunsT.SetParent(_gunsOrigParent != null ? _gunsOrigParent : null, false);
                    }
                }
                catch (Exception) { }
                try
                {
                    _gunsT.localPosition = _gunsSavedPos;
                    _gunsT.localRotation = _gunsSavedRot;
                    _gunsT.localScale = _gunsSavedScale;
                }
                catch (Exception) { }
            }
            _gunsSaved = false;
            _mountActive = false;
            _gunsOrigParent = null;
        }

        private static void LogState(NewMovement nm)
        {
            try
            {
                Rigidbody rb = nm.rb;
                Vector3 vel = rb != null ? rb.velocity : Vector3.zero;
                float hSpeed = Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z);
                bool grounded = nm.gc != null ? nm.gc.onGround : (nm.standing && !nm.falling && !nm.jumping);
                string arms = "";
                for (int i = 0; i < _hiddenArms.Count; i++)
                {
                    var r = _hiddenArms[i];
                    if (r != null) arms += (arms.Length > 0 ? "," : "") + r.sharedMesh.name + ":" + r.sharedMesh.vertexCount;
                }
                Plugin.Log.LogInfo("[BodyDiag] fps=" + (Time.smoothDeltaTime > 0f ? (1f / Time.smoothDeltaTime).ToString("F1") : "?")
                    + " scene='" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name
                    + "' player='" + GetPath(_player) + "' speed=" + hSpeed.ToString("F2") + " vy=" + vel.y.ToString("F2")
                    + " grounded=" + grounded + " sliding=" + nm.sliding + " boost=" + nm.boost + " dead=" + nm.dead
                    + " activated=" + nm.activated + " weights(run=" + _runWeight.ToString("F2") + " air=" + _airWeight.ToString("F2")
                    + " slide=" + _slideWeight.ToString("F2") + " dash=" + _dashWeight.ToString("F2") + ")"
                    + " rigPos=" + (_rigGo != null ? _rigGo.transform.position.ToString("F3") : "null")
                    + " rigRot=" + (_rigGo != null ? _rigGo.transform.eulerAngles.ToString("F1") : "null")
                    + " clampHits=" + _clampHits
                    + " camEyeDelta=" + _diagEyeDelta.ToString("F4")
                    + " eyeRestLocal=" + (_eyeT != null ? _eyeT.localPosition.ToString("F3") : "null")
                    + " camDrop=" + _camDrop.ToString("F3") + " eyeH=" + _eyeHeight.ToString("F3") + " eyeF=" + _eyeForward.ToString("F3")
                    + " camApplied=" + _camOffsetApplied + " camGameY=" + _diagCamGameY.ToString("F3") + " camFinalY=" + _diagCamFinalY.ToString("F3")
                    + " camFinalWorldY=" + _diagCamWorldY.ToString("F3") + " camEyeDeltaPost=" + _diagEyeDelta.ToString("F4")
                    + " camName=" + _diagCamName + " camNear=" + _diagCamNear.ToString("F3")
                    + " liveCamLocalY=" + (Camera.main != null ? Camera.main.transform.localPosition.y.ToString("F3") : "-")
                    + " liveCamEyeDelta=" + (Camera.main != null && _eyeT != null
                        ? Vector3.Distance(Camera.main.transform.position, _eyeT.position).ToString("F4") : "-")
                    + " ikReady=" + _ikReady + " reach=" + _lastReach.ToString("F3") + " gripErr=" + _lastGripErr.ToString("F5")
                    + " handErr=" + _lastHandErr.ToString("F5")
                    + " ikClampHits=" + _ikClampHits + " drawW=" + _lastDrawW.ToString("F2")
                    + " mountActive=" + _mountActive
                    + " mountWeapon='" + _lastMountWeapon + "' mountErr=" + _lastMountGripErr.ToString("F6")
                    + " mountRotErr=" + _lastMountRotErr.ToString("F4") + " mountTilt=" + _lastMountTilt.ToString("F0")
                    + " mountK=" + _lastMountK.ToString("F3")
                    + " mountParent='" + (_gunsT != null && _gunsT.parent != null ? _gunsT.parent.name : "null") + "'"
                    + " mountOrigParent='" + (_gunsOrigParent != null ? _gunsOrigParent.name : "null") + "'"
                    + " twoHand=" + _curTwoHand + " twoW=" + _lastTwoHandW.ToString("F2") + " holdK=" + _lastHoldK.ToString("F2")
                    + " twoYaw=" + _curWM.TwoYaw.ToString("F0")
                    + " lReach=" + _lastLReach.ToString("F3") + " lGripErr=" + _lastLGripErr.ToString("F5")
                    + " lHandErr=" + _lastLHandErr.ToString("F5") + " lClampHits=" + _lClampHits
                    + " clavYaw=" + (ClavYawTwo * _lastTwoHandW).ToString("F1")
                    + " smrEnabled=" + (_smr != null && _smr.enabled) + " hiddenArms=[" + arms + "]"
                    + " camera=" + (Camera.main != null ? Camera.main.transform.position.ToString("F3") + " fov=" + Camera.main.fieldOfView.ToString("F1") : "null"));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[BodyDiag] failed: " + e);
            }
        }

        private static int _lastDiagWeaponId;
        private static float _nextWeaponDiag;
        private static bool _loggedWeaponList;

        private static void LogWeaponDiag(NewMovement nm)
        {
            try
            {
                Camera cam = nm.cc != null ? nm.cc.cam : Camera.main;
                GunControl gc = null;
                try { gc = GunControl.Instance; } catch (Exception) { }
                if (gc == null)
                {
                    Plugin.Log.LogInfo("[WeaponDiag] GunControl.Instance=null");
                    return;
                }
                Transform guns = gc.transform;
                GameObject cw = gc.currentWeapon;
                int wid = cw != null ? cw.GetInstanceID() : 0;
                float now = Time.unscaledTime;
                if (wid == _lastDiagWeaponId && now < _nextWeaponDiag) return;
                _lastDiagWeaponId = wid;
                _nextWeaponDiag = now + 1f;
                if (wid != 0 && cw != null && !_dumpedWeapons.Contains(wid))
                {
                    if (wid != _dumpWeaponId)
                    {
                        _dumpWeaponId = wid;
                        _dumpWeaponTime = now + 1.2f;
                    }
                    else if (now >= _dumpWeaponTime)
                    {
                        _dumpedWeapons.Add(wid);
                        DumpWeaponGeometry(guns, cw);
                    }
                }
                Plugin.Log.LogInfo("[WeaponDiag] guns='" + GetPath(guns) + "' parent='" + (guns.parent != null ? guns.parent.name : "null") + "' localPos=" + guns.localPosition.ToString("F3")
                    + " localRot=" + guns.localEulerAngles.ToString("F1") + " localScale=" + guns.localScale.ToString("F3")
                    + " worldPos=" + guns.position.ToString("F3") + " childCount=" + guns.childCount
                    + " allWeapons=" + (gc.allWeapons != null ? gc.allWeapons.Count : -1)
                    + " current='" + (cw != null ? cw.name : "null") + "' cam=" + (cam != null ? cam.transform.position.ToString("F3") + " rot=" + cam.transform.eulerAngles.ToString("F1") : "null"));
                if (cam == null) return;
                if (!_loggedWeaponList && gc.allWeapons != null)
                {
                    _loggedWeaponList = true;
                    for (int i = 0; i < gc.allWeapons.Count; i++)
                    {
                        GameObject w = gc.allWeapons[i];
                        if (w == null) { Plugin.Log.LogInfo("[WeaponDiag]   all[" + i + "]=null"); continue; }
                        Plugin.Log.LogInfo("[WeaponDiag]   all[" + i + "]='" + w.name + "' active=" + w.activeSelf
                            + " parent='" + (w.transform.parent != null ? w.transform.parent.name : "null") + "'"
                            + " localPos=" + w.transform.localPosition.ToString("F3")
                            + " localRot=" + w.transform.localEulerAngles.ToString("F1")
                            + " localScale=" + w.transform.localScale.ToString("F3"));
                    }
                }
                if (cw == null) return;
                Transform wt = cw.transform;
                Plugin.Log.LogInfo("[WeaponDiag] weapon='" + GetPath(wt) + "' active=" + cw.activeInHierarchy
                    + " localPos=" + wt.localPosition.ToString("F3") + " localRot=" + wt.localEulerAngles.ToString("F1")
                    + " localScale=" + wt.localScale.ToString("F3")
                    + " worldPos=" + wt.position.ToString("F3") + " worldRot=" + wt.eulerAngles.ToString("F1"));
                Vector3 cpos = cam.transform.position;
                Quaternion crot = cam.transform.rotation;
                Vector3 rel = Quaternion.Inverse(crot) * (wt.position - cpos);
                Plugin.Log.LogInfo("[WeaponDiag] weapon relCamera pos=" + rel.ToString("F3"));
                WeaponPos wp = cw.GetComponent<WeaponPos>();
                if (wp == null) wp = cw.GetComponentInChildren<WeaponPos>(true);
                if (wp != null)
                {
                    string extra = "";
                    try
                    {
                        var t = typeof(WeaponPos);
                        var f1 = t.GetField("defaultPos", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        var f2 = t.GetField("defaultRot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        var f3 = t.GetField("defaultScale", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        extra = " defaultPos=" + (f1 != null ? ((Vector3)f1.GetValue(wp)).ToString("F3") : "?")
                            + " defaultRot=" + (f2 != null ? ((Vector3)f2.GetValue(wp)).ToString("F1") : "?")
                            + " defaultScale=" + (f3 != null ? ((Vector3)f3.GetValue(wp)).ToString("F3") : "?");
                    }
                    catch (Exception e) { extra = " reflErr=" + e.Message; }
                    Plugin.Log.LogInfo("[WeaponDiag] WeaponPos on '" + wp.name + "' currentDefault=" + wp.currentDefault.ToString("F3")
                        + " middlePos=" + wp.middlePos.ToString("F3") + " middleRot=" + wp.middleRot.ToString("F1")
                        + " middleScale=" + wp.middleScale.ToString("F3") + extra);
                }
                else Plugin.Log.LogInfo("[WeaponDiag] WeaponPos=null on currentWeapon");

                Plugin.Log.LogInfo("[WeaponDiag] handR=" + (_wristR != null && _wristR.T != null ? _wristR.T.position.ToString("F3") : "null")
                    + " elbowR=" + (_elbowR != null && _elbowR.T != null ? _elbowR.T.position.ToString("F3") : "null")
                    + " handL=" + (_wristL != null && _wristL.T != null ? _wristL.T.position.ToString("F3") : "null")
                    + " elbowL=" + (_elbowL != null && _elbowL.T != null ? _elbowL.T.position.ToString("F3") : "null")
                    + " rigPos=" + (_rigGo != null ? _rigGo.transform.position.ToString("F3") : "null")
                    + " playerPos=" + (_player != null ? _player.position.ToString("F3") : "null"));
                Renderer[] rs = cw.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length && i < 24; i++)
                {
                    Renderer r = rs[i];
                    if (r == null) continue;
                    Bounds b = r.bounds;
                    Vector3 c = b.center, e = b.extents;
                    Vector3 cLocal = Quaternion.Inverse(crot) * (c - cpos);
                    Vector3 ex = crot * new Vector3(e.x, 0, 0);
                    Vector3 ey = crot * new Vector3(0, e.y, 0);
                    Vector3 ez = crot * new Vector3(0, 0, e.z);
                    // project world AABB extents into camera axes
                    Vector3 minC = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 maxC = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    for (int k = 0; k < 8; k++)
                    {
                        Vector3 corner = c + new Vector3((k & 1) != 0 ? e.x : -e.x, (k & 2) != 0 ? e.y : -e.y, (k & 4) != 0 ? e.z : -e.z);
                        Vector3 cl = Quaternion.Inverse(crot) * (corner - cpos);
                        minC = Vector3.Min(minC, cl);
                        maxC = Vector3.Max(maxC, cl);
                    }
                    Plugin.Log.LogInfo("[WeaponDiag]   renderer[" + i + "] '" + r.name + "' " + r.GetType().Name + " enabled=" + r.enabled
                        + " centerRelCam=" + cLocal.ToString("F3") + " camSpaceMin=" + minC.ToString("F3") + " max=" + maxC.ToString("F3")
                        + " worldCenter=" + c.ToString("F3") + " worldSize=" + (b.size).ToString("F3"));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[WeaponDiag] failed: " + e);
            }
        }

        private static readonly HashSet<int> _dumpedWeapons = new HashSet<int>();
        private static int _dumpWeaponId;
        private static float _dumpWeaponTime;

        private static void DumpWeaponGeometry(Transform guns, GameObject cw)
        {
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(Plugin.AssetDir), "wdiag");
                Directory.CreateDirectory(dir);
                string safe = cw.name;
                foreach (char ch in Path.GetInvalidFileNameChars()) safe = safe.Replace(ch, '_');
                safe = safe.Replace(' ', '_').Replace('(', '_').Replace(')', '_');
                string path = Path.Combine(dir, safe + ".txt");
                Renderer[] rs = cw.GetComponentsInChildren<Renderer>(true);
                var sb = new StringBuilder();
                int dumpedMeshes = 0;
                for (int i = 0; i < rs.Length; i++)
                {
                    Renderer r = rs[i];
                    if (r == null) continue;
                    if (!r.enabled) continue;
                    if (r.GetType().Name == "ParticleSystemRenderer" || r is SpriteRenderer || r is LineRenderer || r is TrailRenderer) continue;
                    if (r.name.IndexOf("Particle", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (r.name == "RightArm") continue;
                    Vector3[] verts;
                    Vector3[] worldVerts = null;
                    Transform vt;
                    SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
                    if (smr != null)
                    {
                        Mesh mesh = smr.sharedMesh;
                        if (mesh == null) continue;
                        verts = mesh.vertices;
                        vt = smr.transform;
                        // exact skinning (BakeMesh scaling is unreliable for scaled SMR nodes)
                        BoneWeight[] bw = mesh.boneWeights;
                        Matrix4x4[] bind = mesh.bindposes;
                        Transform[] bones = smr.bones;
                        if (verts.Length == 0)
                        {
                            Mesh baked = new Mesh();
                            smr.BakeMesh(baked);
                            verts = baked.vertices;
                            UnityEngine.Object.Destroy(baked);
                            // BakeMesh output is already scaled by the SMR lossyScale (useScale baked in);
                            // use position+rotation only, otherwise scale is applied twice.
                            Matrix4x4 l2wT = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                            worldVerts = new Vector3[verts.Length];
                            for (int k = 0; k < verts.Length; k++) worldVerts[k] = l2wT.MultiplyPoint3x4(verts[k]);
                            for (int k = 0; k < verts.Length; k++) { Vector3 wv = worldVerts[k]; verts[k] = wv; }
                            vt = smr.transform;
                            // verts now hold world positions
                        }
                        else
                        {
                            worldVerts = new Vector3[verts.Length];
                            Matrix4x4[] skin = new Matrix4x4[bones.Length];
                            for (int b = 0; b < bones.Length; b++)
                            {
                                if (bones[b] != null && b < bind.Length) skin[b] = bones[b].localToWorldMatrix * bind[b];
                                else skin[b] = Matrix4x4.identity;
                            }
                            for (int k = 0; k < verts.Length; k++)
                            {
                                Vector3 v = verts[k];
                                Vector3 w = Vector3.zero;
                                float ws = 0f;
                                if (bw != null && k < bw.Length)
                                {
                                    BoneWeight b = bw[k];
                                    if (b.weight0 > 0f && b.boneIndex0 < skin.Length) { w += b.weight0 * skin[b.boneIndex0].MultiplyPoint3x4(v); ws += b.weight0; }
                                    if (b.weight1 > 0f && b.boneIndex1 < skin.Length) { w += b.weight1 * skin[b.boneIndex1].MultiplyPoint3x4(v); ws += b.weight1; }
                                    if (b.weight2 > 0f && b.boneIndex2 < skin.Length) { w += b.weight2 * skin[b.boneIndex2].MultiplyPoint3x4(v); ws += b.weight2; }
                                    if (b.weight3 > 0f && b.boneIndex3 < skin.Length) { w += b.weight3 * skin[b.boneIndex3].MultiplyPoint3x4(v); ws += b.weight3; }
                                }
                                worldVerts[k] = ws > 0f ? w / ws : smr.transform.localToWorldMatrix.MultiplyPoint3x4(v);
                            }
                        }
                    }
                    else
                    {
                        MeshFilter mf = r.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;
                        verts = mf.sharedMesh.vertices;
                        vt = mf.transform;
                    }
                    if (verts == null || verts.Length == 0) continue;
                    Matrix4x4 l2w = vt.localToWorldMatrix;
                    Matrix4x4 w2g = guns.worldToLocalMatrix;
                    Matrix4x4 m = w2g * l2w;
                    Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    Vector3 wmin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 wmax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    int stride = Mathf.Max(1, verts.Length / 3000);
                    sb.Append("# mesh='").Append(r.name).Append("' type=").Append(r.GetType().Name).Append(" verts=").Append(verts.Length).Append('\n');
                    for (int k = 0; k < verts.Length; k++)
                    {
                        Vector3 w = worldVerts != null ? worldVerts[k] : l2w.MultiplyPoint3x4(verts[k]);
                        if (w.x < wmin.x) wmin.x = w.x; if (w.y < wmin.y) wmin.y = w.y; if (w.z < wmin.z) wmin.z = w.z;
                        if (w.x > wmax.x) wmax.x = w.x; if (w.y > wmax.y) wmax.y = w.y; if (w.z > wmax.z) wmax.z = w.z;
                        Vector3 p = w2g.MultiplyPoint3x4(w);
                        if (p.x < min.x) min.x = p.x; if (p.y < min.y) min.y = p.y; if (p.z < min.z) min.z = p.z;
                        if (p.x > max.x) max.x = p.x; if (p.y > max.y) max.y = p.y; if (p.z > max.z) max.z = p.z;
                        if (k % stride == 0)
                        {
                            sb.Append(p.x.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)).Append(' ')
                              .Append(p.y.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)).Append(' ')
                              .Append(p.z.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                        }
                    }
                    Vector3 compCenter = (wmin + wmax) * 0.5f;
                    Bounds rb = r.bounds;
                    Plugin.Log.LogInfo("[WeaponGeom] weapon='" + cw.name + "' mesh='" + r.name + "' verts=" + verts.Length
                        + " gunsLocalMin=" + min.ToString("F3") + " max=" + max.ToString("F3")
                        + " compWorldCenter=" + compCenter.ToString("F3") + " boundsCenter=" + rb.center.ToString("F3")
                        + " compWorldSize=" + (wmax - wmin).ToString("F3") + " boundsSize=" + rb.size.ToString("F3"));
                    dumpedMeshes++;
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                Plugin.Log.LogInfo("[WeaponGeom] wrote " + path + " meshes=" + dumpedMeshes);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("[WeaponGeom] failed: " + e);
            }
        }

        private static string GetPath(Transform t)
        {
            if (t == null) return "null";
            string path = t.name;
            while (t.parent != null)
            {
                t = t.parent;
                path = t.name + "/" + path;
            }
            return path;
        }
    }
}

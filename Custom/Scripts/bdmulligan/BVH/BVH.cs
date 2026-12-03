using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System;
using UnityEngine;
using MVR.FileManagementSecure;

namespace bdmulligan {

/*
    bdmulligan.BVH 1.0.0

    Free plugin. Imports a BVH onto a Person, bakes it, and exports Person
    animation as BVH. Tested with Cascadeur.

    Credits:
      Original BVH Player by ElkVR, with extensions by VRAdultFun (CC BY 3.0).
      Export rest-pose compensation adapted from Eosin's 5-step system
      (VRRenderer, CC BY-SA).
    Changes: trimmed UI, corrected BVH handedness and rest-pose handling,
      frame-accurate bake and export timing, BVH export.

    Licence: CC BY-SA 4.0
    https://creativecommons.org/licenses/by-sa/4.0/
*/

public class BVH : MVRScript {

    Dictionary<string, FreeControllerV3> controllerMap;
    Dictionary<string, MotionAnimationControl> macMap;
    private static FreeControllerV3 hipController;
    private static int startFrame = 0;

    protected JSONStorableFloat uirootoffsetx;
    protected JSONStorableFloat uirootoffsety;
    protected JSONStorableFloat uirootoffsetz;
    protected JSONStorableFloat uirootposoffsetx;
    protected JSONStorableFloat uirootposoffsety;
    protected JSONStorableFloat uirootposoffsetz;
    protected JSONStorableBool uiskiptpose;

    Dictionary<string, string> cnameToBname = new Dictionary<string, string>() {
        { "hipControl", "hip" },
        { "headControl", "head" },
        { "chestControl", "chest" },
        { "lHandControl", "lHand" },
        { "rHandControl", "rHand" },
        { "lFootControl", "lFoot" },
        { "rFootControl", "rFoot" },
        { "lKneeControl", "lShin" },
        { "rKneeControl", "rShin" },
        { "neckControl", "neck" },
        { "lElbowControl", "lForeArm" },
        { "rElbowControl", "rForeArm" },
        { "lArmControl", "lShldr" },
        { "rArmControl", "rShldr" },
        { "lShoulderControl", "lCollar" },
        { "rShoulderControl", "rCollar" },
        { "abdomenControl", "abdomen" },
        { "abdomen2Control", "abdomen2" },
        { "pelvisControl", "pelvis" },
        { "lThighControl", "lThigh" },
        { "rThighControl", "rThigh" },
    };

    JSONStorableString uiStatus;
    JSONStorableFloat uiAnimationPos;
    Transform shadow = null;

    BvhFile bvh = null;
    float elapsed = 0;
    int frame = 0;
    bool playing = false;
    bool baking = false;
    // Bake-timing diagnostic. Left in so a run shows which clock stretched the clip.
    int bakeFramesStepped = 0;
    float bakePhysicsStart = 0f;
    float bakeRealStart = 0f;
    float bakePlaybackStart = 0f;
    bool reverse = false;
    bool isUpdating = false;
    bool loopPlay = false;
    bool pingpongPlay = false;
    bool onlyHipTranslation = true;
    float frameTime;
    bool discontinuity = false;

    Dictionary<string, Transform> bones;
    Dictionary<string, Quaternion> restPoseRotations = null;

    void UpdateUI() {
        isUpdating = true;
        uiAnimationPos.SetVal(frame * 100f / bvh.nFrames);
        isUpdating = false;
    }

    void UpdateStatus() {
        if(bvh == null)
            uiStatus.SetVal("Select BVH File");
        else if(baking)
            uiStatus.SetVal("Recording now...");
        else
            uiStatus.SetVal(string.Format("Loaded {0}. {1} bones. {2} frames. {3} FPS. Duration {4:0.#}s. {5}.", bvh.path, bvh.bones.Length, bvh.nFrames,
                (int)Mathf.Round(1f / bvh.frameTime), bvh.nFrames * bvh.frameTime, bvh.isTranslationLocal ? "Local translation" : "Absolute Translation"));
    }

    string prevFolder = "";

    void UpdatePrevFolder(string path) {
        var parts = path.Split('\\');
        path = path.Substring(0, path.Length - parts[parts.Length - 1].Length);
        prevFolder = path;
    }

    public void Load(string path) {
        bvh = new BvhFile(path);
        uiAnimationPos.SetVal(0);
        UpdateStatus();
        frameTime = bvh.frameTime;
        UpdatePrevFolder(path);
    }

    public override void Init() {
        try {
            hipController = containingAtom.GetStorableByID("hipControl") as FreeControllerV3;

            var playModes = new List<string>();
            playModes.Add("Once");
            playModes.Add("Loop");
            playModes.Add("PingPong Once");
            playModes.Add("PingPong Loop");

            var uiPlayMode = new JSONStorableStringChooser("playmode", playModes, playModes[0], "Play Mode", (string val) => {
                var i = playModes.IndexOf(val);
                loopPlay = (i & 1) == 1;
                pingpongPlay = i >= 2;
            });

            uiAnimationPos = new JSONStorableFloat("Animation (%)", 0, (float value) => {
                if(bvh != null && !isUpdating) {
                    frame = (int)(bvh.nFrames * value * 0.01);
                    if(frame >= bvh.nFrames)
                        frame = bvh.nFrames - 1;
                    discontinuity = true;
                }
            }, 0, 100);

            uiskiptpose = new JSONStorableBool("Skip T Pose", false);
            RegisterBool(uiskiptpose);

            uirootoffsetx = new JSONStorableFloat("Hip X Rotation", 0.0f, -90.0f, 90.0f, true, true);
            RegisterFloat(uirootoffsetx);
            uirootoffsety = new JSONStorableFloat("Hip Y Rotation", 0.0f, -90.0f, 90.0f, true, true);
            RegisterFloat(uirootoffsety);
            uirootoffsetz = new JSONStorableFloat("Hip Z Rotation", 0.0f, -90.0f, 90.0f, true, true);
            RegisterFloat(uirootoffsetz);
            uirootposoffsetx = new JSONStorableFloat("Root Position X", 0.0f, -2.0f, 2.0f, true, true);
            RegisterFloat(uirootposoffsetx);
            uirootposoffsety = new JSONStorableFloat("Root Position Y", 0.0f, -2.0f, 2.0f, true, true);
            RegisterFloat(uirootposoffsety);
            uirootposoffsetz = new JSONStorableFloat("Root Position Z", 0.0f, -2.0f, 2.0f, true, true);
            RegisterFloat(uirootposoffsetz);

            uiStatus = new JSONStorableString("Status:", "");

            // Rows 1-7 use the same control type on both sides. VaM pads each
            // type differently, so a spacer cannot hold the columns level.
            UIDynamicButton selectFile = CreateButton("Select BVH File", false);
            selectFile.button.onClick.AddListener(() => {
                if(prevFolder == "")
                    prevFolder = SuperController.singleton.savesDir + "\\Animation";
                SuperController.singleton.GetMediaPathDialog((string path) => {
                    Load(path);
                }, "bvh", prevFolder, false);
            });
            UIDynamicButton bakeTimeline = CreateButton("Bake from Timeline", true);
            bakeTimeline.button.onClick.AddListener(() => {
                TestBakeFromTimeline();
            });

            UIDynamicButton toStart = CreateButton("<<", false);
            toStart.button.onClick.AddListener(() => {
                uiAnimationPos.SetVal(0);
            });
            UIDynamicButton toEnd = CreateButton(">>", true);
            toEnd.button.onClick.AddListener(() => {
                uiAnimationPos.SetVal(100);
            });

            UIDynamicButton playButton = CreateButton("Play", false);
            playButton.button.onClick.AddListener(() => {
                playing = true;
                reverse = false;
            });
            UIDynamicButton bakeButton = CreateButton("Bake", true);
            bakeButton.button.onClick.AddListener(() => {
                Bake();
            });

            UIDynamicButton stopButton = CreateButton("Stop", false);
            stopButton.button.onClick.AddListener(() => {
                playing = false;
                if(baking)
                    BakeStop();
            });
            UIDynamicButton btnExportBVH = CreateButton("Export BVH", true);
            btnExportBVH.button.onClick.AddListener(() => { ExportBVH(); });
            btnExportBVH.buttonColor = new Color(0.2f, 0.6f, 0.2f);

            CreateSlider(uirootoffsetx, false);
            CreateSlider(uirootposoffsetx, true);
            CreateSlider(uirootoffsety, false);
            CreateSlider(uirootposoffsety, true);
            CreateSlider(uirootoffsetz, false);
            CreateSlider(uirootposoffsetz, true);

            // Column tails. These types do not match, so this part is not aligned.
            CreateSlider(uiAnimationPos, false);
            CreatePopup(uiPlayMode, false);
            CreateToggle(uiskiptpose, false);
            CreateTextField(uiStatus, true);
            uiStatus.SetVal("Select a BVH file");

            CreateShadowSkeleton();
            RecordOffsets();
            CreateControllerMap();
        }
        catch(Exception e) {
            SuperController.LogError("[BVH] Init: " + e);
        }
    }

    void CreateControllerMap() {
        controllerMap = new Dictionary<string, FreeControllerV3>();
        foreach(FreeControllerV3 controller in containingAtom.freeControllers)
            controllerMap[controller.name] = controller;

        foreach(var item in cnameToBname) {
            var c = controllerMap[item.Key];
            c.currentRotationState = FreeControllerV3.RotationState.On;
            c.currentPositionState = FreeControllerV3.PositionState.On;
        }

        macMap = new Dictionary<string, MotionAnimationControl>();
        foreach(var mac in containingAtom.motionAnimationControls) {
            macMap[mac.name] = mac;
        }
    }

    void RecordOffsets() {
        containingAtom.ResetPhysical();
        CreateShadowSkeleton();
        restPoseRotations = new Dictionary<string, Quaternion>();
        foreach(var item in bones)
            restPoseRotations[item.Key] = item.Value.localRotation;
    }

    public void CreateShadow(Transform skeleton, Transform shadow) {
        bones[shadow.gameObject.name] = shadow;
        shadow.localPosition = skeleton.localPosition;
        shadow.localRotation = skeleton.localRotation;
        for(var i = 0; i < skeleton.childCount; i++) {
            var child = skeleton.GetChild(i);
            if(child.gameObject.GetComponent<DAZBone>() != null) {
                var n = new GameObject(child.gameObject.name).transform;
                n.parent = shadow;
                CreateShadow(child, n);
            }
        }
    }

    void CreateShadowSkeleton() {
        foreach(var parent in containingAtom.gameObject.GetComponentsInChildren<DAZBones>()) {
            if(parent.gameObject.name == "Genesis2Female" || parent.gameObject.name == "Genesis2Male") {
                if(shadow != null)
                    GameObject.Destroy(shadow.gameObject);
                bones = new Dictionary<string, Transform>();
                shadow = new GameObject("Shadow").transform;
                shadow.position = parent.transform.position;
                CreateShadow(parent.gameObject.transform, shadow);
            }
        }
    }

    BvhTransform[] prevFrame, nextFrame;

    BvhTransform[] Interpolate(BvhTransform[] a, BvhTransform[] b, float t) {
        var ret = new BvhTransform[a.Length];
        for(var i = 0; i < a.Length; i++) {
            var at = a[i];
            var bt = b[i];
            
            var res = new BvhTransform();
            res.bone = at.bone;
            res.position = Vector3.Lerp(at.position, bt.position, t);
            res.rotation = Quaternion.Lerp(at.rotation, bt.rotation, t);
            ret[i] = res;
        }
        return ret;
    }


    void UpdateModel(BvhTransform[] data) {
        foreach(var item in data) {
            if(bones.ContainsKey(item.bone.name)) {
                Quaternion finalRotation = item.rotation;
                if(restPoseRotations != null && restPoseRotations.ContainsKey(item.bone.name))
                {
                    finalRotation = restPoseRotations[item.bone.name] * item.rotation;
                }
                bones[item.bone.name].localRotation = finalRotation;

                if(item.bone.hasPosition) {
                    if(item.bone.isHipBone || ! onlyHipTranslation) {
                        Vector3 pos = item.position + item.bone.offset;
                        bones[item.bone.name].localPosition = pos;
                    }
                }
            }
        }
    }

    void FixedUpdate() {
        try {
            if (uiskiptpose.val)
            {
                startFrame = 1;
            }
            else
            {
                startFrame = 0;
            }

            if (isExporting)
            {
                ExportFixedUpdate();
            }
            if(bvh == null || bvh.nFrames == 0)
                return;

            if(playing) {
                elapsed += Time.deltaTime;
                // Carry the leftover. One tick can cross several frames when
                // frameTime is shorter than the physics step.
                while(playing && frameTime > 0f && elapsed >= frameTime) {
                    elapsed -= frameTime;
                    if(reverse)
                        frame--;
                    else
                        frame++;
                    if(baking)
                        bakeFramesStepped++;
                    UpdateUI();

                    if(frame < startFrame) {
                        reverse = false;
                        frame = startFrame;
                        if(baking)
                            BakeStop();
                        else if(! loopPlay)
                            playing = false;
                        // Held pose is the boundary frame. A leftover would
                        // interpolate past it after playback has stopped.
                        if(! playing)
                            elapsed = 0f;
                        break;
                    }

                    if(frame >= bvh.nFrames) {
                        if(baking) {
                            BakeStop();
                            return;
                        }
                        if(pingpongPlay) {
                            reverse = true;
                            frame--;
                        }
                        else if(loopPlay)
                            frame = startFrame;
                        else {
                            playing = false;
                            return;
                        }
                    }
                }
            }

            if(frame < startFrame) {
                reverse = false;
                frame = startFrame;
                if(baking)
                    BakeStop();
                else if(! loopPlay)
                    playing = false;
            }

            if(frame >= bvh.nFrames) {
                if(baking) {
                    BakeStop();
                    return;
                }
                else {
                    if(pingpongPlay) {
                        reverse = true;
                        frame--;
                    }
                    else if(loopPlay)
                        frame = startFrame;
                    else {
                        playing = false;
                        return;
                    }
                }
            }

            if(reverse) {
                if(frame == startFrame)
                    UpdateModel(bvh.ReadFrame(frame));
                else {
                    // Interpolate in reverse
                    var frm = bvh.ReadFrame(frame);
                    var to = bvh.ReadFrame(frame - 1);
                    float t = elapsed / frameTime;
                    UpdateModel(Interpolate(frm, to, t));
                }
            }
            else {
                if(frame >= bvh.nFrames - 1) {
                    // Last frame
                    UpdateModel(bvh.ReadFrame(frame));
                }
                else {
                    // Interpolate
                    var frm = bvh.ReadFrame(frame);
                    var to = bvh.ReadFrame(frame + 1);
                    float t = elapsed / frameTime;
                    UpdateModel(Interpolate(frm, to, t));
                }
            }

            if(discontinuity)
                BeginRestore();

            // Root position offset - shifts all controllers as a unit
            Vector3 pivotPos = containingAtom.transform.position - new Vector3(uirootposoffsetx.val, uirootposoffsety.val, uirootposoffsetz.val);
            foreach(var item in cnameToBname) {
					controllerMap[item.Key].transform.localPosition = bones[item.Value].position - pivotPos;
					controllerMap[item.Key].transform.localRotation = bones[item.Value].rotation;
            }

            // Hip rotation offset - adjusts actual hip (not thighs)
            hipController.transform.Rotate(uirootoffsetx.val, uirootoffsety.val, uirootoffsetz.val, Space.Self);

            if(discontinuity)
                EndRestore();

            frameTime = bvh.frameTime;
        }
        catch(Exception e) {
            SuperController.LogError("[BVH] Fixed Update: " + e);
        }
    }

    // Moving every rigid body on a scrub is fragile. Pause instead, in EndRestore.
    void BeginRestore() {
    }

    void EndRestore() {
        var a = containingAtom;
        SuperController.singleton.PauseSimulation(5, string.Concat("Restore Animation ", a.uid));
        discontinuity = false;
    }

	void OnDestroy() {
        if(shadow != null)
            Destroy(shadow.gameObject);
		CleanupRestPoseCompensation();
	}

    public void Bake() {
        var mam = SuperController.singleton.motionAnimationMaster;
        foreach(var item in controllerMap) {
			if (item.Value.name != "hairTool1" &&
				item.Value.name != "hairTool1UI" &&
				item.Value.name != "hairTool2" &&
				item.Value.name != "hairTool2UI" &&
				item.Value.name != "hairTool3" &&
				item.Value.name != "hairTool3UI" &&
				item.Value.name != "hairTool4" &&
				item.Value.name != "hairTool4UI" &&
				item.Value.name != "hairScalpMaskTool" &&
				item.Value.name != "hairScalpMaskToolUI")
			{
				var mac = macMap[item.Value.name];
				mac.armedForRecord = true;
			}
        }
        baking = true;
        playing = true;
        reverse = false;
        mam.autoRecordStop = false;
        mam.showRecordPaths = false;
        mam.showStartMarkers = false;
        mam.StartRecord();
        bakeFramesStepped = 0;
        bakePhysicsStart = Time.time;
        bakeRealStart = Time.realtimeSinceStartup;
        bakePlaybackStart = mam.playbackCounter;
        UpdateStatus();
    }

    public void BakeStop() {
        var mam = SuperController.singleton.motionAnimationMaster;
        float pos = mam.playbackCounter;
        float physicsSpent = Time.time - bakePhysicsStart;
        float realSpent = Time.realtimeSinceStartup - bakeRealStart;
        float playbackSpent = pos - bakePlaybackStart;
        mam.StopRecord();
        // StopRecord already disarms the animation controllers
        baking = false;
        playing = false;
        mam.showRecordPaths = false;
        mam.showStartMarkers = false;
        mam.StopPlayback();
        mam.playbackCounter = pos;  // StopRecord winds back to where recording started; undo this
        UpdateStatus();
        SuperController.LogMessage("[BVH] Bake Stop");

        float clipLength = 0f;
        foreach(var mac in containingAtom.motionAnimationControls) {
            if(mac != null && mac.clip != null && mac.clip.clipLength > clipLength)
                clipLength = mac.clip.clipLength;
        }
        int nFrames = (bvh != null) ? bvh.nFrames : 0;
        float duration = (bvh != null) ? nFrames * bvh.frameTime : 0f;
        SuperController.LogMessage("[BVH] Bake timing: bvhFrames=" + nFrames
            + " duration=" + duration.ToString("F3") + "s"
            + " stepped=" + bakeFramesStepped
            + " physics=" + physicsSpent.ToString("F3") + "s"
            + " real=" + realSpent.ToString("F3") + "s"
            + " fixedDt=" + Time.fixedDeltaTime.ToString("F6")
            + " clipLength=" + clipLength.ToString("F3") + "s"
            + " playback=" + playbackSpent.ToString("F3") + "s");
    }

	// ==================== BVH Export ====================

	/// <summary>
	/// Data container for a single person's BVH export
	/// </summary>
	private class BvhExportData
	{
		public DAZBones root = null;
		public DAZBone hipBone = null;
		public System.Text.StringBuilder bvhOutput = new System.Text.StringBuilder("HIERARCHY\n", 500000);
		public int bvhOutputFrameOffset = 0;
		public int frameCount = 0;
		public List<DAZBone> orderedBones = new List<DAZBone>();
		public Vector3 hipStartingPosition;      // Local position at t=0
		public Vector3 hipStartingWorldPosition; // World position at t=0
		public string atomName;
	}

	// Export state
	private Dictionary<DAZBones, BvhExportData> bvhExportData = new Dictionary<DAZBones, BvhExportData>();
	private Dictionary<DAZBone, List<DAZBone>> exportChildBones = new Dictionary<DAZBone, List<DAZBone>>();
	private int exportTreeDepth = 0;
	private bool isExporting = false;

	// Rest pose compensation - shadow skeleton for extracting animation deltas
	private Dictionary<DAZBone, GameObject> adjustedRestSkeleton = new Dictionary<DAZBone, GameObject>();
	private Dictionary<DAZBone, Transform> rotationRefs = new Dictionary<DAZBone, Transform>();
	private Dictionary<DAZBone, Vector3> exportPosDict = new Dictionary<DAZBone, Vector3>();
	private float exportFrameInterval = 0.033333f; // 30fps
	private float exportElapsed = 0f;
	private float exportNextSampleTime = 0f;
	private int exportSampleIndex = 0;
	private int exportTargetFrames = 0;
	private float exportAnimationLength = 0f; // Total length of baked animation
	private float exportPhysicsStart = 0f;
	private float exportRealStart = 0f;

	// Bone names to include in export (same as Eosin's gen2BoneNames)
	private static readonly string[] exportBoneNames = new string[]
	{
		"hip", "pelvis", "abdomen", "chest", "Pectoral", "neck", "head", "Jaw", "Eye", "tongue",
		"Collar", "Shldr", "ForeArm", "Hand", "Carpal", "Index", "Ring", "Mid", "Pinky", "Thumb",
		"Thigh", "Shin", "Foot", "Toe"
	};

	/// <summary>
	/// Main entry point: Export all Person atoms to BVH files
	/// Assumes the animation is already baked into motion clips
	/// </summary>
	private void ExportBVH()
	{
		SuperController.LogMessage("[BVH] Starting export...");

		if (isExporting)
		{
			SuperController.LogMessage("[BVH] Already exporting, stopping...");
			StopExport();
			return;
		}

		try
		{
			// Setup: enumerate all Person atoms and build hierarchy
			SetupBVHExport();

			if (bvhExportData.Count == 0)
			{
				SuperController.LogError("[BVH] FAILED - No Person atoms found");
				return;
			}

			// Get animation length from baked motion controls
			exportAnimationLength = 0f;
			foreach (var atom in SuperController.singleton.GetAtoms())
			{
				if (atom.type != "Person") continue;
				foreach (var mac in atom.motionAnimationControls)
				{
					if (mac.clip != null && mac.clip.clipLength > exportAnimationLength)
					{
						exportAnimationLength = mac.clip.clipLength;
					}
				}
			}

			if (exportAnimationLength < 0.1f)
			{
				SuperController.LogError("[BVH] FAILED - No baked animation found (clipLength = " + exportAnimationLength + ")");
				return;
			}

			SuperController.LogMessage("[BVH] Animation length: " + exportAnimationLength.ToString("F2") + "s");

			// Reset to beginning of baked animation
			var mam = SuperController.singleton.motionAnimationMaster;
			mam.ResetAnimation();
			mam.StartPlayback();

			// Start frame capture on a fixed 30 fps grid. The target count is the
			// same round() the export-timing line reports as "expected".
			exportElapsed = 0f;
			exportNextSampleTime = 0f;
			exportSampleIndex = 0;
			exportTargetFrames = Mathf.RoundToInt(exportAnimationLength / exportFrameInterval);
			isExporting = true;
			exportPhysicsStart = Time.time;
			exportRealStart = Time.realtimeSinceStartup;

			SuperController.LogMessage("[BVH] Capturing frames at " + (1f / exportFrameInterval).ToString("F1") + " fps...");
		}
		catch (Exception e)
		{
			SuperController.LogError("[BVH] ERROR during setup: " + e.Message);
			SuperController.LogError("[BVH] Stack: " + e.StackTrace);
		}
	}

	// Rest pose compensation functions - ports of Eosin's 5-step system
	// These create a shadow skeleton that allows extracting pure animation deltas
	// by removing the rest pose orientation that DAZ/Genesis2 bones have baked in.

	/// <summary>
	/// Step 1: Create shadow skeleton GameObjects mirroring the real bone hierarchy.
	/// Each shadow GO copies position/rotation from the real bone and parents to the
	/// shadow version of the real parent bone, preserving the hierarchy.
	/// </summary>
	private void ExportMakeCopies(DAZBone bone)
	{
		if (!adjustedRestSkeleton.ContainsKey(bone))
			adjustedRestSkeleton[bone] = new GameObject("shadow_" + bone.name);

		DAZBone parent = bone.transform.parent.GetComponent<DAZBone>();
		if (parent != null && adjustedRestSkeleton.ContainsKey(parent))
			adjustedRestSkeleton[bone].transform.parent = adjustedRestSkeleton[parent].transform;

		adjustedRestSkeleton[bone].transform.position = bone.transform.position;
		adjustedRestSkeleton[bone].transform.rotation = bone.transform.rotation;

		if (exportChildBones.ContainsKey(bone))
		{
			foreach (DAZBone child in exportChildBones[bone])
				ExportMakeCopies(child);
		}
	}

	/// <summary>
	/// Step 2: Set shadow skeleton to rest pose (T-pose) orientations.
	/// Uses bone.morphedWorldOrientation which is the bone's rest orientation in world space.
	/// </summary>
	private void ExportSetCopiesToRestPose(DAZBone bone)
	{
		Quaternion qf;
		if (bone.useUnityEulerOrientation)
			qf = Quaternion.Euler(bone.morphedWorldOrientation);
		else
			qf = Quaternion2Angles.EulerToQuaternion(bone.morphedWorldOrientation, Quaternion2Angles.RotationOrder.ZYX);

		adjustedRestSkeleton[bone].transform.rotation = qf;

		if (bone.name == "hip")
			adjustedRestSkeleton[bone].transform.localPosition = bone.startingLocalPosition;

		if (exportChildBones.ContainsKey(bone))
		{
			foreach (DAZBone child in exportChildBones[bone])
				ExportSetCopiesToRestPose(child);
		}
	}

	/// <summary>
	/// Step 3: Store the world positions of the shadow skeleton in rest pose.
	/// These positions are used in Step 4 to maintain bone positions after zeroing rotations.
	/// </summary>
	private void ExportStoreWorldPositions(DAZBone bone)
	{
		exportPosDict[bone] = adjustedRestSkeleton[bone].transform.position;

		if (exportChildBones.ContainsKey(bone))
		{
			foreach (DAZBone child in exportChildBones[bone])
				ExportStoreWorldPositions(child);
		}
	}

	/// <summary>
	/// Step 4: Zero all rotations on shadow skeleton while keeping world positions.
	/// This creates a skeleton where all bones point along their parent-to-child vectors
	/// but have identity rotations - the "unoriented" reference frame.
	/// </summary>
	private void ExportZeroRotationsKeepPose(DAZBone bone)
	{
		adjustedRestSkeleton[bone].transform.rotation = Quaternion.identity;
		adjustedRestSkeleton[bone].transform.position = exportPosDict[bone];

		if (exportChildBones.ContainsKey(bone))
		{
			foreach (DAZBone child in exportChildBones[bone])
				ExportZeroRotationsKeepPose(child);
		}
	}

	/// <summary>
	/// Step 5: Create rotation reference transforms as children of the shadow skeleton.
	/// These store the rest orientation relative to the zeroed-out parent, which is used
	/// during frame capture to invert the rest pose from the current animation pose.
	/// </summary>
	private void ExportAddRotationRefs(DAZBone bone)
	{
		rotationRefs[bone] = new GameObject("rotref_" + bone.name).transform;
		rotationRefs[bone].parent = adjustedRestSkeleton[bone].transform;

		Quaternion qf;
		if (bone.useUnityEulerOrientation)
			qf = Quaternion.Euler(bone.morphedWorldOrientation);
		else
			qf = Quaternion2Angles.EulerToQuaternion(bone.morphedWorldOrientation, Quaternion2Angles.RotationOrder.ZYX);

		rotationRefs[bone].rotation = qf;

		if (exportChildBones.ContainsKey(bone))
		{
			foreach (DAZBone child in exportChildBones[bone])
				ExportAddRotationRefs(child);
		}
	}

	/// <summary>
	/// Clean up shadow skeleton GameObjects to prevent memory leaks
	/// </summary>
	private void CleanupRestPoseCompensation()
	{
		foreach (var pair in rotationRefs)
		{
			if (pair.Value != null && pair.Value.gameObject != null)
				UnityEngine.Object.Destroy(pair.Value.gameObject);
		}
		rotationRefs.Clear();

		foreach (var pair in adjustedRestSkeleton)
		{
			if (pair.Value != null)
				UnityEngine.Object.Destroy(pair.Value);
		}
		adjustedRestSkeleton.Clear();
		exportPosDict.Clear();
	}

	/// <summary>
	/// Setup BVH export: find all Person atoms and build hierarchy strings
	/// </summary>
	private void SetupBVHExport()
	{
		bvhExportData.Clear();
		exportChildBones.Clear();
		CleanupRestPoseCompensation(); // Clean up any previous shadow skeleton


		var bonesArray = UnityEngine.GameObject.FindObjectsOfType<DAZBones>();

		foreach (var bones in bonesArray)
		{
			if (bones.name == "Genesis2Female" || bones.name == "Genesis2Male")
			{
				BvhExportData data = new BvhExportData();
				data.root = bones;
				data.atomName = bones.containingAtom != null ? bones.containingAtom.name : "Unknown";

				SuperController.LogMessage("[BVH] Found Person: " + data.atomName);

				// Find hip and enumerate bone hierarchy
				exportTreeDepth = 0;
				foreach (Transform child in bones.transform)
				{
					DAZBone hipBone = child.GetComponent<DAZBone>();
					if (hipBone != null && child.name == "hip")
					{
						// Build child bone dictionary
						EnumerateExportChildren(hipBone);

						// Setup rest pose compensation (Eosin's 5-step system)
						// This creates a shadow skeleton used to extract pure animation deltas
						ExportMakeCopies(hipBone);
						ExportSetCopiesToRestPose(hipBone);

						// Build BVH hierarchy string
						TraverseExportBone(hipBone, data);

						// Complete rest pose compensation setup
						ExportStoreWorldPositions(hipBone);
						ExportZeroRotationsKeepPose(hipBone);
						ExportAddRotationRefs(hipBone);

						data.hipBone = hipBone;
						data.hipStartingPosition = hipBone.transform.localPosition;
						data.hipStartingWorldPosition = hipBone.transform.position;
					}
				}

				// Add MOTION header (frame count will be inserted later)
				data.bvhOutput.Append("MOTION\n");
				data.bvhOutput.Append("Frames: ");
				data.bvhOutputFrameOffset = data.bvhOutput.Length;
				data.bvhOutput.Append("\nFrame Time: " + exportFrameInterval.ToString("F7") + "\n");


				bvhExportData[bones] = data;
				SuperController.LogMessage("[BVH] Built hierarchy for " + data.atomName + " with " + data.orderedBones.Count + " bones");
			}
		}
	}

	/// <summary>
	/// Recursively enumerate child bones, filtering to exportBoneNames
	/// </summary>
	private void EnumerateExportChildren(DAZBone bone)
	{
		DAZBone parent = bone.transform.parent.GetComponent<DAZBone>();

		if (!exportChildBones.ContainsKey(bone))
			exportChildBones[bone] = new List<DAZBone>();

		if (parent != null)
		{
			if (!exportChildBones.ContainsKey(parent))
				exportChildBones[parent] = new List<DAZBone>();
			exportChildBones[parent].Add(bone);
		}

		foreach (Transform child in bone.transform)
		{
			// Filter to only include bones in our list
			bool include = false;
			foreach (string s in exportBoneNames)
			{
				if (child.name.Contains(s))
				{
					include = true;
					break;
				}
			}
			if (!include) continue;

			DAZBone childBone = child.GetComponent<DAZBone>();
			if (childBone != null)
			{
				EnumerateExportChildren(childBone);
			}
		}
	}

	/// <summary>
	/// Build BVH HIERARCHY section by traversing bone tree
	/// </summary>
	private void TraverseExportBone(DAZBone bone, BvhExportData data)
	{
		string tabDeclare = "";
		for (int i = 0; i < exportTreeDepth; i++)
			tabDeclare += "\t";
		string tabDefine = "\t" + tabDeclare;

		// Add bone to ordered list (for frame data)
		data.orderedBones.Add(bone);

		// Write JOINT/ROOT declaration
		if (bone.name == "hip")
			data.bvhOutput.Append(tabDeclare + "ROOT hip\n" + tabDeclare + "{\n");
		else
			data.bvhOutput.Append(tabDeclare + "JOINT " + bone.name + "\n" + tabDeclare + "{\n");

		// Write OFFSET
		Vector3 offset;
		if (bone.name == "hip")
		{
			// Hip OFFSET is 0,0,0 — all position data goes in MOTION section.
			// Using startingLocalPosition here double-counts the hip's ~1.1m T-pose Y, causing
			// the exported character to float above the floor.
			offset = Vector3.zero;
		}
		else
		{
			// Use morphed positions for accurate skeleton offsets
			DAZBone parent = bone.transform.parent.GetComponent<DAZBone>();
			if (parent != null)
				offset = bone.morphedWorldPosition - parent.morphedWorldPosition;
			else
				offset = bone.startingLocalPosition;
		}
		data.bvhOutput.Append(tabDefine + "OFFSET " + FormatVector3ForBVH(offset) + "\n");

		// Store hip starting position
		if (bone.name == "hip")
		{
			data.hipBone = bone;
			data.hipStartingPosition = bone.transform.localPosition;
			data.hipStartingWorldPosition = bone.transform.position;
		}

		// Write CHANNELS with rotation order
		string rotOrderStr = GetRotationOrderString(bone.rotationOrder);
		if (bone.name == "hip")
			data.bvhOutput.Append(tabDefine + "CHANNELS 6 Xposition Yposition Zposition " + rotOrderStr + "\n");
		else
			data.bvhOutput.Append(tabDefine + "CHANNELS 3 " + rotOrderStr + "\n");

		// Check for end sites (fingertips, toes, etc)
		bool isEndBone = IsEndBone(bone.name);
		if (isEndBone)
		{
			// Simple end site offset pointing in bone direction
			data.bvhOutput.Append(tabDefine + "End Site\n" + tabDefine + "{\n");
			data.bvhOutput.Append(tabDefine + "\tOFFSET 0.000000000 0.020000000 0.000000000\n");
			data.bvhOutput.Append(tabDefine + "}\n");
		}

		// Recurse to children
		if (exportChildBones.ContainsKey(bone))
		{
			foreach (DAZBone child in exportChildBones[bone])
			{
				exportTreeDepth++;
				TraverseExportBone(child, data);
			}
		}

		data.bvhOutput.Append(tabDeclare + "}\n");
		exportTreeDepth--;
	}

	/// <summary>
	/// Check if bone is an end bone (needs End Site)
	/// </summary>
	private bool IsEndBone(string boneName)
	{
		// Fingertips, toe tips, etc
		if (boneName.Contains("3") && !boneName.Contains("Toe")) return true;
		if (boneName.Contains("SmallToe") || boneName.Contains("BigToe")) return true;
		if (boneName.Contains("Pectoral")) return true;
		if (boneName.Contains("Eye")) return true;
		if (boneName.Contains("tongueTip")) return true;
		if (boneName.Contains("upperJaw")) return true;
		return false;
	}

	/// <summary>
	/// Get BVH rotation order string from DAZBone rotation order
	/// </summary>
	private string GetRotationOrderString(Quaternion2Angles.RotationOrder order)
	{
		switch (order)
		{
			case Quaternion2Angles.RotationOrder.XYZ: return "Xrotation Yrotation Zrotation";
			case Quaternion2Angles.RotationOrder.XZY: return "Xrotation Zrotation Yrotation";
			case Quaternion2Angles.RotationOrder.YXZ: return "Yrotation Xrotation Zrotation";
			case Quaternion2Angles.RotationOrder.YZX: return "Yrotation Zrotation Xrotation";
			case Quaternion2Angles.RotationOrder.ZXY: return "Zrotation Xrotation Yrotation";
			case Quaternion2Angles.RotationOrder.ZYX: return "Zrotation Yrotation Xrotation";
			default: return "Zrotation Xrotation Yrotation";
		}
	}

	/// <summary>
	/// Format Vector3 for BVH position output (with coordinate system conversion)
	/// Unity is left-handed, BVH is right-handed -> negate X
	/// </summary>
	private string FormatVector3ForBVH(Vector3 v)
	{
		// Convert to BVH coordinate system: negate X
		v = new Vector3(-v.x, v.y, v.z);
		return v.x.ToString("F9") + " " + v.y.ToString("F9") + " " + v.z.ToString("F9");
	}

	/// <summary>
	/// Format euler angles for BVH output according to rotation order
	/// </summary>
	private string FormatEulersForBVH(Vector3 eulers, Quaternion2Angles.RotationOrder order)
	{
		string f = "F9";
		switch (order)
		{
			case Quaternion2Angles.RotationOrder.XYZ:
				return eulers.x.ToString(f) + " " + eulers.y.ToString(f) + " " + eulers.z.ToString(f);
			case Quaternion2Angles.RotationOrder.XZY:
				return eulers.x.ToString(f) + " " + eulers.z.ToString(f) + " " + eulers.y.ToString(f);
			case Quaternion2Angles.RotationOrder.YXZ:
				return eulers.y.ToString(f) + " " + eulers.x.ToString(f) + " " + eulers.z.ToString(f);
			case Quaternion2Angles.RotationOrder.YZX:
				return eulers.y.ToString(f) + " " + eulers.z.ToString(f) + " " + eulers.x.ToString(f);
			case Quaternion2Angles.RotationOrder.ZXY:
				return eulers.z.ToString(f) + " " + eulers.x.ToString(f) + " " + eulers.y.ToString(f);
			case Quaternion2Angles.RotationOrder.ZYX:
				return eulers.z.ToString(f) + " " + eulers.y.ToString(f) + " " + eulers.x.ToString(f);
			default:
				return eulers.z.ToString(f) + " " + eulers.x.ToString(f) + " " + eulers.y.ToString(f);
		}
	}

	/// <summary>
	/// Capture one frame of BVH data for all persons
	/// Called from FixedUpdate during export
	/// </summary>
	private void AddExportFrame()
	{
		foreach (var pair in bvhExportData)
		{
			BvhExportData data = pair.Value;
			bool first = true;

			foreach (DAZBone bone in data.orderedBones)
			{
				if (!first)
					data.bvhOutput.Append(" ");
				first = false;

				// Hip gets position data
				if (bone.name == "hip")
				{
					// Use local position (relative to skeleton container), matching
					// Eosin's approach. BVH root MOTION position is relative to the skeleton's
					// own coordinate space, not absolute world coordinates.
					Vector3 pos = bone.transform.localPosition;
					data.bvhOutput.Append(FormatVector3ForBVH(pos) + " ");
				}

				// Rest pose compensated rotation export
				// Use shadow skeleton to extract pure animation delta (removes rest pose orientation)
				// Step 1: Bring shadow bone into current animation orientation
				adjustedRestSkeleton[bone].transform.rotation = bone.transform.rotation;
				// Step 2: Remove rest pose orientation by inverting the rotation reference
				adjustedRestSkeleton[bone].transform.rotation =
					bone.transform.rotation * Quaternion.Inverse(rotationRefs[bone].rotation) * bone.transform.rotation;
				// Step 3: Get the compensated local rotation from shadow skeleton
				Quaternion quat = adjustedRestSkeleton[bone].transform.localRotation;


				// Mirror quaternion for coordinate system conversion (Unity LH -> BVH RH)
				Quaternion quatMirrored = new Quaternion(quat.x, -quat.y, -quat.z, quat.w);

				// Convert to euler angles using VAM's built-in Quaternion2Angles
				Vector3 eulers = Mathf.Rad2Deg * Quaternion2Angles.GetAngles(quatMirrored, bone.rotationOrder);

				data.bvhOutput.Append(FormatEulersForBVH(eulers, bone.rotationOrder));
			}
			data.bvhOutput.Append("\n");
			data.frameCount++;
		}
	}

	/// <summary>
	/// Stop export and write BVH files
	/// </summary>
	private void StopExport()
	{
		bool wasExporting = isExporting;
		float physicsSpent = Time.time - exportPhysicsStart;
		float realSpent = Time.realtimeSinceStartup - exportRealStart;
		isExporting = false;

		var mam = SuperController.singleton.motionAnimationMaster;
		mam.StopPlayback();

		int framesWritten = bvhExportData.Count > 0 ? bvhExportData.Values.First().frameCount : 0;
		SuperController.LogMessage("[BVH] Captured " + framesWritten + " frames");
		if(wasExporting) {
			int framesExpected = Mathf.RoundToInt(exportAnimationLength / exportFrameInterval);
			SuperController.LogMessage("[BVH] Export timing: animLength=" + exportAnimationLength.ToString("F3") + "s"
				+ " written=" + framesWritten
				+ " expected=" + framesExpected
				+ " physics=" + physicsSpent.ToString("F3") + "s"
				+ " real=" + realSpent.ToString("F3") + "s"
				+ " fixedDt=" + Time.fixedDeltaTime.ToString("F6"));
		}

		// Write files
		WriteBVHFiles();

		bvhExportData.Clear();
		exportChildBones.Clear();
		CleanupRestPoseCompensation(); // Destroy shadow skeleton GameObjects
	}

	/// <summary>
	/// Write all BVH files - uses file browser dialog for save location
	/// </summary>
	private void WriteBVHFiles()
	{
		try
		{
			// Prepare all the data first
			foreach (var pair in bvhExportData)
			{
				BvhExportData data = pair.Value;

				// Insert frame count
				data.bvhOutput.Insert(data.bvhOutputFrameOffset, data.frameCount.ToString());

				// Remove trailing newline
				if (data.bvhOutput.Length > 0 && data.bvhOutput[data.bvhOutput.Length - 1] == '\n')
					data.bvhOutput.Length--;
			}

			// Queue up exports
			pendingExports.Clear();
			foreach (var pair in bvhExportData)
			{
				pendingExports.Add(new PendingExport {
					atomName = pair.Value.atomName,
					bvhContent = pair.Value.bvhOutput.ToString()
				});
			}

			// Start the save dialog chain
			currentExportIndex = 0;
			if (pendingExports.Count > 0)
			{
				ShowNextSaveDialog();
			}
		}
		catch (Exception e)
		{
			SuperController.LogError("[BVH] ERROR preparing files: " + e.Message);
		}
	}

	// Pending export queue
	private class PendingExport
	{
		public string atomName;
		public string bvhContent;
	}
	private List<PendingExport> pendingExports = new List<PendingExport>();
	private int currentExportIndex = 0;

	private void ShowNextSaveDialog()
	{
		if (currentExportIndex >= pendingExports.Count)
		{
			SuperController.LogMessage("[BVH] All " + pendingExports.Count + " file(s) saved!");
			pendingExports.Clear();
			currentExportIndex = 0;
			return;
		}

		var export = pendingExports[currentExportIndex];
		string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
		string suggestedName = timestamp + "_" + export.atomName;

		SuperController.LogMessage("[BVH] Showing save dialog for " + export.atomName + " (" + (currentExportIndex + 1) + "/" + pendingExports.Count + ")...");

		// Use VAM's fileBrowserUI for save
		var fileBrowserUI = SuperController.singleton.fileBrowserUI;
		fileBrowserUI.SetTitle("Save BVH - " + export.atomName);
		fileBrowserUI.fileRemovePrefix = null;
		fileBrowserUI.hideExtension = false;
		fileBrowserUI.keepOpen = false;
		fileBrowserUI.fileFormat = "bvh";
		fileBrowserUI.defaultPath = SuperController.singleton.savesDir;
		fileBrowserUI.showDirs = true;
		fileBrowserUI.shortCuts = null;
		fileBrowserUI.browseVarFilesAsDirectories = false;
		fileBrowserUI.SetTextEntry(true);
		fileBrowserUI.Show(OnBVHSavePathSelected);
		fileBrowserUI.fileEntryField.text = suggestedName;
		fileBrowserUI.ActivateFileNameField();
	}

	private void OnBVHSavePathSelected(string path)
	{
		if (string.IsNullOrEmpty(path))
		{
			SuperController.LogMessage("[BVH] Save cancelled for " + pendingExports[currentExportIndex].atomName);
			currentExportIndex++;
			ShowNextSaveDialog();
			return;
		}

		try
		{
			var export = pendingExports[currentExportIndex];

			// Ensure .bvh extension
			if (!path.ToLower().EndsWith(".bvh"))
				path += ".bvh";

			// Write BVH file directly using FileManagerSecure
			FileManagerSecure.WriteAllText(path, export.bvhContent);

			SuperController.LogMessage("[BVH] Saved: " + path);

			currentExportIndex++;
			ShowNextSaveDialog();
		}
		catch (Exception e)
		{
			SuperController.LogError("[BVH] ERROR saving: " + e.Message);
			currentExportIndex++;
			ShowNextSaveDialog();
		}
	}

	/// <summary>
	/// FixedUpdate hook for export frame capture
	/// This needs to be called from the main FixedUpdate
	/// </summary>
	private int exportDebugCounter = 0;

	private void ExportFixedUpdate()
	{
		if (!isExporting) return;

		exportElapsed += Time.fixedDeltaTime;

		// Debug: log every 100 frames
		exportDebugCounter++;
		if (exportDebugCounter % 100 == 1)
		{
			int framesSoFar = bvhExportData.Count > 0 ? bvhExportData.Values.First().frameCount : 0;
			SuperController.LogMessage("[BVH] Debug: elapsed=" + exportElapsed.ToString("F2") + "s, frames=" + framesSoFar + ", animLength=" + exportAnimationLength.ToString("F2"));
		}

		// Fixed grid. A tick that passes several points writes the current pose
		// once per point, so the frame count has no gaps. Each sample can be
		// up to one physics tick late.
		while (exportSampleIndex < exportTargetFrames && exportElapsed >= exportNextSampleTime)
		{
			AddExportFrame();
			exportNextSampleTime += exportFrameInterval;
			exportSampleIndex++;
		}

		// Check if animation playback is complete (using our stored animation length)
		if (exportElapsed >= exportAnimationLength)
		{
			SuperController.LogMessage("[BVH] Playback complete, finalizing...");
			StopExport();
			return;
		}
	}

	/// <summary>
	/// Helper: Find Timeline plugin on the containing atom
	/// Returns the JSONStorable for Timeline, or null if not found
	/// </summary>
	private JSONStorable FindTimelinePlugin()
	{
		// Search through all storables on this atom for one that has the "Play" action
		// This is how Timeline exposes its controls
		foreach (string id in containingAtom.GetStorableIDs())
		{
			JSONStorable storable = containingAtom.GetStorableByID(id);
			if (storable != null && storable.IsAction("Play"))
			{
				// Additional check - Timeline also has "Stop" action
				if (storable.IsAction("Stop"))
				{
					return storable;
				}
			}
		}
		return null;
	}

	// Bake from Timeline
	private bool isBakingFromTimeline = false;
	private JSONStorable timelineStorable = null;

	/// <summary>
	/// Bake animation from Timeline into VaM's motion system.
	/// This mirrors Timeline's "Bake animation (arm & record)" functionality
	/// </summary>
	private void TestBakeFromTimeline()
	{
		SuperController.LogMessage("[BVH] Starting...");

		if (isBakingFromTimeline)
		{
			SuperController.LogMessage("[BVH] Already baking, stopping...");
			StopBakeFromTimeline();
			return;
		}

		try
		{
			// Find Timeline plugin
			timelineStorable = FindTimelinePlugin();
			if (timelineStorable == null)
			{
				SuperController.LogError("[BVH] FAILED - Timeline plugin not found on this atom");
				return;
			}

			// Disable autoPlay and loop on VAM's motion animation master BEFORE baking
			var mam = SuperController.singleton.motionAnimationMaster;
			mam.autoPlay = false;
			mam.loop = false;
			SuperController.LogMessage("[BVH] Disabled autoPlay and loop on MotionAnimationMaster");

			// Arm all controllers for record on ALL Person atoms
			int armedCount = 0;
			int personCount = 0;
			var allAtoms = SuperController.singleton.GetAtoms();
			SuperController.LogMessage("[BVH] Found " + allAtoms.Count + " total atoms in scene");

			foreach (var atom in allAtoms)
			{
				if (atom.type != "Person")
					continue;

				personCount++;
				SuperController.LogMessage("[BVH] Found Person atom: " + atom.name);

				foreach (var mac in atom.motionAnimationControls)
				{
					// Skip hair tools like our existing Bake() does
					if (mac.name.Contains("hairTool") || mac.name.Contains("hairScalpMask"))
						continue;

					mac.armedForRecord = true;
					armedCount++;
				}
			}
			SuperController.LogMessage("[BVH] Armed " + armedCount + " controllers on " + personCount + " Person atom(s)");

			// Start VAM recording
			mam.autoRecordStop = false;
			SuperController.LogMessage("[BVH] Starting VAM motion recording...");
			mam.StartRecord();

			// Start Timeline playback - use Play Current Clip to play the selected animation
			// Try both formats - with and without spaces
			JSONStorableAction playAction = timelineStorable.GetAction("Play Current Clip");
			if (playAction == null)
			{
				playAction = timelineStorable.GetAction("PlayCurrentClip");
			}
			if (playAction == null)
			{
				// Fallback to regular Play if PlayCurrentClip not available
				SuperController.LogMessage("[BVH] 'Play Current Clip' not found, trying 'Play'...");
				playAction = timelineStorable.GetAction("Play");
			}
			else
			{
				SuperController.LogMessage("[BVH] Found 'Play Current Clip' action");
			}

			if (playAction == null)
			{
				SuperController.LogError("[BVH] FAILED - No play action found");
				mam.StopRecord();
				return;
			}

			SuperController.LogMessage("[BVH] Starting Timeline playback (current clip)...");
			playAction.actionCallback();

			// Set state and start monitoring
			isBakingFromTimeline = true;
			StartCoroutine(MonitorBakeFromTimeline());
		}
		catch (Exception e)
		{
			SuperController.LogError("[BVH] ERROR - " + e.Message);
			isBakingFromTimeline = false;
		}
	}

	/// <summary>
	/// Coroutine to monitor Timeline playback and stop when complete
	/// </summary>
	private IEnumerator MonitorBakeFromTimeline()
	{
		SuperController.LogMessage("[BVH] Monitoring Timeline playback...");

		// Get the Is Playing bool
		JSONStorableBool isPlayingBool = timelineStorable.GetBoolJSONParam("Is Playing");

		if (isPlayingBool == null)
		{
			SuperController.LogMessage("[BVH] WARNING - Could not get 'Is Playing' param, using timeout fallback");
			// Fallback: wait for a fixed duration
			yield return new WaitForSeconds(10f);
		}
		else
		{
			// Wait for Timeline to stop playing
			float timeout = 60f; // Max 60 seconds
			float elapsed = 0f;

			while (isPlayingBool.val && elapsed < timeout)
			{
				elapsed += Time.deltaTime;
				yield return null;
			}

			if (elapsed >= timeout)
			{
				SuperController.LogError("[BVH] WARNING - Timeout reached after " + timeout + "s");
			}
			else
			{
				SuperController.LogMessage("[BVH] Timeline playback completed after " + elapsed.ToString("F2") + "s");
			}
		}

		// Add delay to let physics settle before resetting
		SuperController.LogMessage("[BVH] Waiting for physics to settle...");
		yield return new WaitForSeconds(0.5f);

		StopBakeFromTimeline();
	}

	/// <summary>
	/// Stop baking and report results
	/// </summary>
	private void StopBakeFromTimeline()
	{
		if (!isBakingFromTimeline)
			return;

		isBakingFromTimeline = false;

		try
		{
			// Stop VAM recording
			var mam = SuperController.singleton.motionAnimationMaster;
			mam.StopRecord();
			SuperController.LogMessage("[BVH] VAM recording stopped");

			// Stop Timeline playback (just stop, don't reset - preserves current animation selection)
			if (timelineStorable != null)
			{
				JSONStorableAction stopAction = timelineStorable.GetAction("Stop");
				if (stopAction != null)
				{
					stopAction.actionCallback();
					SuperController.LogMessage("[BVH] Timeline stopped");
				}
			}

			// Reset VAM's motion animation to t=0 using CoreControl's ResetAnimation
			// This doesn't affect Timeline's animation selection
			mam.ResetAnimation();
			SuperController.LogMessage("[BVH] VAM motion animation reset to t=0");

			// Report what was recorded
			SuperController.LogMessage("[BVH] SUCCESS - Bake complete!");
		}
		catch (Exception e)
		{
			SuperController.LogError("[BVH] ERROR during stop - " + e.Message);
		}

		timelineStorable = null;
	}
}

public class BvhTransform {
	public BvhBone bone;
	public Vector3 position;
	public Quaternion rotation;
}

// enums are not allowed in scripts (they crash VaM)
public class RotationOrder {
    public const int XYZ = 0, XZY = 1;
    public const int YXZ = 2, YZX = 3;
    public const int ZXY = 4, ZYX = 5;
}

public class BvhBone {
	public string name;
	public BvhBone parent;
	public bool hasPosition, hasRotation;
	public int frameOffset;
	public Vector3 offset, posZero = Vector3.zero;
    public bool isHipBone = false;
    public int rotationOrder = RotationOrder.ZXY;

}

public class BvhFile {
    string[] raw;
	int posMotion;
	public BvhBone[] bones;
	float[][] frames;
	public int nFrames;
    public float frameTime;
    public string path;
    public bool isTranslationLocal;

	public BvhFile(string _path) {
        path = _path;
		Load(path);
	}

	public void Load(string path) {
        char[] delims = { '\r', '\n' };
        var raw = SuperController.singleton.ReadFileIntoString(path).Split(delims, System.StringSplitOptions.RemoveEmptyEntries);
		bones = ReadHierarchy(raw);
		frames = ReadMotion(raw);
        frameTime = ReadFrameTime(raw);
		nFrames = frames.Length;
        isTranslationLocal = IsEstimatedLocalTranslation();
        ReadZeroPos();
	}

    void ReadZeroPos() {
        if(nFrames > 0) {
            foreach(var tf in ReadFrame(0)) {
                if(tf.bone.hasPosition)
                    tf.bone.posZero = tf.position;
            }
        }
    }

    bool IsEstimatedLocalTranslation() {
        BvhBone hip = null;
        foreach(var bone in bones)
            if(bone.isHipBone)
                hip = bone;
        if(hip == null)
            return true;    // best estimate without a hip bone
        var index = hip.frameOffset + 1;
        // Use hip 'y' to estimate the translation mode (local or "absolute")
        float sum = 0;
        for(var i = 0; i < nFrames; i++) {
    		var data = frames[i];
            sum += data[index];
        }
        float average = sum / nFrames;
        float absScore = Mathf.Abs(hip.offset.y - average);    // absolute will have average close to offset
        float locScore = Mathf.Abs(average);    // lowest score wins
        return locScore < absScore;
    }


    float ReadFrameTime(string[] lines) {
        foreach(var line in lines) {
            if(line.StartsWith("Frame Time:")) {
                var parts = line.Split(':');
                return float.Parse(parts[1]);
            }
        }
        return (1f / 30);   // default to 30 FPS
    }

    int GetRotationOrder(string c1, string c2, string c3) {
        c1 = c1.ToLower().Substring(0, 1); c2 = c2.ToLower().Substring(0, 1); c3 = c3.ToLower().Substring(0, 1);
        if(c1 == "x" && c2 == "y" && c3 == "z") return RotationOrder.XYZ;
        if(c1 == "x" && c2 == "z" && c3 == "y") return RotationOrder.XZY;
        if(c1 == "y" && c2 == "x" && c3 == "z") return RotationOrder.YXZ;
        if(c1 == "y" && c2 == "z" && c3 == "x") return RotationOrder.YZX;
        if(c1 == "z" && c2 == "x" && c3 == "y") return RotationOrder.ZXY;
        if(c1 == "z" && c2 == "y" && c3 == "x") return RotationOrder.ZYX;
        return RotationOrder.ZXY;
    }

	BvhBone[] ReadHierarchy(string[] lines) {
        char[] delims = {' ', '\t'};
        var boneList = new List<BvhBone>();
		BvhBone current = null;
		int frameOffset = 0;
        for(var i = 0; i < lines.Length; i++) {
            if(lines[i] == "MOTION")
				break;
            var parts = lines[i].Split(delims, System.StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length >= 2 && (parts[0] == "JOINT" || parts[0] == "ROOT")) {
				current = new BvhBone();
				current.name = parts[1];
				current.offset = Vector3.zero;
				current.frameOffset = frameOffset;
                if(current.name == "hip")
                    current.isHipBone = true;
                boneList.Add(current);
            }
			if(parts.Length >= 4 && parts[0] == "OFFSET" && current != null)
				current.offset = new Vector3(-float.Parse(parts[1]), float.Parse(parts[2]), float.Parse(parts[3])) * 0.01f;
			if(parts.Length >= 2 && parts[0] == "CHANNELS" && current != null) {
				var nChannels = int.Parse(parts[1]);
				frameOffset += nChannels;
				// XXX: examples may exist that are not covered here (but I think they're rare) -- Found some!
                // We now support 6 channels with X,Y,Zpos in first 3 and any rotation order
                // Or 3 channels with any rotation order
				if(nChannels == 3) {
					current.hasPosition = false;
					current.hasRotation = true;
                    current.rotationOrder = GetRotationOrder(parts[2], parts[3], parts[4]);
				}
				else if(nChannels == 6) {
					current.hasPosition = true;
					current.hasRotation = true;
                    current.rotationOrder = GetRotationOrder(parts[5], parts[6], parts[7]);
				}
				else
                    SuperController.LogError("[BVH] " + string.Format("Unexpect number of channels in BVH Hierarchy {1} {0}", nChannels, current.name));
			}
			if(parts.Length >= 2 && parts[0] == "End" && parts[1] == "Site")
				current = null;
        }
		return boneList.ToArray();
	}

	float[][] ReadMotion(string[] lines) {
        char[] delims = {' ', '\t'};
		var output = new List<float[]>();
		var i = 0;
        for(; i < lines.Length; i++) {
            if(lines[i] == "MOTION")
				break;
		}
		i++;
		for(; i < lines.Length; i++) {
			var raw = lines[i].Split(delims, System.StringSplitOptions.RemoveEmptyEntries);
			if(raw[0].StartsWith("F"))	// Frame Time: and Frames:
				continue;
			var frame = new float[raw.Length];
			for(var j = 0; j < raw.Length; j++)
				frame[j] = float.Parse(raw[j]);
			output.Add(frame);
		}
		return output.ToArray();
	}

	public BvhTransform[] ReadFrame(int frame) {
		var data = frames[frame];
		var ret = new BvhTransform[bones.Length];
		for(var i = 0; i < bones.Length; i++) {
			var tf = new BvhTransform();
			var bone = bones[i];
			tf.bone = bone;
			var offset = bone.frameOffset;
			if(bone.hasPosition) {
				// Use -'ve X to convert RH->LH
				tf.position = new Vector3(-data[offset], data[offset + 1], data[offset + 2]) * 0.01f;
				offset += 3;
			}
            float v1 = data[offset], v2 = data[offset + 1], v3 = data[offset + 2];

            // Build in BVH space, then mirror to Unity space (x, -y, -z, w),
            // the inverse of the exporter's mirror. The import correction that
            // matters is restPoseRotations[bone] * bvhRotation in UpdateModel.

            Quaternion qx, qy, qz;
            Quaternion bvhQuat;

            switch(bone.rotationOrder) {
                case RotationOrder.XYZ:
                    qx = Quaternion.AngleAxis(v1, Vector3.right);
                    qy = Quaternion.AngleAxis(v2, Vector3.up);
                    qz = Quaternion.AngleAxis(v3, Vector3.forward);
                    bvhQuat = qx * qy * qz;
                break;
                case RotationOrder.XZY:
                    qx = Quaternion.AngleAxis(v1, Vector3.right);
                    qy = Quaternion.AngleAxis(v3, Vector3.up);
                    qz = Quaternion.AngleAxis(v2, Vector3.forward);
                    bvhQuat = qx * qz * qy;
                break;
                case RotationOrder.YXZ:
                    qx = Quaternion.AngleAxis(v2, Vector3.right);
                    qy = Quaternion.AngleAxis(v1, Vector3.up);
                    qz = Quaternion.AngleAxis(v3, Vector3.forward);
                    bvhQuat = qy * qx * qz;
                break;
                case RotationOrder.YZX:
                    qx = Quaternion.AngleAxis(v3, Vector3.right);
                    qy = Quaternion.AngleAxis(v1, Vector3.up);
                    qz = Quaternion.AngleAxis(v2, Vector3.forward);
                    bvhQuat = qy * qz * qx;
                break;
                case RotationOrder.ZXY:
                    qx = Quaternion.AngleAxis(v2, Vector3.right);
                    qy = Quaternion.AngleAxis(v3, Vector3.up);
                    qz = Quaternion.AngleAxis(v1, Vector3.forward);
                    bvhQuat = qz * qx * qy;
                break;
                case RotationOrder.ZYX:
                default:
                    qx = Quaternion.AngleAxis(v3, Vector3.right);
                    qy = Quaternion.AngleAxis(v2, Vector3.up);
                    qz = Quaternion.AngleAxis(v1, Vector3.forward);
                    bvhQuat = qz * qy * qx;
                break;
            }

            // Reverse the quaternion mirroring: negate Y and Z components
            // This converts from BVH's right-handed system back to Unity's left-handed system
            tf.rotation = new Quaternion(bvhQuat.x, -bvhQuat.y, -bvhQuat.z, bvhQuat.w);

			ret[i] = tf;
		}
		return ret;
	}

}

}

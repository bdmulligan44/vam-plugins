using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using SimpleJSON;
using UnityEngine;

// Relax and Filter. Filter rebuilds the current Timeline clip onto a grid.
// Relax settles physics at each key and keys the managed controllers.
// Loaded on the person atom whose Timeline it should edit.
public class RelaxAndFilter : MVRScript
{
    private const float SettleSeconds = 0.15f;
    private const float RelaxMoveSeconds = 0.1f;
    private const float RelaxAfterOnSeconds = 0.3f;
    private const float RelaxBetweenStopsSeconds = 1.0f;
    private const int RelaxStopLimit = 60;
    private const int ProbeHardFail = 0;
    private const int ProbeNoRise = 1;
    private const int ProbeProved = 2;
    private const string NothingKeyed = "Nothing was keyed. Select rows in Timeline, or the clip may already be on this grid.";
    private static readonly string[] ControllerCurves = new string[] { "X", "Y", "Z", "RotX", "RotY", "RotZ", "RotW" };

    private JSONStorableStringChooser _gridJSON;
    private JSONStorableStringChooser _targetsJSON;
    private JSONStorableStringChooser _clipJSON;
    private readonly List<ClipChoice> _clipChoices = new List<ClipChoice>();
    private ClipChoice _chosen;
    private bool _clipPrePicked;
    private string _filterLandingJson = "";
    private bool _filterLandingArmed;
    private string _undoSegment = "";
    private string _undoLayer = "";
    private string _undoName = "";
    private string _undoLabel = "";
    private string _relaxUndoSegment = "";
    private string _relaxUndoLayer = "";
    private string _relaxUndoName = "";
    private string _relaxUndoLabel = "";
    private bool _relaxLandingArmed;
    private JSONStorableBool _verifyJSON;
    private JSONStorableString _reminderJSON;
    private JSONStorableString _statusJSON;
    private UIDynamicButton _runButton;

    private JSONStorable _timeline;
    private string _timelineId;
    private readonly Dictionary<string, JSONStorableAction> _bindings = new Dictionary<string, JSONStorableAction>();

    private bool _running;
    private bool _haveBackup;
    private bool _backupThisRun;
    private bool _toggleBackOnFailure;
    private bool _completed;
    private bool _undoAllMode;
    private bool _undoFromCleared;
    private bool _nextFrameIsRegistered;
    private bool _prevFrameIsRegistered;
    private bool _sampleDrift;
    private bool _reachedGrid;
    private int _stepsWalked;
    private bool _countCostLogged;
    private string _error;
    private int _written;
    private int _deleted;
    private int _kPre;
    private int _curveCount;
    private float _startedAt;
    private int _gridMs;
    private int _snapMs;
    private int _lengthMs;
    private string _clipLabel = "";
    private readonly List<string> _animatedControllerNames = new List<string>();

    private readonly List<int> _driftTimes = new List<int>();
    private readonly List<bool> _beforeFilled = new List<bool>();
    private readonly List<bool> _afterFilled = new List<bool>();
    private readonly List<FreeControllerV3> _driftControllers = new List<FreeControllerV3>();
    private readonly List<Vector3> _beforePositions = new List<Vector3>();
    private readonly List<Vector3> _afterPositions = new List<Vector3>();

    private JSONStorableBool _keepHeadJSON;
    private JSONStorableBool _keepHipJSON;
    private JSONStorableBool _keepHandsJSON;
    private JSONStorableBool _keepFeetJSON;
    private JSONStorableBool _keepElbowsJSON;
    private JSONStorableBool _keepKneesJSON;
    private JSONStorableStringChooser _handsStateJSON;
    private JSONStorableStringChooser _feetStateJSON;
    private JSONStorableFloat _settleJSON;
    private JSONStorableBool _allowLongJSON;

    private bool _relaxCompleted;
    private bool _relaxRestoreOnFail;
    private bool _relaxNeedClearSelection;
    private bool _relaxStatesCaptured;
    private bool _relaxHaveBackup;
    private bool _relaxAllowLong;
    private bool _handsComply;
    private bool _feetComply;
    private int _relaxProbeResult;
    private int _relaxStops;
    private string _relaxError;
    private string _relaxClipJson = "";
    private float _relaxSettle;
    private readonly List<JSONStorable> _relaxManaged = new List<JSONStorable>();
    private readonly List<string> _relaxNames = new List<string>();
    private readonly List<string> _relaxRole = new List<string>();
    private readonly List<string> _relaxSavedPos = new List<string>();
    private readonly List<string> _relaxSavedRot = new List<string>();
    private readonly List<Vector3> _relaxBeforePos = new List<Vector3>();
    private readonly List<Vector3> _relaxAfterPos = new List<Vector3>();
    private readonly List<bool> _relaxBeforeOk = new List<bool>();
    private readonly List<bool> _relaxAfterOk = new List<bool>();
    private readonly Dictionary<int, bool> _relaxTimes = new Dictionary<int, bool>();

    public override void Init()
    {
        try
        {
            pluginLabelJSON.val = "Relax and Filter";

            CreateTextField(new JSONStorableString(
                "header",
                "<b>Relax and Filter</b>\nKeys the current clip onto the grid, then deletes off-grid keys."));

            List<string> clipChoices = new List<string>();
            _clipJSON = new JSONStorableStringChooser("clip", clipChoices, "", "Clip");
            _clipJSON.isStorable = false;
            _clipJSON.isRestorable = false;
            CreateFilterablePopup(_clipJSON);
            UIDynamicButton refreshClipButton = CreateButton("Refresh clips");
            refreshClipButton.button.onClick.AddListener(OnRefreshClips);

            List<string> grids = GridChoices();
            _gridJSON = new JSONStorableStringChooser("grid", grids, "0.5", "Grid");
            CreateScrollablePopup(_gridJSON);

            List<string> modes = new List<string>();
            modes.Add("Selected");
            modes.Add("All");
            _targetsJSON = new JSONStorableStringChooser("targets", modes, "Selected", "Targets");
            _targetsJSON.setCallbackFunction = OnTargetsChanged;
            CreateScrollablePopup(_targetsJSON);

            _reminderJSON = new JSONStorableString("reminder", ReminderFor("Selected"));
            UIDynamicTextField reminderField = CreateTextField(_reminderJSON);
            reminderField.height = 120f;

            _verifyJSON = new JSONStorableBool("Verify (log drift)", true);
            CreateToggle(_verifyJSON);

            _runButton = CreateButton("Run");
            _runButton.button.onClick.AddListener(OnRun);

            UIDynamicButton undoButton = CreateButton("Undo last run");
            undoButton.button.onClick.AddListener(OnUndo);

            JSONStorableString relaxHeader = new JSONStorableString(
                "relaxHeader",
                "<b>Relax</b>\nTicked groups stay On. Hands and feet can use Comply when that group is ticked. Every other controller in this clip goes Off, settles, then every managed controller is keyed.");
            UIDynamicTextField relaxHeaderField = CreateTextField(relaxHeader);
            relaxHeaderField.height = 150f;

            _keepHeadJSON = new JSONStorableBool("Keep Head On", true);
            CreateToggle(_keepHeadJSON);
            _keepHipJSON = new JSONStorableBool("Keep Hip On", true);
            CreateToggle(_keepHipJSON);
            _keepHandsJSON = new JSONStorableBool("Keep Hands On", true);
            CreateToggle(_keepHandsJSON);
            _keepFeetJSON = new JSONStorableBool("Keep Feet On", true);
            CreateToggle(_keepFeetJSON);
            _keepElbowsJSON = new JSONStorableBool("Keep Elbows On", false);
            CreateToggle(_keepElbowsJSON);
            _keepKneesJSON = new JSONStorableBool("Keep Knees On", false);
            CreateToggle(_keepKneesJSON);

            List<string> handStates = new List<string>();
            handStates.Add("On");
            handStates.Add("Comply");
            _handsStateJSON = new JSONStorableStringChooser("Hands state", handStates, "On", "Hands state");
            CreateScrollablePopup(_handsStateJSON);
            List<string> footStates = new List<string>();
            footStates.Add("On");
            footStates.Add("Comply");
            _feetStateJSON = new JSONStorableStringChooser("Feet state", footStates, "On", "Feet state");
            CreateScrollablePopup(_feetStateJSON);

            _settleJSON = new JSONStorableFloat("Settle (s)", 2f, 0f, 30f);
            CreateSlider(_settleJSON);
            _allowLongJSON = new JSONStorableBool("Allow more than 60 stops", false);
            CreateToggle(_allowLongJSON);

            UIDynamicButton relaxButton = CreateButton("Relax");
            relaxButton.button.onClick.AddListener(OnRelax);
            UIDynamicButton relaxUndoButton = CreateButton("Undo relax");
            relaxUndoButton.button.onClick.AddListener(OnRelaxUndo);

            _statusJSON = new JSONStorableString("status", "Not connected.");
            UIDynamicTextField statusField = CreateTextField(_statusJSON);
            statusField.height = 180f;

            Connect();
        }
        catch (Exception e)
        {
            SuperController.LogError("RelaxAndFilter.Init: " + e.Message);
        }
    }

    private void OnTargetsChanged(string mode)
    {
        if (_reminderJSON != null)
        {
            _reminderJSON.val = ReminderFor(mode);
        }
    }

    private bool ReloadClipChoices(out string error)
    {
        error = null;
        if (_clipJSON == null)
        {
            error = "Clip dropdown is missing.";
            return false;
        }
        if (_timeline == null)
        {
            error = "Timeline is missing. Clip list was not read.";
            return false;
        }
        List<ClipChoice> found = new List<ClipChoice>();
        if (!TryCollectClips(found, out error))
        {
            return false;
        }
        AssignClipLabels(found);
        string previous = _clipJSON.val;
        List<string> labels = new List<string>();
        labels.Add("");
        for (int i = 0; i < found.Count; i++)
        {
            labels.Add(found[i].Label);
        }
        _clipChoices.Clear();
        for (int i = 0; i < found.Count; i++)
        {
            _clipChoices.Add(found[i]);
        }
        _clipJSON.choices = labels;
        string keep = "";
        if (!string.IsNullOrEmpty(previous))
        {
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i] == previous)
                {
                    keep = previous;
                    break;
                }
            }
        }
        _clipJSON.valNoCallback = keep;
        return true;
    }

    private bool TryCollectClips(List<ClipChoice> found, out string error)
    {
        error = null;
        try
        {
            JSONNode root = _timeline.GetJSON();
            if (root == null)
            {
                error = "GetJSON returned null.";
                return false;
            }
            JSONClass rootClass = root as JSONClass;
            if (rootClass == null || !rootClass.HasKey("Animation"))
            {
                error = "GetJSON has no Animation.";
                return false;
            }
            JSONClass animation = rootClass["Animation"] as JSONClass;
            if (animation == null || !animation.HasKey("Clips"))
            {
                error = "Animation.Clips is missing.";
                return false;
            }
            JSONArray clips = animation["Clips"] as JSONArray;
            if (clips == null)
            {
                error = "Animation.Clips is missing.";
                return false;
            }
            for (int i = 0; i < clips.Count; i++)
            {
                JSONClass clip = clips[i] as JSONClass;
                if (clip == null)
                {
                    continue;
                }
                ClipChoice choice = new ClipChoice();
                choice.Name = JsonString(clip, "AnimationName");
                choice.Layer = JsonString(clip, "AnimationLayer");
                if (choice.Layer.Length == 0)
                {
                    choice.Layer = "Main";
                }
                choice.Segment = JsonString(clip, "AnimationSegment");
                if (choice.Segment.Length == 0)
                {
                    choice.Segment = "[]";
                }
                choice.HasLength = false;
                choice.LengthMs = 0;
                if (clip.HasKey("AnimationLength"))
                {
                    float length;
                    if (float.TryParse(clip["AnimationLength"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out length))
                    {
                        choice.LengthMs = Mathf.RoundToInt(length * 1000f);
                        choice.HasLength = true;
                    }
                }
                found.Add(choice);
            }
            return true;
        }
        catch (Exception e)
        {
            error = "Clip list failed: " + e.Message;
            return false;
        }
    }

    private static void AssignClipLabels(List<ClipChoice> found)
    {
        for (int i = 0; i < found.Count; i++)
        {
            string baseLabel = ClipMenuLabel(found[i].Segment, found[i].Layer, found[i].Name);
            found[i].BaseLabel = baseLabel;
            int copies = 0;
            for (int j = 0; j < i; j++)
            {
                if (found[j].BaseLabel == baseLabel)
                {
                    copies++;
                }
            }
            if (copies == 0)
            {
                found[i].Label = baseLabel;
            }
            else
            {
                found[i].Label = baseLabel + " #" + (copies + 1).ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    private static string ClipMenuLabel(string segment, string layer, string name)
    {
        if (segment == "[]")
        {
            return layer + " / " + name;
        }
        return segment + " / " + layer + " / " + name;
    }

    private ClipChoice FindClipChoice(string label)
    {
        if (string.IsNullOrEmpty(label))
        {
            return null;
        }
        for (int i = 0; i < _clipChoices.Count; i++)
        {
            if (_clipChoices[i].Label == label)
            {
                return _clipChoices[i];
            }
        }
        return null;
    }

    private ClipChoice FindClipIdentity(string segment, string layer, string name)
    {
        for (int i = 0; i < _clipChoices.Count; i++)
        {
            ClipChoice choice = _clipChoices[i];
            if (choice.Segment == segment && choice.Layer == layer && choice.Name == name)
            {
                return choice;
            }
        }
        return null;
    }

    private void OnRefreshClips()
    {
        if (_running)
        {
            SetStatus("Run in progress. Refresh is ignored until it finishes.");
            return;
        }
        if (!EnsureTimeline())
        {
            SetStatus("Timeline not found on this atom. Clip list was not refreshed.");
            return;
        }
        string clipError;
        if (!ReloadClipChoices(out clipError))
        {
            Log(clipError);
            SetStatus(clipError);
            return;
        }
        Log("Clip dropdown: " + _clipChoices.Count + " clips.");
        if (string.IsNullOrEmpty(_clipJSON.val))
        {
            SetStatus("Clip list refreshed. The pick was cleared.");
            return;
        }
        SetStatus("Clip list refreshed. " + _clipJSON.val);
    }

    private void PrePickClip()
    {
        _clipPrePicked = false;
        if (_clipJSON == null)
        {
            return;
        }
        float playhead;
        float max;
        if (!TryReadScrubberRaw(out playhead, out max))
        {
            _clipJSON.valNoCallback = "";
            Log("Clip dropdown left blank. Scrubber is missing.");
            return;
        }
        int maxMs = Mathf.RoundToInt(max * 1000f);
        int match = -1;
        int count = 0;
        for (int i = 0; i < _clipChoices.Count; i++)
        {
            if (!_clipChoices[i].HasLength)
            {
                continue;
            }
            if (LengthDelta(_clipChoices[i].LengthMs, maxMs) <= 1)
            {
                count++;
                match = i;
            }
        }
        if (count == 1)
        {
            _clipJSON.valNoCallback = _clipChoices[match].Label;
            _clipPrePicked = true;
            Log("Clip pre-picked: " + _clipChoices[match].Label + ".");
            return;
        }
        _clipJSON.valNoCallback = "";
        if (count > 1)
        {
            Log("Clip dropdown left blank. " + count + " clips are within 1ms of Scrubber.max.");
            return;
        }
        Log("Clip dropdown left blank.");
    }

    private bool BlockIfPlaying()
    {
        JSONStorableBool playing = _timeline.GetBoolJSONParam("Is Playing");
        if (playing == null)
        {
            _error = "No Is Playing param. Nothing was changed.";
            return true;
        }
        if (playing.val)
        {
            _error = "Timeline is playing. Stop it before selecting a clip. Nothing was changed.";
            return true;
        }
        return false;
    }

    private IEnumerator SelectDropdownClip(bool warnSelection)
    {
        _error = null;
        _chosen = null;
        string clipError;
        if (!ReloadClipChoices(out clipError))
        {
            _error = clipError;
            yield break;
        }
        if (BlockIfPlaying())
        {
            yield break;
        }
        ClipChoice choice = FindClipChoice(_clipJSON == null ? "" : _clipJSON.val);
        if (choice == null)
        {
            _error = "Pick the clip to work on.";
            yield break;
        }
        yield return StartCoroutine(SwitchToChoice(choice, warnSelection));
        if (_error == null && _chosen != null)
        {
            Log("Clip " + _chosen.Label + " (picked).");
        }
    }

    private IEnumerator SelectStoredClip(string segment, string layer, string name, string label)
    {
        _error = null;
        _chosen = null;
        string clipError;
        if (!ReloadClipChoices(out clipError))
        {
            _error = clipError;
            yield break;
        }
        if (BlockIfPlaying())
        {
            yield break;
        }
        ClipChoice choice = FindClipIdentity(segment, layer, name);
        if (choice == null)
        {
            _error = "Backup was for " + label + ", which is gone.";
            yield break;
        }
        yield return StartCoroutine(SwitchToChoice(choice, false));
    }

    private IEnumerator SwitchToChoice(ClipChoice choice, bool warnSelection)
    {
        if (choice == null || choice.Name.Length == 0)
        {
            _error = "Pick the clip to work on.";
            yield break;
        }
        if (CountClipName(choice.Name) > 1)
        {
            _error = "Clip name '" + choice.Name + "' is used in more than one segment or layer. Rename it in Timeline so each name is unique.";
            yield break;
        }
        float beforePlay;
        float beforeMax;
        if (!TryReadScrubberRaw(out beforePlay, out beforeMax))
        {
            _error = "Scrubber is missing. Nothing was changed.";
            yield break;
        }
        int beforeMaxMs = Mathf.RoundToInt(beforeMax * 1000f);
        JSONStorableStringChooser animation = _timeline.GetStringChooserJSONParam("Animation");
        if (animation == null)
        {
            _error = "Animation chooser is missing. Nothing was changed.";
            yield break;
        }
        string setError = null;
        try
        {
            animation.val = choice.Name;
        }
        catch (Exception e)
        {
            setError = e.Message;
            SuperController.LogError("RelaxAndFilter select: " + e.Message);
        }
        if (setError != null)
        {
            _error = "Timeline did not switch to " + choice.Label + ". " + setError;
            yield break;
        }
        float deadline = Time.realtimeSinceStartup + 0.5f;
        yield return null;
        float afterPlay;
        float afterMax;
        if (!TryReadScrubberRaw(out afterPlay, out afterMax))
        {
            _error = "Timeline did not switch to " + choice.Label + ".";
            yield break;
        }
        int afterMaxMs = Mathf.RoundToInt(afterMax * 1000f);
        while ((!choice.HasLength || LengthDelta(afterMaxMs, choice.LengthMs) > 1) && Time.realtimeSinceStartup < deadline)
        {
            yield return null;
            if (!TryReadScrubberRaw(out afterPlay, out afterMax))
            {
                break;
            }
            afterMaxMs = Mathf.RoundToInt(afterMax * 1000f);
        }
        if (!choice.HasLength || LengthDelta(afterMaxMs, choice.LengthMs) > 1)
        {
            _error = "Timeline did not switch to " + choice.Label + ".";
            yield break;
        }
        int others = CountOtherSameLength(choice);
        if (others > 0)
        {
            Log("Length shared with " + others + " other clips; switch assumed (chooser proven by probe).");
        }
        if (warnSelection && (LengthDelta(beforeMaxMs, afterMaxMs) > 1 || !_clipPrePicked))
        {
            Log("Clip switched. Check the Timeline selection.");
        }
        _chosen = choice;
    }

    private int CountClipName(string name)
    {
        int count = 0;
        for (int i = 0; i < _clipChoices.Count; i++)
        {
            if (_clipChoices[i].Name == name)
            {
                count++;
            }
        }
        return count;
    }

    private int CountOtherSameLength(ClipChoice choice)
    {
        int count = 0;
        if (choice == null || !choice.HasLength)
        {
            return 0;
        }
        for (int i = 0; i < _clipChoices.Count; i++)
        {
            ClipChoice other = _clipChoices[i];
            if (other == choice || !other.HasLength)
            {
                continue;
            }
            if (LengthDelta(other.LengthMs, choice.LengthMs) <= 1)
            {
                count++;
            }
        }
        return count;
    }

    private void RememberFilterClip(ClipChoice choice)
    {
        if (choice == null)
        {
            return;
        }
        _undoSegment = choice.Segment;
        _undoLayer = choice.Layer;
        _undoName = choice.Name;
        _undoLabel = choice.Label;
    }

    private void RememberRelaxClip(ClipChoice choice)
    {
        if (choice == null)
        {
            return;
        }
        _relaxUndoSegment = choice.Segment;
        _relaxUndoLayer = choice.Layer;
        _relaxUndoName = choice.Name;
        _relaxUndoLabel = choice.Label;
    }

    private void ApplyLandingCheck(string before, string label, bool reselectAll)
    {
        if (string.IsNullOrEmpty(before) || _chosen == null)
        {
            return;
        }
        string savedError = _error;
        string savedRelax = _relaxError;
        string now;
        bool copied = TryCopyClipJson(out now);
        _error = savedError;
        _relaxError = savedRelax;
        if (!copied)
        {
            Log("Landing check could not read " + label + ".");
            return;
        }
        if (now != before)
        {
            return;
        }
        bool reselected = false;
        if (reselectAll)
        {
            reselected = CallBinding("Toggle_SelectAllTargets");
            if (!reselected)
            {
                Log("Landing check could not select targets before restore.");
            }
        }
        string message = "No change on " + label + ". That's expected if it was already on the grid. Restore ran as a precaution.";
        Log(message);
        if (!CallBinding("RestoreBackup"))
        {
            Log("Landing restore failed.");
        }
        else
        {
            SetStatus(message);
        }
        if (reselected)
        {
            if (!CallBinding("Toggle_SelectAllTargets"))
            {
                Log("Landing check left every target selected.");
            }
        }
    }

    private bool TryReadScrubberRaw(out float playhead, out float max)
    {
        playhead = 0f;
        max = 0f;
        if (_timeline == null)
        {
            return false;
        }
        JSONStorableFloat scrubber = _timeline.GetFloatJSONParam("Scrubber");
        if (scrubber == null)
        {
            return false;
        }
        playhead = scrubber.val;
        max = scrubber.max;
        return true;
    }

    private static int LengthDelta(int a, int b)
    {
        int delta = a - b;
        if (delta < 0)
        {
            delta = -delta;
        }
        return delta;
    }

    private void OnRun()
    {
        if (_running)
        {
            SetStatus("Run already in progress.");
            return;
        }
        _running = true;
        if (_runButton != null && _runButton.button != null)
        {
            _runButton.button.interactable = false;
        }
        StartCoroutine(RunRoutine());
    }

    private void OnUndo()
    {
        if (_running)
        {
            SetStatus("Run in progress. Undo is ignored until it finishes.");
            return;
        }
        if (!_haveBackup)
        {
            SetStatus("No backup yet. Run once, then Undo restores that backup.");
            return;
        }
        _running = true;
        StartCoroutine(UndoRoutine());
    }

    private IEnumerator UndoRoutine()
    {
        _error = null;
        if (!EnsureTimeline())
        {
            SetStatus("Timeline not found on this atom. Undo did not run.");
            _running = false;
            yield break;
        }
        if (!LoadBindings())
        {
            SetStatus(_error == null ? "Timeline actions are missing. Undo did not run." : _error);
            _running = false;
            yield break;
        }
        yield return StartCoroutine(SelectStoredClip(_undoSegment, _undoLayer, _undoName, _undoLabel));
        if (_error != null)
        {
            SetStatus(_error);
            _running = false;
            yield break;
        }
        if (_undoAllMode && _undoFromCleared)
        {
            if (!CallBinding("Toggle_SelectAllTargets"))
            {
                SetStatus("Undo failed. Could not select all targets.");
                _running = false;
                yield break;
            }
        }
        if (!CallBinding("RestoreBackup"))
        {
            if (_undoAllMode && _undoFromCleared)
            {
                CallBinding("Toggle_SelectAllTargets");
            }
            SetStatus("Undo failed. RestoreBackup did not run.");
            _running = false;
            yield break;
        }
        if (_undoAllMode && _undoFromCleared)
        {
            if (!CallBinding("Toggle_SelectAllTargets"))
            {
                SetStatus("Undo restored the backup, but clearing the selection failed.");
            }
        }
        int found;
        if (!CountClipKeys(out found))
        {
            Log("Undo restored the backup. Key count failed: " + _error);
            SetStatus("Undo restored the backup. Key count failed.");
            _running = false;
            yield break;
        }
        if (found == _kPre)
        {
            Log("Undo verified (" + _kPre + " keys).");
            SetStatus("Undo verified (" + _kPre + " keys).");
        }
        else
        {
            string msg = "Undo incomplete: expected " + _kPre + " keys, found " + found + ". Select the same rows as the run and press Undo again.";
            Log(msg);
            SetStatus(msg);
        }
        _running = false;
    }

    private IEnumerator RunRoutine()
    {
        _error = null;
        _written = 0;
        _deleted = 0;
        _stepsWalked = 0;
        _sampleDrift = false;
        _backupThisRun = false;
        _toggleBackOnFailure = false;
        _completed = false;
        _filterLandingArmed = false;
        _filterLandingJson = "";
        _chosen = null;
        _startedAt = Time.realtimeSinceStartup;
        bool failed = true;
        try
        {
            yield return StartCoroutine(RunBody());
            failed = !_completed || _error != null;
        }
        finally
        {
            if (_filterLandingArmed && !failed)
            {
                string landingLabel = _chosen != null ? _chosen.Label : _undoLabel;
                ApplyLandingCheck(_filterLandingJson, landingLabel, _completed && _undoFromCleared);
            }
            _filterLandingArmed = false;
            if (failed)
            {
                if (_error == null)
                {
                    _error = "Run stopped unexpectedly.";
                }
                FinishFailure();
            }
            _running = false;
            if (_runButton != null && _runButton.button != null)
            {
                _runButton.button.interactable = true;
            }
        }
    }

    private void FinishFailure()
    {
        string tail = "";
        if (_backupThisRun)
        {
            if (CallBinding("RestoreBackup"))
            {
                tail = " Backup restored.";
                _haveBackup = false;
            }
            else
            {
                tail = " Backup restore failed.";
            }
            _backupThisRun = false;
        }
        if (_toggleBackOnFailure)
        {
            if (CallBinding("Toggle_SelectAllTargets"))
            {
                _toggleBackOnFailure = false;
                if (_haveBackup && _undoAllMode)
                {
                    _undoFromCleared = true;
                }
                tail += " Selection toggled back.";
            }
            else
            {
                tail += " Selection was left changed.";
            }
        }
        Log(_error + tail);
        if (_error == NothingKeyed)
        {
            SetStatus(_error);
        }
        else
        {
            SetStatus(_error + tail);
        }
    }

    private IEnumerator RunBody()
    {
        SetStatus("Connecting...");
        if (!EnsureTimeline())
        {
            if (_error == null)
            {
                _error = "Timeline not found on this atom.";
            }
            yield break;
        }
        if (!LoadBindings())
        {
            yield break;
        }

        bool locked;
        if (!TryReadOptions(out _snapMs, out locked))
        {
            yield break;
        }
        if (locked)
        {
            _error = "Timeline is locked. Unlock it, then Run again.";
            yield break;
        }
        if (_snapMs <= 0)
        {
            _error = "Snap is " + _snapMs + "ms. Run needs a Snap above 0.";
            yield break;
        }

        string chosen = _gridJSON.val;
        _gridMs = GridChoiceMs(chosen);
        if (_gridMs <= 0)
        {
            _error = "Grid \"" + chosen + "\" is not one of 0.1, 0.2, 0.5, 1.0.";
            yield break;
        }
        if (_gridMs % _snapMs != 0)
        {
            _error = "Grid " + _gridMs + "ms is not a multiple of Snap " + _snapMs + "ms. Pick a grid the popup offers.";
            RefreshGridChoices(_snapMs);
            yield break;
        }
        RefreshGridChoices(_snapMs);

        bool allMode = _targetsJSON.val == "All";
        yield return StartCoroutine(SelectDropdownClip(!allMode));
        if (_error != null)
        {
            yield break;
        }
        if (!TryReadLength())
        {
            yield break;
        }

        bool verify = _verifyJSON != null && _verifyJSON.val;
        Log(string.Format(
            "Run grid {0}ms {1}. Snap {2}ms. Length {3}ms. Verify {4}.",
            _gridMs,
            allMode ? "All" : "Selected",
            _snapMs,
            _lengthMs,
            verify ? "on" : "off"));
        if (!allMode)
        {
            Log("Selected mode keys the rows selected in Timeline. If the grid adds no keys, the run stops before Phase 2.");
        }

        int firstMs = _gridMs;
        if (!(firstMs < _lengthMs - 1))
        {
            _error = "Clip is shorter than one grid step. Nothing to key.";
            yield break;
        }

        if (!TryCopyClipJson(out _filterLandingJson))
        {
            if (_error == null)
            {
                _error = "Could not copy the clip before the backup.";
            }
            yield break;
        }

        if (allMode)
        {
            if (!CallBinding("Toggle_SelectAllTargets"))
            {
                _error = "Could not select all targets.";
                yield break;
            }
            _toggleBackOnFailure = true;
            Log("All mode: toggled select-all.");
            yield return null;
        }

        if (!TakeBackupForRun(allMode))
        {
            yield break;
        }
        _filterLandingArmed = true;
        RememberFilterClip(_chosen);

        int k0;
        if (!CountClipKeys(out k0))
        {
            yield break;
        }
        _kPre = k0;
        Log("Keys pre-run: " + k0 + ". Clip " + _clipLabel + ". Controllers " + _animatedControllerNames.Count + ". Curves " + _curveCount + ".");

        _sampleDrift = false;
        if (verify)
        {
            int matched;
            if (!CaptureControllers(out matched))
            {
                Log("Drift skipped: none of the clip's controllers are on this atom.");
            }
            else
            {
                _sampleDrift = true;
                PrepareDriftSlots();
                Log("Drift uses " + matched + " of " + _animatedControllerNames.Count + " clip controllers.");
            }
        }

        yield return StartCoroutine(WalkPhase1(allMode));
        if (_error != null)
        {
            yield break;
        }

        int kAfterPhase1;
        if (!CountClipKeys(out kAfterPhase1))
        {
            yield break;
        }
        _written = kAfterPhase1 - _kPre;
        Log("Keys after phase 1: " + kAfterPhase1 + ". Wrote " + _written + ".");

        yield return StartCoroutine(Phase2());
        if (_error != null)
        {
            yield break;
        }
        _backupThisRun = false;

        int kAfterPhase2;
        if (!CountClipKeys(out kAfterPhase2))
        {
            Log("Keys after phase 2: count failed. " + _error);
            _error = null;
        }
        else
        {
            int slots = GridSlotCount();
            int expected = _curveCount * slots;
            Log("Keys after phase 2: " + kAfterPhase2 + ". Expected about " + expected + " if all " + _curveCount + " curves use " + slots + " slots (0, grid, end).");
        }

        if (_sampleDrift)
        {
            LogDrift();
        }

        if (_toggleBackOnFailure)
        {
            if (!CallBinding("Toggle_SelectAllTargets"))
            {
                _error = "The filter finished, but clearing the selection failed.";
                yield break;
            }
            _toggleBackOnFailure = false;
            _undoFromCleared = true;
            yield return null;
        }

        float elapsed = Time.realtimeSinceStartup - _startedAt;
        string summary = string.Format(
            CultureInfo.InvariantCulture,
            "Done. Grid {0}ms, {1}. Wrote {2}, deleted {3}, {4:F1}s. Snap {5}ms. Length {6}ms. Walked {7} steps of {5}ms.",
            _gridMs,
            allMode ? "All" : "Selected",
            _written,
            _deleted,
            elapsed,
            _snapMs,
            _lengthMs,
            _stepsWalked);
        if (_lengthMs % _gridMs != 0)
        {
            summary += " Clip length is not on the grid, so the end key stays off-grid.";
        }
        Log(summary);
        SetStatus(summary);
        _completed = true;
    }

    private IEnumerator WalkPhase1(bool allMode)
    {
        int here;
        if (!TryReadScrubberMs(out here))
        {
            _error = "Scrubber missing before the lead-in.";
            yield break;
        }
        Log("Walk step " + _snapMs + "ms. Lead-in from " + FormatMs(here) + ".");
        yield return StartCoroutine(LeadIn(here));
        if (_error != null)
        {
            yield break;
        }

        if (_sampleDrift)
        {
            yield return StartCoroutine(SettleAndRecord(_beforePositions, _beforeFilled, 0, "Drift before"));
            if (_error != null)
            {
                yield break;
            }
        }

        int total = CountPhase1Steps();
        Log("Phase 1 start. " + total + " grid keys. Step " + _snapMs + "ms.");
        yield return StartCoroutine(WalkGridAdds("Phase 1"));
        if (_error != null)
        {
            yield break;
        }
        if (!_reachedGrid)
        {
            _error = "The walk never reached a grid time.";
            yield break;
        }
        yield return StartCoroutine(ProbeAfterAdds(allMode));
        if (_error != null)
        {
            yield break;
        }
        yield return StartCoroutine(WalkToEnd());
    }

    private IEnumerator WalkGridAdds(string statusLabel)
    {
        _reachedGrid = false;
        int total = CountPhase1Steps();
        int gridIndex = 0;
        int t = _snapMs;
        int guard = 0;
        while (t < _lengthMs)
        {
            guard++;
            if (guard > 100000)
            {
                _error = "Phase 1 stopped after 100000 steps.";
                yield break;
            }
            if (!SetScrubberMs(t))
            {
                _error = "Scrubber failed at " + FormatMs(t) + " during Phase 1.";
                yield break;
            }
            _stepsWalked++;
            yield return null;
            int landed;
            if (!TryReadScrubberMs(out landed))
            {
                _error = "Scrubber missing at " + FormatMs(t) + " during Phase 1.";
                yield break;
            }
            int delta = landed - t;
            if (delta < 0)
            {
                delta = -delta;
            }
            if (delta > 1)
            {
                _error = "Scrubber landed at " + landed + "ms during Phase 1. Asked for " + t + "ms.";
                yield break;
            }
            if (t % _gridMs == 0 && t < _lengthMs - 1)
            {
                _reachedGrid = true;
                gridIndex++;
                SetStatus(statusLabel + ": " + gridIndex + " / " + total + " at " + FormatMs(t));
                yield return new WaitForSecondsRealtime(SettleSeconds);
                if (_sampleDrift)
                {
                    RecordDrift(_beforePositions, _beforeFilled, t);
                }
                if (!CallBinding("Keyframe_Add_AllSelected"))
                {
                    _error = "Add key failed at " + FormatMs(t) + ".";
                    yield break;
                }
                yield return null;
            }
            else if (_stepsWalked % 10 == 0)
            {
                SetStatus(statusLabel + ": " + FormatMs(t));
            }
            t += _snapMs;
        }
    }

    private IEnumerator LeadIn(int hereMs)
    {
        if (hereMs <= 0)
        {
            yield break;
        }
        int dest = (hereMs / _snapMs) * _snapMs;
        if (dest == hereMs)
        {
            dest = hereMs - _snapMs;
        }
        int guard = 0;
        while (dest >= 0)
        {
            guard++;
            if (guard > 100000)
            {
                _error = "Lead-in stopped after 100000 steps.";
                yield break;
            }
            if (!SetScrubberMs(dest))
            {
                _error = "Scrubber failed at " + FormatMs(dest) + " during the lead-in.";
                yield break;
            }
            _stepsWalked++;
            yield return null;
            int landed;
            if (!TryReadScrubberMs(out landed))
            {
                _error = "Scrubber missing during the lead-in.";
                yield break;
            }
            int delta = landed - dest;
            if (delta < 0)
            {
                delta = -delta;
            }
            if (delta > 1)
            {
                _error = "Scrubber landed at " + landed + "ms during the lead-in. Asked for " + dest + "ms.";
                yield break;
            }
            if (dest == 0)
            {
                yield break;
            }
            dest -= _snapMs;
            if (_stepsWalked % 10 == 0)
            {
                SetStatus("Lead-in: " + FormatMs(dest));
            }
        }
    }

    private IEnumerator ProbeAfterAdds(bool allMode)
    {
        int k1;
        if (!CountClipKeys(out k1))
        {
            yield break;
        }
        Log("Keys after probe: " + k1 + ".");
        if (k1 > _kPre)
        {
            yield break;
        }
        if (AlreadyOnGrid(k1))
        {
            Log("Every checked grid time already had a key. Continuing.");
            yield break;
        }
        if (!allMode)
        {
            _error = NothingKeyed;
            yield break;
        }
        if (!CallBinding("Toggle_SelectAllTargets"))
        {
            _error = "Could not toggle selection for the probe retry.";
            yield break;
        }
        yield return null;
        if (!TakeBackupForRun(true))
        {
            yield break;
        }
        Log("All mode: probe added nothing. Toggled select-all again and retook the backup.");
        int kMid;
        if (!CountClipKeys(out kMid))
        {
            yield break;
        }
        _kPre = kMid;
        Log("Keys before probe retry: " + kMid + ".");
        int here;
        if (!TryReadScrubberMs(out here))
        {
            _error = "Scrubber missing before the probe retry.";
            yield break;
        }
        Log("Probe retry. Walking the grid again from " + FormatMs(here) + ".");
        yield return StartCoroutine(LeadIn(here));
        if (_error != null)
        {
            yield break;
        }
        yield return StartCoroutine(WalkGridAdds("Phase 1 retry"));
        if (_error != null)
        {
            yield break;
        }
        if (!_reachedGrid)
        {
            _error = "The walk never reached a grid time.";
            yield break;
        }
        int k2;
        if (!CountClipKeys(out k2))
        {
            yield break;
        }
        Log("Keys after probe retry: " + k2 + ".");
        if (k2 > _kPre)
        {
            yield break;
        }
        if (AlreadyOnGrid(k2))
        {
            Log("Every checked grid time already had a key. Continuing.");
            yield break;
        }
        _error = NothingKeyed;
    }

    private bool AlreadyOnGrid(int keys)
    {
        int slots = GridSlotCount();
        int room = _curveCount * slots + _curveCount;
        return keys <= room;
    }

    private IEnumerator WalkToEnd()
    {
        int guard = 0;
        while (guard < 100000)
        {
            guard++;
            int here;
            if (!TryReadScrubberMs(out here))
            {
                _error = "Scrubber missing on the way to the clip end.";
                yield break;
            }
            if (here >= _lengthMs - 1)
            {
                Log("Phase 1 at the clip end, " + here + "ms.");
                yield break;
            }
            if (!StepNextFrame())
            {
                _error = "Next Frame failed on the way to the clip end.";
                yield break;
            }
            _stepsWalked++;
            yield return null;
            int next;
            if (!TryReadScrubberMs(out next))
            {
                _error = "Scrubber missing on the way to the clip end.";
                yield break;
            }
            if (next <= here)
            {
                _error = "Next Frame wrapped to " + next + "ms before the clip end.";
                yield break;
            }
            if (guard % 10 == 0)
            {
                SetStatus("Phase 1: to end, " + FormatMs(next));
            }
        }
        _error = "Walk to the clip end stopped after 100000 steps.";
    }

    private IEnumerator Phase2()
    {
        Log("Phase 2 start. Walking back with Previous Frame.");
        SetStatus("Phase 2: start");
        int prevMs;
        if (!TryReadScrubberMs(out prevMs))
        {
            _error = "Scrubber missing at the start of Phase 2.";
            yield break;
        }
        int guard = 0;
        while (guard < 100000)
        {
            guard++;
            if (!StepPreviousFrame())
            {
                _error = "Previous Frame failed during Phase 2.";
                yield break;
            }
            _stepsWalked++;
            yield return null;
            int tMs;
            if (!TryReadScrubberMs(out tMs))
            {
                _error = "Scrubber missing during Phase 2.";
                yield break;
            }
            if (tMs >= prevMs)
            {
                Log("Phase 2 stop: time went to " + tMs + "ms from " + prevMs + "ms.");
                yield break;
            }
            if (tMs <= 0)
            {
                if (_sampleDrift && DriftIndex(tMs) >= 0)
                {
                    yield return StartCoroutine(SettleAndRecord(_afterPositions, _afterFilled, tMs, "Drift after"));
                    if (_error != null)
                    {
                        yield break;
                    }
                }
                Log("Phase 2 stop: time " + tMs + "ms is at 0.");
                yield break;
            }
            if (tMs % _gridMs != 0)
            {
                if (!CallBinding("Keyframe_Delete"))
                {
                    _error = "Delete failed at " + FormatMs(tMs) + ".";
                    yield break;
                }
                _deleted++;
                yield return null;
            }
            else if (_sampleDrift && DriftIndex(tMs) >= 0)
            {
                yield return StartCoroutine(SettleAndRecord(_afterPositions, _afterFilled, tMs, "Drift after"));
                if (_error != null)
                {
                    yield break;
                }
            }
            prevMs = tMs;
            if (guard % 10 == 0)
            {
                SetStatus("Phase 2: " + FormatMs(tMs) + ", deleted " + _deleted);
            }
        }
        _error = "Phase 2 stopped after 100000 steps.";
    }

    private IEnumerator SettleAndRecord(List<Vector3> into, List<bool> filled, int timeMs, string label)
    {
        SetStatus(label + " " + FormatMs(timeMs));
        yield return new WaitForSecondsRealtime(SettleSeconds);
        RecordDrift(into, filled, timeMs);
    }

    private void LogDrift()
    {
        int controllers = _driftControllers.Count;
        int times = _driftTimes.Count;
        if (controllers == 0 || times == 0 || _beforePositions.Count != _afterPositions.Count || _beforePositions.Count == 0)
        {
            Log("Drift not compared. Samples before " + _beforePositions.Count + ", after " + _afterPositions.Count + ".");
            return;
        }
        float maxMm = -1f;
        string maxName = "";
        int maxTime = 0;
        int compared = 0;
        int missed = 0;
        for (int t = 0; t < times; t++)
        {
            bool beforeOk = t < _beforeFilled.Count && _beforeFilled[t];
            bool afterOk = t < _afterFilled.Count && _afterFilled[t];
            if (!beforeOk || !afterOk)
            {
                missed++;
                continue;
            }
            for (int c = 0; c < controllers; c++)
            {
                int index = t * controllers + c;
                if (index >= _beforePositions.Count || index >= _afterPositions.Count)
                {
                    continue;
                }
                float mm = Vector3.Distance(_beforePositions[index], _afterPositions[index]) * 1000f;
                compared++;
                if (mm > maxMm)
                {
                    maxMm = mm;
                    maxTime = _driftTimes[t];
                    FreeControllerV3 controller = _driftControllers[c];
                    maxName = controller == null ? "(missing)" : controller.name;
                }
            }
        }
        if (compared == 0)
        {
            Log("Drift not compared. Missed " + missed + " of " + times + " times.");
            return;
        }
        string line = string.Format(
            CultureInfo.InvariantCulture,
            "Drift max {0:F3} mm at {1} t={2}. Compared {3} poses over {4} times and {5} controllers.",
            maxMm,
            maxName,
            FormatMs(maxTime),
            compared,
            times - missed,
            controllers);
        if (missed > 0)
        {
            line += " Missed " + missed + " times.";
        }
        Log(line);
    }

    private void PrepareDriftSlots()
    {
        BuildDriftTimes();
        _beforePositions.Clear();
        _afterPositions.Clear();
        _beforeFilled.Clear();
        _afterFilled.Clear();
        int controllers = _driftControllers.Count;
        int times = _driftTimes.Count;
        for (int i = 0; i < times; i++)
        {
            _beforeFilled.Add(false);
            _afterFilled.Add(false);
        }
        int slots = times * controllers;
        for (int i = 0; i < slots; i++)
        {
            _beforePositions.Add(Vector3.zero);
            _afterPositions.Add(Vector3.zero);
        }
    }

    private int DriftIndex(int timeMs)
    {
        for (int i = 0; i < _driftTimes.Count; i++)
        {
            if (_driftTimes[i] == timeMs)
            {
                return i;
            }
        }
        return -1;
    }

    private void RecordDrift(List<Vector3> into, List<bool> filled, int timeMs)
    {
        int timeIndex = DriftIndex(timeMs);
        if (timeIndex < 0)
        {
            return;
        }
        int controllers = _driftControllers.Count;
        for (int c = 0; c < controllers; c++)
        {
            int index = timeIndex * controllers + c;
            if (index < 0 || index >= into.Count)
            {
                return;
            }
            Vector3 position = Vector3.zero;
            FreeControllerV3 controller = _driftControllers[c];
            if (controller != null && controller.transform != null)
            {
                position = controller.transform.position;
            }
            into[index] = position;
        }
        if (timeIndex < filled.Count)
        {
            filled[timeIndex] = true;
        }
    }

    private void BuildDriftTimes()
    {
        _driftTimes.Clear();
        _driftTimes.Add(0);
        int k = 1;
        while (k * _gridMs < _lengthMs - 1)
        {
            _driftTimes.Add(k * _gridMs);
            k++;
        }
    }

    private bool CaptureControllers(out int matched)
    {
        matched = 0;
        _driftControllers.Clear();
        if (containingAtom == null || containingAtom.freeControllers == null)
        {
            return false;
        }
        foreach (FreeControllerV3 controller in containingAtom.freeControllers)
        {
            if (controller == null || controller.transform == null)
            {
                continue;
            }
            if (!_animatedControllerNames.Contains(controller.name))
            {
                continue;
            }
            _driftControllers.Add(controller);
        }
        matched = _driftControllers.Count;
        return matched > 0;
    }

    private bool EnsureTimeline()
    {
        if (containingAtom == null)
        {
            return false;
        }
        if (_timeline != null && !string.IsNullOrEmpty(_timelineId))
        {
            JSONStorable still = containingAtom.GetStorableByID(_timelineId);
            if (still == _timeline)
            {
                return true;
            }
        }
        return Connect();
    }

    private bool Connect()
    {
        _timeline = null;
        _timelineId = null;
        _bindings.Clear();
        if (containingAtom == null)
        {
            SetStatus("This plugin has no atom.");
            return false;
        }
        _timeline = FindTimeline(containingAtom);
        if (_timeline == null)
        {
            SetStatus("Timeline not found on " + containingAtom.uid + ".");
            return false;
        }
        Log("Timeline " + _timelineId + " on " + containingAtom.uid + ".");
        if (!LoadBindings())
        {
            return false;
        }
        int snapMs;
        bool locked;
        if (!TryReadOptions(out snapMs, out locked))
        {
            SetStatus(_error);
            return false;
        }
        RefreshGridChoices(snapMs);
        string clipError;
        if (!ReloadClipChoices(out clipError))
        {
            Log(clipError);
        }
        else
        {
            Log("Clip dropdown: " + _clipChoices.Count + " clips.");
            PrePickClip();
        }
        string lockNote = locked ? " Locked." : "";
        SetStatus("Connected. Snap " + snapMs + "ms." + lockNote);
        return true;
    }

    private JSONStorable FindTimeline(Atom atom)
    {
        IEnumerable ids = atom.GetStorableIDs();
        if (ids == null)
        {
            return null;
        }
        JSONStorable fallback = null;
        string fallbackId = null;
        foreach (object entry in ids)
        {
            string id = entry as string;
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }
            if (id.IndexOf("Timeline", StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }
            JSONStorable storable = atom.GetStorableByID(id);
            if (storable == null)
            {
                continue;
            }
            if (id.IndexOf("AtomPlugin", StringComparison.Ordinal) >= 0)
            {
                _timelineId = id;
                return storable;
            }
            if (fallback == null && storable.GetFloatJSONParam("Scrubber") != null)
            {
                fallback = storable;
                fallbackId = id;
            }
        }
        _timelineId = fallbackId;
        return fallback;
    }

    private bool LoadBindings()
    {
        _bindings.Clear();
        List<object> bindings = new List<object>();
        MonoBehaviour behaviour = _timeline as MonoBehaviour;
        if (behaviour == null)
        {
            _error = "Timeline storable is not a behaviour.";
            return false;
        }
        try
        {
            behaviour.SendMessage("OnBindingsListRequested", bindings, SendMessageOptions.DontRequireReceiver);
        }
        catch (Exception e)
        {
            _error = "SendMessage failed: " + e.Message;
            return false;
        }
        for (int i = 0; i < bindings.Count; i++)
        {
            JSONStorableAction action = bindings[i] as JSONStorableAction;
            if (action == null || string.IsNullOrEmpty(action.name))
            {
                continue;
            }
            _bindings[action.name] = action;
        }
        _nextFrameIsRegistered = _timeline.GetAction("Next Frame") != null;
        _prevFrameIsRegistered = _timeline.GetAction("Previous Frame") != null;
        string[] required = new string[]
        {
            "Keyframe_Add_AllSelected",
            "Keyframe_Delete",
            "TakeBackup",
            "RestoreBackup",
            "Toggle_SelectAllTargets"
        };
        string missing = "";
        for (int i = 0; i < required.Length; i++)
        {
            if (!_bindings.ContainsKey(required[i]))
            {
                if (missing.Length > 0)
                {
                    missing += ", ";
                }
                missing += required[i];
            }
        }
        if (!_nextFrameIsRegistered && !_bindings.ContainsKey("NextFrame"))
        {
            if (missing.Length > 0)
            {
                missing += ", ";
            }
            missing += "Next Frame";
        }
        if (!_prevFrameIsRegistered && !_bindings.ContainsKey("PreviousFrame"))
        {
            if (missing.Length > 0)
            {
                missing += ", ";
            }
            missing += "Previous Frame";
        }
        if (missing.Length > 0)
        {
            _error = "Missing Timeline actions: " + missing;
            Log(_error);
            SetStatus(_error);
            return false;
        }
        Log("Bindings " + _bindings.Count + ". Required actions present.");
        return true;
    }

    private bool TryReadOptions(out int snapMs, out bool locked)
    {
        snapMs = 0;
        locked = false;
        try
        {
            JSONNode json = _timeline.GetJSON();
            if (json == null)
            {
                _error = "GetJSON returned null.";
                return false;
            }
            JSONNode options = json["Options"];
            if (options == null)
            {
                _error = "GetJSON has no Options.";
                return false;
            }
            JSONNode snapNode = options["Snap"];
            if (snapNode == null || string.IsNullOrEmpty(snapNode.Value))
            {
                _error = "Options.Snap is missing.";
                return false;
            }
            float snap;
            if (!float.TryParse(snapNode.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out snap))
            {
                _error = "Options.Snap is not a number: " + snapNode.Value;
                return false;
            }
            snapMs = Mathf.RoundToInt(snap * 1000f);
            JSONNode lockedNode = options["Locked"];
            if (lockedNode != null && lockedNode.Value == "1")
            {
                locked = true;
            }
            return true;
        }
        catch (Exception e)
        {
            _error = "GetJSON failed: " + e.Message;
            return false;
        }
    }

    private bool TryReadLength()
    {
        JSONStorableFloat scrubber = _timeline.GetFloatJSONParam("Scrubber");
        if (scrubber == null)
        {
            _error = "Scrubber float is missing.";
            return false;
        }
        _lengthMs = Mathf.RoundToInt(scrubber.max * 1000f);
        if (_lengthMs <= 1)
        {
            _error = "Clip length is " + _lengthMs + "ms. Nothing to filter.";
            return false;
        }
        return true;
    }

    private void RefreshGridChoices(int snapMs)
    {
        if (_gridJSON == null || snapMs <= 0)
        {
            return;
        }
        string chosen = _gridJSON.val;
        List<string> valid = new List<string>();
        List<string> all = GridChoices();
        for (int i = 0; i < all.Count; i++)
        {
            int ms = GridChoiceMs(all[i]);
            if (ms > 0 && ms % snapMs == 0)
            {
                valid.Add(all[i]);
            }
        }
        if (valid.Count == 0)
        {
            _gridJSON.choices = all;
            return;
        }
        _gridJSON.choices = valid;
        if (GridChoiceMs(chosen) % snapMs == 0)
        {
            _gridJSON.valNoCallback = chosen;
        }
    }

    private bool SetScrubberMs(int timeMs)
    {
        JSONStorableFloat scrubber = _timeline.GetFloatJSONParam("Scrubber");
        if (scrubber == null)
        {
            return false;
        }
        try
        {
            scrubber.val = timeMs / 1000f;
            return true;
        }
        catch (Exception e)
        {
            Log("Set scrubber threw: " + e.Message);
            return false;
        }
    }

    private bool TryReadScrubberMs(out int timeMs)
    {
        timeMs = 0;
        JSONStorableFloat scrubber = _timeline.GetFloatJSONParam("Scrubber");
        if (scrubber == null)
        {
            return false;
        }
        timeMs = Mathf.RoundToInt(scrubber.val * 1000f);
        return true;
    }

    private bool StepNextFrame()
    {
        if (_nextFrameIsRegistered)
        {
            return CallRegistered("Next Frame");
        }
        return CallBinding("NextFrame");
    }

    private bool StepPreviousFrame()
    {
        if (_prevFrameIsRegistered)
        {
            return CallRegistered("Previous Frame");
        }
        return CallBinding("PreviousFrame");
    }

    private bool CallRegistered(string name)
    {
        try
        {
            JSONStorableAction action = _timeline.GetAction(name);
            if (action == null || action.actionCallback == null)
            {
                Log("GetAction(\"" + name + "\") is missing.");
                return false;
            }
            action.actionCallback();
            return true;
        }
        catch (Exception e)
        {
            Log(name + " threw: " + e.Message);
            return false;
        }
    }

    private bool CallBinding(string name)
    {
        try
        {
            JSONStorableAction action;
            if (!_bindings.TryGetValue(name, out action) || action == null || action.actionCallback == null)
            {
                Log("Binding " + name + " is missing.");
                return false;
            }
            action.actionCallback();
            return true;
        }
        catch (Exception e)
        {
            Log(name + " threw: " + e.Message);
            return false;
        }
    }

    private bool TakeBackupForRun(bool allMode)
    {
        if (!CallBinding("TakeBackup"))
        {
            _error = "TakeBackup failed. Nothing was changed.";
            return false;
        }
        _haveBackup = true;
        _backupThisRun = true;
        _undoAllMode = allMode;
        _undoFromCleared = false;
        return true;
    }

    private int CountPhase1Steps()
    {
        int total = 0;
        int k = 1;
        while (k * _gridMs < _lengthMs - 1)
        {
            total++;
            k++;
        }
        return total;
    }

    private int GridSlotCount()
    {
        int slots = 1;
        int k = 1;
        while (k * _gridMs < _lengthMs - 1)
        {
            slots++;
            k++;
        }
        slots++;
        return slots;
    }

    private bool CountClipKeys(out int keys)
    {
        keys = 0;
        float started = Time.realtimeSinceStartup;
        string countError;
        bool ok = TryCountClipKeys(out keys, out countError);
        if (!ok)
        {
            _error = countError;
        }
        if (!_countCostLogged)
        {
            _countCostLogged = true;
            int elapsedMs = Mathf.RoundToInt((Time.realtimeSinceStartup - started) * 1000f);
            Log("CountClipKeys first call " + elapsedMs + "ms.");
            if (elapsedMs > 300)
            {
                Log("CountClipKeys first call is over 300ms.");
            }
        }
        return ok;
    }

    private bool TryCountClipKeys(out int keys, out string countError)
    {
        keys = 0;
        countError = null;
        _curveCount = 0;
        _animatedControllerNames.Clear();
        _clipLabel = "";
        if (_timeline == null)
        {
            countError = "Timeline is missing. Key count did not run.";
            return false;
        }
        if (!TryReadLength())
        {
            countError = _error == null ? "Clip length is missing." : _error;
            return false;
        }
        try
        {
            JSONNode root = _timeline.GetJSON();
            if (root == null)
            {
                countError = "GetJSON returned null.";
                return false;
            }
            JSONClass rootClass = root as JSONClass;
            if (rootClass == null || !rootClass.HasKey("Animation"))
            {
                countError = "GetJSON has no Animation.";
                return false;
            }
            JSONClass animation = rootClass["Animation"] as JSONClass;
            if (animation == null || !animation.HasKey("Clips"))
            {
                countError = "Animation.Clips is missing.";
                return false;
            }
            JSONArray clips = animation["Clips"] as JSONArray;
            JSONClass clip;
            string note;
            if (!TryPickClip(clips, out clip, out note))
            {
                countError = _error == null ? "Could not tell which clip is current." : _error;
                return false;
            }
            _clipLabel = _chosen.Label + " (" + note + ")";
            int scanKeys = 0;
            scanKeys += CountTargets(clip, "Controllers", true);
            scanKeys += CountTargets(clip, "FloatParams", false);
            keys = scanKeys;
            return true;
        }
        catch (Exception e)
        {
            countError = "Key count failed: " + e.Message;
            return false;
        }
    }

    private int CountTargets(JSONClass clip, string arrayKey, bool controllers)
    {
        int keys = 0;
        if (clip == null || !clip.HasKey(arrayKey))
        {
            return 0;
        }
        JSONArray targets = clip[arrayKey] as JSONArray;
        if (targets == null)
        {
            return 0;
        }
        for (int i = 0; i < targets.Count; i++)
        {
            JSONClass target = targets[i] as JSONClass;
            if (target == null)
            {
                continue;
            }
            if (controllers)
            {
                string atom = JsonString(target, "Atom");
                bool onThisAtom = atom.Length == 0 || (containingAtom != null && atom == containingAtom.uid);
                if (onThisAtom)
                {
                    string controllerName = JsonString(target, "Controller");
                    if (controllerName.Length > 0 && !_animatedControllerNames.Contains(controllerName))
                    {
                        _animatedControllerNames.Add(controllerName);
                    }
                }
                for (int c = 0; c < ControllerCurves.Length; c++)
                {
                    keys += CountCurve(target, ControllerCurves[c]);
                }
            }
            else
            {
                keys += CountCurve(target, "Value");
            }
        }
        return keys;
    }

    private int CountCurve(JSONClass target, string key)
    {
        if (target == null || !target.HasKey(key))
        {
            return 0;
        }
        JSONNode node = target[key];
        if (node == null)
        {
            return 0;
        }
        JSONArray array = node as JSONArray;
        if (array != null)
        {
            _curveCount++;
            return array.Count;
        }
        JSONClass legacy = node as JSONClass;
        if (legacy != null)
        {
            _curveCount++;
            if (!legacy.HasKey("keys"))
            {
                return 0;
            }
            JSONArray keyArray = legacy["keys"] as JSONArray;
            if (keyArray == null)
            {
                return 0;
            }
            return keyArray.Count;
        }
        string raw = node.Value;
        if (string.IsNullOrEmpty(raw))
        {
            return 0;
        }
        _curveCount++;
        int count = 0;
        int start = 0;
        for (int i = 0; i <= raw.Length; i++)
        {
            if (i == raw.Length || raw[i] == ';')
            {
                if (i > start)
                {
                    count++;
                }
                start = i + 1;
            }
        }
        return count;
    }

    private bool TryPickClip(JSONArray clips, out JSONClass clip, out string note)
    {
        clip = null;
        note = "";
        if (_chosen == null)
        {
            _error = "Pick the clip to work on.";
            return false;
        }
        if (clips == null || clips.Count == 0)
        {
            _error = "Animation.Clips is empty.";
            return false;
        }
        int found = -1;
        int matches = 0;
        for (int i = 0; i < clips.Count; i++)
        {
            JSONClass candidate = clips[i] as JSONClass;
            if (!SameClipIdentity(candidate, _chosen))
            {
                continue;
            }
            matches++;
            found = i;
        }
        if (matches != 1 || clips[found] == null)
        {
            if (matches > 1)
            {
                _error = "Clip name '" + _chosen.Name + "' is used in more than one segment or layer. Rename it in Timeline so each name is unique.";
            }
            else
            {
                _error = "Could not find " + _chosen.Label + " in Animation.Clips.";
            }
            return false;
        }
        clip = clips[found] as JSONClass;
        if (clip == null)
        {
            _error = "Could not find " + _chosen.Label + " in Animation.Clips.";
            return false;
        }
        note = "picked";
        return true;
    }

    private static bool SameClipIdentity(JSONClass clip, ClipChoice choice)
    {
        if (clip == null || choice == null)
        {
            return false;
        }
        string name = JsonString(clip, "AnimationName");
        string layer = JsonString(clip, "AnimationLayer");
        if (layer.Length == 0)
        {
            layer = "Main";
        }
        string segment = JsonString(clip, "AnimationSegment");
        if (segment.Length == 0)
        {
            segment = "[]";
        }
        return name == choice.Name && layer == choice.Layer && segment == choice.Segment;
    }

    private static string JsonString(JSONClass node, string key)
    {
        if (node == null || string.IsNullOrEmpty(key) || !node.HasKey(key))
        {
            return "";
        }
        JSONNode child = node[key];
        if (child == null)
        {
            return "";
        }
        return child.Value;
    }

    private static List<string> GridChoices()
    {
        List<string> choices = new List<string>();
        choices.Add("0.1");
        choices.Add("0.2");
        choices.Add("0.5");
        choices.Add("1.0");
        return choices;
    }

    private static int GridChoiceMs(string choice)
    {
        if (choice == "0.1")
        {
            return 100;
        }
        if (choice == "0.2")
        {
            return 200;
        }
        if (choice == "0.5")
        {
            return 500;
        }
        if (choice == "1.0" || choice == "1")
        {
            return 1000;
        }
        return -1;
    }

    private static string ReminderFor(string mode)
    {
        if (mode == "All")
        {
            return "All: Run selects every target, then clears the selection. If rows are already selected, Run toggles again. Undo selects them, restores, and clears.";
        }
        return "Selected: uses the rows selected in Timeline. Undo needs those same rows still selected.";
    }

    private static string FormatMs(int timeMs)
    {
        return (timeMs / 1000f).ToString("F3", CultureInfo.InvariantCulture) + "s";
    }

    private void Log(string message)
    {
        SuperController.LogMessage("[RelaxAndFilter] " + message);
    }

    private void SetStatus(string message)
    {
        if (_statusJSON != null)
        {
            _statusJSON.val = message;
        }
    }

    private void OnRelax()
    {
        if (_running)
        {
            SetStatus("Run already in progress.");
            return;
        }
        _running = true;
        StartCoroutine(RelaxRoutine());
    }

    private void OnRelaxUndo()
    {
        if (_running)
        {
            SetStatus("Run in progress. Undo is ignored until it finishes.");
            return;
        }
        if (!_relaxHaveBackup || string.IsNullOrEmpty(_relaxClipJson))
        {
            SetStatus("No relax backup yet. Run Relax once, then Undo restores that backup.");
            return;
        }
        _running = true;
        StartCoroutine(RelaxUndoRoutine());
    }

    private IEnumerator RelaxUndoRoutine()
    {
        try
        {
            _error = null;
            if (!EnsureTimeline())
            {
                SetStatus("Timeline not found on this atom. Undo did not run.");
                yield break;
            }
            if (!LoadBindings())
            {
                SetStatus(_error == null ? "Timeline actions are missing. Undo did not run." : _error);
                yield break;
            }
            yield return StartCoroutine(SelectStoredClip(_relaxUndoSegment, _relaxUndoLayer, _relaxUndoName, _relaxUndoLabel));
            if (_error != null)
            {
                SetStatus(_error);
                yield break;
            }
            bool openedSelection = false;
            if (!_relaxNeedClearSelection)
            {
                if (!CallBinding("Toggle_SelectAllTargets"))
                {
                    SetStatus("Undo failed. Could not select all targets.");
                    yield break;
                }
                openedSelection = true;
            }
            if (!CallBinding("RestoreBackup"))
            {
                if (openedSelection)
                {
                    CallBinding("Toggle_SelectAllTargets");
                }
                SetStatus("Undo failed. RestoreBackup did not run.");
                yield break;
            }
            bool cleared = CallBinding("Toggle_SelectAllTargets");
            _relaxNeedClearSelection = !cleared;
            string now;
            if (!TryCopyClipJson(out now))
            {
                Log("Undo incomplete. The clip could not be read back.");
                SetStatus("Undo incomplete. The clip could not be read back.");
                yield break;
            }
            if (now == _relaxClipJson)
            {
                Log("Undo verified");
                if (cleared)
                {
                    SetStatus("Undo verified");
                }
                else
                {
                    SetStatus("Undo verified. Clearing the selection failed.");
                }
            }
            else
            {
                Log("Undo incomplete. Saved " + _relaxClipJson.Length + " chars, now " + now.Length + ".");
                SetStatus("Undo incomplete. The clip does not match the pre-run copy.");
            }
        }
        finally
        {
            _running = false;
        }
    }

    private IEnumerator RelaxRoutine()
    {
        _relaxError = null;
        _relaxCompleted = false;
        _relaxRestoreOnFail = false;
        _relaxNeedClearSelection = false;
        _relaxStatesCaptured = false;
        _relaxLandingArmed = false;
        _chosen = null;
        try
        {
            yield return StartCoroutine(RelaxBody());
        }
        finally
        {
            FinishRelax();
        }
    }

    private void FinishRelax()
    {
        if (_relaxLandingArmed)
        {
            string landingLabel = _chosen != null ? _chosen.Label : _relaxUndoLabel;
            ApplyLandingCheck(_relaxClipJson, landingLabel, false);
            _relaxLandingArmed = false;
        }
        if (_relaxStatesCaptured)
        {
            RestoreManagedStates();
        }
        if (_relaxRestoreOnFail)
        {
            if (CallBinding("RestoreBackup"))
            {
                Log("Relax failed. Backup restored.");
                LogClipMatch("After the failed run");
            }
            else
            {
                Log("Relax failed. Backup restore failed.");
            }
            _relaxRestoreOnFail = false;
        }
        if (_relaxNeedClearSelection)
        {
            if (CallBinding("Toggle_SelectAllTargets"))
            {
                _relaxNeedClearSelection = false;
                Log("Relax cleared the selection.");
            }
            else
            {
                Log("Selection was left with every target selected.");
                if (_relaxCompleted)
                {
                    SetStatus("Relax finished, but every target is still selected.");
                }
            }
        }
        if (!_relaxCompleted)
        {
            if (string.IsNullOrEmpty(_relaxError))
            {
                _relaxError = "Relax stopped unexpectedly.";
            }
            Log(_relaxError);
            SetStatus(_relaxError);
        }
        _running = false;
    }

    private IEnumerator RelaxBody()
    {
        SetStatus("Relax connecting...");
        _error = null;
        if (!EnsureTimeline())
        {
            _relaxError = _error == null ? "Timeline not found on this atom." : _error;
            yield break;
        }
        if (!LoadBindings())
        {
            _relaxError = _error == null ? "Timeline actions are missing." : _error;
            yield break;
        }

        bool locked;
        if (!TryReadOptions(out _snapMs, out locked))
        {
            _relaxError = _error == null ? "Snap could not be read." : _error;
            yield break;
        }
        if (locked)
        {
            _relaxError = "Timeline is locked. Unlock it, then Relax again.";
            yield break;
        }
        if (_snapMs <= 0)
        {
            _relaxError = "Snap is " + _snapMs + "ms. Relax needs a Snap above 0.";
            yield break;
        }

        yield return StartCoroutine(SelectDropdownClip(false));
        if (_error != null)
        {
            _relaxError = _error;
            yield break;
        }

        if (!TryReadLength())
        {
            _relaxError = _error == null ? "Clip length is missing." : _error;
            yield break;
        }

        _relaxSettle = 2f;
        if (_settleJSON != null)
        {
            _relaxSettle = _settleJSON.val;
        }
        if (_relaxSettle < 0f)
        {
            _relaxSettle = 0f;
        }
        _relaxAllowLong = _allowLongJSON != null && _allowLongJSON.val;
        _handsComply = _handsStateJSON != null && _handsStateJSON.val == "Comply";
        _feetComply = _feetStateJSON != null && _feetStateJSON.val == "Comply";

        int keyCount;
        if (!CountClipKeys(out keyCount))
        {
            _relaxError = _error == null ? "Key count failed." : _error;
            yield break;
        }
        if (!CollectKeyTimes())
        {
            yield break;
        }
        _relaxStops = _relaxTimes.Count;
        Log("Relax stop count " + _relaxStops + " distinct key times. Curve keys " + keyCount + ". Snap " + _snapMs + "ms. Length " + _lengthMs + "ms.");
        if (_relaxStops <= 0)
        {
            _relaxError = "This clip has no keys. Relax did not run.";
            yield break;
        }
        if (_relaxStops > RelaxStopLimit && !_relaxAllowLong)
        {
            _relaxError = StopLimitMessage(_relaxStops);
            yield break;
        }
        if (_relaxStops > RelaxStopLimit)
        {
            Log(StopLimitMessage(_relaxStops) + " Override is on, so Relax is continuing.");
        }

        int managed = BuildManaged();
        LogRelaxSettings(managed);
        if (managed <= 0)
        {
            _relaxError = "This clip has no controllers on this atom that can be keyed. Relax did not run.";
            yield break;
        }

        yield return StartCoroutine(ProveSelection());
        if (_relaxError != null)
        {
            yield break;
        }

        string clipJson;
        if (!TryCopyClipJson(out clipJson))
        {
            if (string.IsNullOrEmpty(_relaxError))
            {
                _relaxError = _error == null ? "Could not copy the clip before Relax." : _error;
            }
            yield break;
        }
        if (!CallBinding("TakeBackup"))
        {
            _relaxError = "TakeBackup failed. Nothing was changed.";
            yield break;
        }
        _relaxClipJson = clipJson;
        _relaxHaveBackup = true;
        _relaxRestoreOnFail = true;
        _relaxLandingArmed = true;
        RememberRelaxClip(_chosen);
        if (_haveBackup)
        {
            Log("Relax replaced the Timeline backup. Filter's Undo last run no longer has a snapshot.");
        }
        _haveBackup = false;
        _backupThisRun = false;
        Log("Relax backup taken. Clip copy " + _relaxClipJson.Length + " chars.");

        if (!CaptureManagedStates())
        {
            yield break;
        }

        float started = Time.realtimeSinceStartup;
        yield return StartCoroutine(WalkRelax());
        if (_relaxError != null)
        {
            yield break;
        }

        _relaxCompleted = true;
        _relaxRestoreOnFail = false;
        float elapsed = Time.realtimeSinceStartup - started;
        string summary = string.Format(
            CultureInfo.InvariantCulture,
            "Relax done. Stops {0}, managed {1}, settle {2:F1}s, {3:F1}s.",
            _relaxStops,
            _relaxManaged.Count,
            _relaxSettle,
            elapsed);
        Log(summary);
        SetStatus(summary);
    }

    private void LogRelaxSettings(int managed)
    {
        int core = 0;
        int relaxSet = 0;
        string coreList = "";
        string relaxList = "";
        for (int i = 0; i < _relaxRole.Count; i++)
        {
            string piece = _relaxNames[i];
            if (_relaxRole[i] == "Off")
            {
                relaxSet++;
                if (relaxList.Length > 0)
                {
                    relaxList += ", ";
                }
                relaxList += piece;
            }
            else
            {
                core++;
                if (coreList.Length > 0)
                {
                    coreList += ", ";
                }
                coreList += piece + " " + _relaxRole[i];
            }
        }
        string settings = GroupWord("Head", Kept(_keepHeadJSON), false)
            + ", " + GroupWord("Hip", Kept(_keepHipJSON), false)
            + ", " + GroupWord("Hands", Kept(_keepHandsJSON), _handsComply)
            + ", " + GroupWord("Feet", Kept(_keepFeetJSON), _feetComply)
            + ", " + GroupWord("Elbows", Kept(_keepElbowsJSON), false)
            + ", " + GroupWord("Knees", Kept(_keepKneesJSON), false);
        Log(string.Format(
            CultureInfo.InvariantCulture,
            "Relax settle {0:F1}s. {1}. Managed {2}. Core {3}. Relax set {4}.",
            _relaxSettle,
            settings,
            managed,
            core,
            relaxSet));
        Log("Core: " + (coreList.Length == 0 ? "(none)" : coreList));
        Log("Relax set: " + (relaxList.Length == 0 ? "(none)" : relaxList));
        Log("The key at 0 is relaxed before the first Next Frame. The end key is relaxed, then the walk stops without wrapping.");
    }

    private static string GroupWord(string label, bool kept, bool comply)
    {
        if (!kept)
        {
            return label + " Off";
        }
        if (comply)
        {
            return label + " Comply";
        }
        return label + " On";
    }

    private static bool Kept(JSONStorableBool item)
    {
        return item != null && item.val;
    }

    private string StopLimitMessage(int stops)
    {
        float minutes = stops * (_relaxSettle + RelaxAfterOnSeconds + RelaxBetweenStopsSeconds) / 60f;
        return string.Format(
            CultureInfo.InvariantCulture,
            "This clip has {0} keys. Run Filter first, or this will take about {1:F1} minutes.",
            stops,
            minutes);
    }

    private IEnumerator ProveSelection()
    {
        int probeMs;
        if (!TryFindEmptySnap(out probeMs))
        {
            _relaxError = "No empty Snap time to prove the selection. Relax did not run.";
            yield break;
        }
        int before;
        if (!CountClipKeys(out before))
        {
            _relaxError = _error == null ? "Key count failed before the selection probe." : _error;
            yield break;
        }
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            if (!CallBinding("Toggle_SelectAllTargets"))
            {
                _relaxError = "Could not toggle select-all. Relax did not run.";
                yield break;
            }
            yield return null;
            yield return StartCoroutine(ProbeAdd(probeMs, before));
            if (_relaxProbeResult == ProbeProved)
            {
                yield break;
            }
            if (_relaxProbeResult == ProbeHardFail)
            {
                if (attempt == 1 && !_relaxNeedClearSelection)
                {
                    CallBinding("Toggle_SelectAllTargets");
                }
                yield break;
            }
            if (attempt < 2)
            {
                Log("Selection probe added no keys. Toggling select-all again.");
            }
        }
        _relaxError = "Could not prove that every target is selected. Relax did not run.";
    }

    private IEnumerator ProbeAdd(int probeMs, int before)
    {
        _relaxProbeResult = ProbeHardFail;
        if (!SetScrubberMs(probeMs))
        {
            _relaxError = "Scrubber failed at the probe time " + FormatMs(probeMs) + ".";
            yield break;
        }
        yield return null;
        if (!CallBinding("Keyframe_Add_AllSelected"))
        {
            _relaxError = "Probe add failed at " + FormatMs(probeMs) + ".";
            yield break;
        }
        yield return null;
        int after;
        if (!CountClipKeys(out after))
        {
            _relaxError = _error == null ? "Key count failed after the probe add." : _error;
            yield break;
        }
        if (after <= before)
        {
            _relaxProbeResult = ProbeNoRise;
            Log("Selection probe at " + FormatMs(probeMs) + " added no keys (" + before + " still).");
            yield break;
        }
        if (!CallBinding("Keyframe_Delete"))
        {
            _relaxError = "Probe key could not be deleted at " + FormatMs(probeMs) + ".";
            _relaxNeedClearSelection = true;
            yield break;
        }
        yield return null;
        int dropped;
        if (!CountClipKeys(out dropped) || dropped != before)
        {
            _relaxError = "Probe key did not delete. Keys were " + before + ", now " + dropped + ".";
            _relaxNeedClearSelection = true;
            yield break;
        }
        _relaxProbeResult = ProbeProved;
        _relaxNeedClearSelection = true;
        Log("Selection probe at " + FormatMs(probeMs) + " added a key and deleted it. All targets are selected.");
    }

    private bool TryFindEmptySnap(out int probeMs)
    {
        probeMs = 0;
        if (_snapMs <= 0)
        {
            return false;
        }
        int t = _snapMs;
        int guard = 0;
        while (t < _lengthMs - 1 && guard < 100000)
        {
            guard++;
            if (!HasKeyNear(t))
            {
                probeMs = t;
                return true;
            }
            int next = t + _snapMs;
            if (next <= t)
            {
                return false;
            }
            t = next;
        }
        return false;
    }

    private bool HasKeyNear(int timeMs)
    {
        if (_relaxTimes.ContainsKey(timeMs))
        {
            return true;
        }
        if (_relaxTimes.ContainsKey(timeMs - 1))
        {
            return true;
        }
        if (_relaxTimes.ContainsKey(timeMs + 1))
        {
            return true;
        }
        return false;
    }

    private IEnumerator WalkRelax()
    {
        if (!SetManagedState("On"))
        {
            _relaxError = "Could not set managed controllers On.";
            yield break;
        }
        if (!SetScrubberMs(0))
        {
            _relaxError = "Scrubber failed at 0.";
            yield break;
        }
        yield return null;
        yield return new WaitForSecondsRealtime(RelaxMoveSeconds);
        int here;
        if (!TryReadScrubberMs(out here))
        {
            _relaxError = "Scrubber missing at the start of Relax.";
            yield break;
        }
        if (here > 1)
        {
            _relaxError = "Scrubber did not reach 0. It is at " + here + "ms.";
            yield break;
        }

        int seen = 0;
        int guard = 0;
        while (guard < 100000)
        {
            guard++;
            seen++;
            int cap = _relaxStops + 2;
            if (cap < RelaxStopLimit)
            {
                cap = RelaxStopLimit;
            }
            if (!_relaxAllowLong && seen > cap)
            {
                _relaxError = StopLimitMessage(seen);
                yield break;
            }
            SetStatus("Relax " + seen + " / " + _relaxStops + " at " + FormatMs(here));
            yield return StartCoroutine(RelaxOneStop(here, seen));
            if (_relaxError != null)
            {
                yield break;
            }
            if (here >= _lengthMs - 1)
            {
                Log("Relax stopped on the end key at " + FormatMs(here) + ". Stops " + seen + ".");
                yield break;
            }
            if (!SetManagedState("On"))
            {
                _relaxError = "Could not set managed controllers On.";
                yield break;
            }
            int prev = here;
            if (!StepNextFrame())
            {
                _relaxError = "Next Frame failed during Relax.";
                yield break;
            }
            yield return null;
            yield return new WaitForSecondsRealtime(RelaxMoveSeconds);
            if (!TryReadScrubberMs(out here))
            {
                _relaxError = "Scrubber missing during Relax.";
                yield break;
            }
            if (here <= prev)
            {
                _relaxError = "Next Frame wrapped to " + here + "ms before the clip end.";
                yield break;
            }
        }
        _relaxError = "Relax stopped after 100000 steps.";
    }

    private IEnumerator RelaxOneStop(int timeMs, int seen)
    {
        ReadPositions(_relaxBeforePos, _relaxBeforeOk);
        if (!ApplyRelaxRoles())
        {
            _relaxError = "Could not set relax states at " + FormatMs(timeMs) + ".";
            yield break;
        }
        if (_relaxSettle > 0f)
        {
            yield return new WaitForSecondsRealtime(_relaxSettle);
        }
        ReadPositions(_relaxAfterPos, _relaxAfterOk);
        int keyed;
        if (!KeyManaged(out keyed))
        {
            _relaxError = "Keying failed at " + FormatMs(timeMs) + ".";
            yield break;
        }
        if (!SetManagedState("On"))
        {
            _relaxError = "Could not set managed controllers On after " + FormatMs(timeMs) + ".";
            yield break;
        }
        LogRelaxStop(timeMs, seen, keyed);
        if (keyed != _relaxManaged.Count)
        {
            _relaxError = "Keyed " + keyed + " of " + _relaxManaged.Count + " at " + FormatMs(timeMs) + ".";
            yield break;
        }
        yield return new WaitForSecondsRealtime(RelaxAfterOnSeconds);
        yield return new WaitForSecondsRealtime(RelaxBetweenStopsSeconds);
    }

    private void LogRelaxStop(int timeMs, int seen, int keyed)
    {
        float maxMm = -1f;
        string maxName = "";
        int relaxSet = 0;
        int compared = 0;
        for (int i = 0; i < _relaxRole.Count; i++)
        {
            if (_relaxRole[i] != "Off")
            {
                continue;
            }
            relaxSet++;
            if (i >= _relaxBeforeOk.Count || i >= _relaxAfterOk.Count || !_relaxBeforeOk[i] || !_relaxAfterOk[i])
            {
                continue;
            }
            float mm = Vector3.Distance(_relaxBeforePos[i], _relaxAfterPos[i]) * 1000f;
            compared++;
            if (mm > maxMm)
            {
                maxMm = mm;
                maxName = _relaxNames[i];
            }
        }
        float complyMm = -1f;
        string complyName = "";
        for (int i = 0; i < _relaxRole.Count; i++)
        {
            if (_relaxRole[i] != "Comply")
            {
                continue;
            }
            if (i >= _relaxBeforeOk.Count || i >= _relaxAfterOk.Count || !_relaxBeforeOk[i] || !_relaxAfterOk[i])
            {
                continue;
            }
            float mm = Vector3.Distance(_relaxBeforePos[i], _relaxAfterPos[i]) * 1000f;
            if (mm > complyMm)
            {
                complyMm = mm;
                complyName = _relaxNames[i];
            }
        }
        string move;
        if (relaxSet == 0)
        {
            move = "no relax set";
        }
        else if (compared == 0 || maxMm < 0f)
        {
            move = "max move unread";
        }
        else
        {
            move = string.Format(
                CultureInfo.InvariantCulture,
                "max move {0:F1} mm ({1})",
                maxMm,
                maxName);
        }
        if (complyMm >= 0f)
        {
            move += string.Format(
                CultureInfo.InvariantCulture,
                ", comply move {0:F1} mm ({1})",
                complyMm,
                complyName);
        }
        Log(string.Format(
            CultureInfo.InvariantCulture,
            "Relax {0} stop {1} keyed {2}/{3}, {4}.",
            FormatMs(timeMs),
            seen,
            keyed,
            _relaxManaged.Count,
            move));
    }

    private int BuildManaged()
    {
        _relaxManaged.Clear();
        _relaxNames.Clear();
        _relaxRole.Clear();
        int skipped = 0;
        for (int i = 0; i < _animatedControllerNames.Count; i++)
        {
            string name = _animatedControllerNames[i];
            if (containingAtom == null)
            {
                skipped++;
                continue;
            }
            JSONStorable storable = containingAtom.GetStorableByID(name);
            if (!CanManage(storable))
            {
                skipped++;
                continue;
            }
            _relaxManaged.Add(storable);
            _relaxNames.Add(name);
            _relaxRole.Add(RoleFor(name));
        }
        if (skipped > 0)
        {
            Log("Skipped " + skipped + " clip controllers that cannot be keyed on this atom.");
        }
        return _relaxManaged.Count;
    }

    private static bool CanManage(JSONStorable storable)
    {
        if (storable == null)
        {
            return false;
        }
        JSONStorableStringChooser pos = storable.GetStringChooserJSONParam("positionState");
        JSONStorableStringChooser rot = storable.GetStringChooserJSONParam("rotationState");
        JSONStorableAction save = storable.GetAction("SaveToStore1");
        JSONStorableAction restore = storable.GetAction("RestoreAllFromStore1");
        if (pos == null || rot == null || save == null || restore == null)
        {
            return false;
        }
        if (save.actionCallback == null || restore.actionCallback == null)
        {
            return false;
        }
        return true;
    }

    private string RoleFor(string controllerName)
    {
        string group = CoreGroup(controllerName);
        if (group == "Head" && Kept(_keepHeadJSON))
        {
            return "On";
        }
        if (group == "Hip" && Kept(_keepHipJSON))
        {
            return "On";
        }
        if (group == "Elbows" && Kept(_keepElbowsJSON))
        {
            return "On";
        }
        if (group == "Knees" && Kept(_keepKneesJSON))
        {
            return "On";
        }
        if (group == "Hands" && Kept(_keepHandsJSON))
        {
            if (_handsComply)
            {
                return "Comply";
            }
            return "On";
        }
        if (group == "Feet" && Kept(_keepFeetJSON))
        {
            if (_feetComply)
            {
                return "Comply";
            }
            return "On";
        }
        return "Off";
    }

    private static string CoreGroup(string controllerName)
    {
        if (string.IsNullOrEmpty(controllerName))
        {
            return "";
        }
        string name = controllerName.ToLowerInvariant();
        if (name == "headcontrol")
        {
            return "Head";
        }
        if (name == "hipcontrol")
        {
            return "Hip";
        }
        if (name == "lhandcontrol" || name == "rhandcontrol")
        {
            return "Hands";
        }
        if (name == "lfootcontrol" || name == "rfootcontrol")
        {
            return "Feet";
        }
        if (name == "lelbowcontrol" || name == "relbowcontrol")
        {
            return "Elbows";
        }
        if (name == "lkneecontrol" || name == "rkneecontrol")
        {
            return "Knees";
        }
        return "";
    }

    private bool SetManagedState(string state)
    {
        for (int i = 0; i < _relaxManaged.Count; i++)
        {
            if (!SetBothStates(_relaxManaged[i], _relaxNames[i], state))
            {
                return false;
            }
        }
        return true;
    }

    private bool ApplyRelaxRoles()
    {
        for (int i = 0; i < _relaxManaged.Count; i++)
        {
            if (!SetBothStates(_relaxManaged[i], _relaxNames[i], _relaxRole[i]))
            {
                return false;
            }
        }
        return true;
    }

    private bool SetBothStates(JSONStorable storable, string name, string state)
    {
        try
        {
            JSONStorableStringChooser pos = storable.GetStringChooserJSONParam("positionState");
            JSONStorableStringChooser rot = storable.GetStringChooserJSONParam("rotationState");
            if (pos == null || rot == null)
            {
                Log("Pose state missing on " + name + ".");
                return false;
            }
            pos.val = state;
            rot.val = state;
            return true;
        }
        catch (Exception e)
        {
            Log("State change failed on " + name + ": " + e.Message);
            return false;
        }
    }

    private bool CaptureManagedStates()
    {
        _relaxSavedPos.Clear();
        _relaxSavedRot.Clear();
        for (int i = 0; i < _relaxManaged.Count; i++)
        {
            JSONStorableStringChooser pos = _relaxManaged[i].GetStringChooserJSONParam("positionState");
            JSONStorableStringChooser rot = _relaxManaged[i].GetStringChooserJSONParam("rotationState");
            if (pos == null || rot == null || string.IsNullOrEmpty(pos.val) || string.IsNullOrEmpty(rot.val))
            {
                _relaxError = "Could not read the pose state on " + _relaxNames[i] + ".";
                return false;
            }
            _relaxSavedPos.Add(pos.val);
            _relaxSavedRot.Add(rot.val);
        }
        _relaxStatesCaptured = true;
        string list = "";
        for (int i = 0; i < _relaxNames.Count; i++)
        {
            if (list.Length > 0)
            {
                list += ", ";
            }
            list += _relaxNames[i] + " " + _relaxSavedPos[i] + "/" + _relaxSavedRot[i];
        }
        Log("Recorded states: " + list);
        return true;
    }

    private void RestoreManagedStates()
    {
        int restored = 0;
        string list = "";
        int count = _relaxNames.Count;
        for (int i = 0; i < count; i++)
        {
            string pos = i < _relaxSavedPos.Count ? _relaxSavedPos[i] : "";
            string rot = i < _relaxSavedRot.Count ? _relaxSavedRot[i] : "";
            bool ok = false;
            if (i < _relaxManaged.Count && pos.Length > 0 && rot.Length > 0)
            {
                try
                {
                    JSONStorableStringChooser posParam = _relaxManaged[i].GetStringChooserJSONParam("positionState");
                    JSONStorableStringChooser rotParam = _relaxManaged[i].GetStringChooserJSONParam("rotationState");
                    if (posParam != null && rotParam != null)
                    {
                        posParam.val = pos;
                        rotParam.val = rot;
                        ok = true;
                    }
                }
                catch (Exception e)
                {
                    Log("Restore state failed on " + _relaxNames[i] + ": " + e.Message);
                }
            }
            if (ok)
            {
                restored++;
            }
            if (list.Length > 0)
            {
                list += ", ";
            }
            list += _relaxNames[i] + " " + pos + "/" + rot;
        }
        Log("Restored " + restored + " of " + count + " controller states: " + list);
    }

    private bool KeyManaged(out int keyed)
    {
        keyed = 0;
        for (int i = 0; i < _relaxManaged.Count; i++)
        {
            JSONStorable storable = _relaxManaged[i];
            try
            {
                JSONStorableAction save = storable.GetAction("SaveToStore1");
                JSONStorableAction restore = storable.GetAction("RestoreAllFromStore1");
                if (save == null || restore == null || save.actionCallback == null || restore.actionCallback == null)
                {
                    Log("No store actions on " + _relaxNames[i] + ".");
                    return false;
                }
                save.actionCallback();
                restore.actionCallback();
                keyed++;
            }
            catch (Exception e)
            {
                Log("Key failed on " + _relaxNames[i] + ": " + e.Message);
                return false;
            }
        }
        return true;
    }

    private void ReadPositions(List<Vector3> into, List<bool> ok)
    {
        into.Clear();
        ok.Clear();
        for (int i = 0; i < _relaxManaged.Count; i++)
        {
            Vector3 position = Vector3.zero;
            bool good = false;
            FreeControllerV3 controller = _relaxManaged[i] as FreeControllerV3;
            if (controller != null && controller.transform != null)
            {
                position = controller.transform.position;
                good = true;
            }
            into.Add(position);
            ok.Add(good);
        }
    }

    private bool CollectKeyTimes()
    {
        _relaxTimes.Clear();
        JSONClass clip;
        if (!TryCurrentClip(out clip))
        {
            return false;
        }
        if (!CollectTargetTimes(clip, "Controllers", true))
        {
            return false;
        }
        if (!CollectTargetTimes(clip, "FloatParams", false))
        {
            return false;
        }
        if (!CollectTriggerTimes(clip))
        {
            return false;
        }
        return true;
    }

    private bool CollectTriggerTimes(JSONClass clip)
    {
        if (clip == null || !clip.HasKey("Triggers"))
        {
            return true;
        }
        JSONArray tracks = clip["Triggers"] as JSONArray;
        if (tracks == null)
        {
            return true;
        }
        for (int i = 0; i < tracks.Count; i++)
        {
            JSONClass track = tracks[i] as JSONClass;
            if (track == null || !track.HasKey("Triggers"))
            {
                continue;
            }
            JSONArray entries = track["Triggers"] as JSONArray;
            if (entries == null)
            {
                continue;
            }
            for (int e = 0; e < entries.Count; e++)
            {
                JSONClass entry = entries[e] as JSONClass;
                if (entry == null || !entry.HasKey("startTime"))
                {
                    continue;
                }
                float time;
                if (!float.TryParse(entry["startTime"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out time))
                {
                    _relaxError = "Could not read a trigger time from the clip.";
                    return false;
                }
                if (!RememberTime(time))
                {
                    return false;
                }
            }
            if (!RememberTime(0f))
            {
                return false;
            }
            if (!RememberTime(_lengthMs / 1000f))
            {
                return false;
            }
        }
        return true;
    }

    private bool CollectTargetTimes(JSONClass clip, string arrayKey, bool controllers)
    {
        if (clip == null || !clip.HasKey(arrayKey))
        {
            return true;
        }
        JSONArray targets = clip[arrayKey] as JSONArray;
        if (targets == null)
        {
            return true;
        }
        for (int i = 0; i < targets.Count; i++)
        {
            JSONClass target = targets[i] as JSONClass;
            if (target == null)
            {
                continue;
            }
            if (controllers)
            {
                for (int c = 0; c < ControllerCurves.Length; c++)
                {
                    if (!target.HasKey(ControllerCurves[c]))
                    {
                        continue;
                    }
                    if (!AddCurveTimes(target[ControllerCurves[c]]))
                    {
                        return false;
                    }
                }
            }
            else if (target.HasKey("Value"))
            {
                if (!AddCurveTimes(target["Value"]))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private bool AddCurveTimes(JSONNode node)
    {
        if (node == null)
        {
            return true;
        }
        JSONArray array = node as JSONArray;
        if (array != null)
        {
            for (int i = 0; i < array.Count; i++)
            {
                JSONNode item = array[i];
                if (item == null)
                {
                    continue;
                }
                float time;
                if (!TryKeyframeTime(item, out time))
                {
                    string sample = item.Value;
                    if (sample != null && sample.Length > 24)
                    {
                        sample = sample.Substring(0, 24);
                    }
                    _relaxError = "Could not read a key time from the clip. Sample \"" + sample + "\".";
                    return false;
                }
                if (!RememberTime(time))
                {
                    return false;
                }
            }
            return true;
        }
        JSONClass legacy = node as JSONClass;
        if (legacy != null)
        {
            if (!legacy.HasKey("keys"))
            {
                return true;
            }
            return AddCurveTimes(legacy["keys"]);
        }
        string raw = node.Value;
        if (string.IsNullOrEmpty(raw))
        {
            return true;
        }
        int start = 0;
        for (int i = 0; i <= raw.Length; i++)
        {
            if (i != raw.Length && raw[i] != ';')
            {
                continue;
            }
            if (i > start)
            {
                string piece = raw.Substring(start, i - start);
                int comma = piece.IndexOf(',');
                string tText = comma >= 0 ? piece.Substring(0, comma) : piece;
                float time;
                if (!float.TryParse(tText, NumberStyles.Float, CultureInfo.InvariantCulture, out time))
                {
                    _relaxError = "Could not read a key time from the clip.";
                    return false;
                }
                if (!RememberTime(time))
                {
                    return false;
                }
            }
            start = i + 1;
        }
        return true;
    }

    private bool RememberTime(float time)
    {
        if (float.IsNaN(time) || float.IsInfinity(time))
        {
            _relaxError = "A key time could not be read.";
            return false;
        }
        if (time < 0f)
        {
            return true;
        }
        float limit = (_lengthMs / 1000f) + 1f;
        if (time > limit)
        {
            _relaxError = "A key time is outside the clip: " + time.ToString("F4", CultureInfo.InvariantCulture) + "s.";
            return false;
        }
        int ms = Mathf.RoundToInt(time * 1000f);
        if (ms < 0)
        {
            ms = 0;
        }
        _relaxTimes[ms] = true;
        return true;
    }

    private static bool TryKeyframeTime(JSONNode item, out float time)
    {
        time = 0f;
        if (item == null)
        {
            return false;
        }
        JSONClass obj = item as JSONClass;
        if (obj != null)
        {
            string text = JsonString(obj, "t");
            if (text.Length == 0)
            {
                text = JsonString(obj, "time");
            }
            if (text.Length == 0)
            {
                return false;
            }
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out time);
        }
        string raw = item.Value;
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }
        return TryDecodeKeyTime(raw, out time);
    }

    private static bool TryDecodeKeyTime(string encoded, out float time)
    {
        time = 0f;
        if (string.IsNullOrEmpty(encoded) || encoded.Length < 9)
        {
            return false;
        }
        char flag = encoded[0];
        if (flag < 'A' || flag > 'D')
        {
            return false;
        }
        int flags = flag - 'A';
        int hexLen = 8;
        if ((flags & 1) != 0)
        {
            hexLen += 8;
        }
        if ((flags & 2) != 0)
        {
            hexLen += 2;
        }
        if (encoded.Length != 1 + hexLen)
        {
            return false;
        }
        return TryHexFloat(encoded.Substring(1, 8), out time);
    }

    private static bool TryHexFloat(string hex, out float time)
    {
        time = 0f;
        if (hex == null || hex.Length != 8)
        {
            return false;
        }
        byte[] bytes = new byte[4];
        for (int i = 0; i < 4; i++)
        {
            int value;
            if (!int.TryParse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
            {
                return false;
            }
            bytes[i] = (byte)value;
        }
        time = BitConverter.ToSingle(bytes, 0);
        return true;
    }

    private bool TryCopyClipJson(out string json)
    {
        json = null;
        if (!TryReadLength())
        {
            return false;
        }
        JSONClass clip;
        if (!TryCurrentClip(out clip) || clip == null)
        {
            return false;
        }
        json = clip.ToString();
        return !string.IsNullOrEmpty(json);
    }

    private void LogClipMatch(string label)
    {
        string savedError = _relaxError;
        string now;
        bool copied = TryCopyClipJson(out now);
        _relaxError = savedError;
        if (!copied)
        {
            Log(label + ", the clip could not be read back.");
            return;
        }
        if (now == _relaxClipJson)
        {
            Log(label + ", the clip matches the pre-run copy.");
        }
        else
        {
            Log(label + ", the clip does not match the pre-run copy.");
        }
    }

    private bool TryCurrentClip(out JSONClass clip)
    {
        clip = null;
        if (_timeline == null)
        {
            _relaxError = "Timeline is missing.";
            return false;
        }
        try
        {
            JSONNode root = _timeline.GetJSON();
            if (root == null)
            {
                _relaxError = "GetJSON returned null.";
                return false;
            }
            JSONClass rootClass = root as JSONClass;
            if (rootClass == null || !rootClass.HasKey("Animation"))
            {
                _relaxError = "GetJSON has no Animation.";
                return false;
            }
            JSONClass animation = rootClass["Animation"] as JSONClass;
            if (animation == null || !animation.HasKey("Clips"))
            {
                _relaxError = "Animation.Clips is missing.";
                return false;
            }
            JSONArray clips = animation["Clips"] as JSONArray;
            string note;
            if (!TryPickClip(clips, out clip, out note))
            {
                _relaxError = _error == null ? "Could not tell which clip is current." : _error;
                return false;
            }
            return clip != null;
        }
        catch (Exception e)
        {
            _relaxError = "GetJSON failed: " + e.Message;
            return false;
        }
    }

    private sealed class ClipChoice
    {
        public string Segment;
        public string Layer;
        public string Name;
        public string Label;
        public string BaseLabel;
        public int LengthMs;
        public bool HasLength;
    }
}

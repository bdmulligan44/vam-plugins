using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using SimpleJSON;
using MVR.FileManagementSecure;

namespace BDMulligan
{
    public class ExpressionStack : MVRScript
    {
        private const string PhaseNone = "None";
        private const string PhaseBlend = "Blend";
        private const string PhaseLevel1 = "Level1";
        private const string PhasePushHold = "PushHold";
        private const string PhaseBlendToNone = "BlendToNone";
        private const string StateNone = "None";
        private const string CsvDir = "Saves/PluginData/ExpressionStack";
        private const string TemplatesDir = CsvDir + "/templates";
        private const string StatesDir = CsvDir + "/states";
        private const string CsvExt = "csv";
        private const string NoTemplateChoice = "(none)";
        private const string SceneTemplateName = "(scene)";
        private const string BuiltinTemplateName = "Neutral";
        private const string DefaultTemplateName = "default";
        private const int AssignedPageSize = 6;
        private const string RegionAll = "All";

        private JSONStorableString _statusJSON;
        private JSONStorableBool _loggingJSON;
        // UI only. Not registered, so it is not saved with the scene.
        private JSONStorableBool _backupBeforeLoadJSON;
        private JSONStorableString _poseListJSON;
        private JSONStorableStringChooser _stateChooser;
        private JSONStorableStringChooser _levelChooser;
        private JSONStorableStringChooser _slotChooser;
        private JSONStorableStringChooser _morphChooser;
        private JSONStorableStringChooser _regionChooser;
        private JSONStorableFloat _morphValueJSON;
        private JSONStorableFloat _holdJSON;
        private JSONStorableFloat _blendInJSON;
        private JSONStorableFloat _blendOutJSON;
        private JSONStorableUrl _exportConfigUrl;
        private JSONStorableUrl _importConfigUrl;
        private JSONStorableUrl _exportMorphsUrl;
        // Browse only. Not registered, so they are not in the scene JSON.
        private JSONStorableUrl _exportStateUrl;
        private JSONStorableUrl _importStateUrl;
        // UI only. Not registered, so it is not in the scene JSON and not a trigger target.
        private JSONStorableStringChooser _templateChooser;
        private string _templateName = BuiltinTemplateName;
        private bool _sceneStorePresent;
        private bool _skipDefaultLoad;
        private JSONStorableStringChooser _playStateChooser;
        private JSONStorableStringChooser _playLevelChooser;
        private readonly List<JSONStorableAction> _stateActions = new List<JSONStorableAction>();
        private string _removedWarning;
        private bool _firstRestorePending = true;
        private string _lastTrigger = "";
        private PoseStore _store;
        private readonly Dictionary<string, DAZMorph> _morphsByLabel = new Dictionary<string, DAZMorph>();
        private readonly List<string> _morphLabels = new List<string>();
        private readonly Dictionary<string, float> _morphBases = new Dictionary<string, float>();
        private bool _autoExpressionsWasEnabled;
        private bool _autoExpressionsOverridden;
        private bool _editorLive;
        private bool _suppressMorphValueCallback;
        private bool _suppressTimingCallback;
        private bool _suppressEditorFace;
        private bool _suppressAssignedCallback;
        private bool _suppressRegionCallback;
        private readonly List<string> _regionChoices = new List<string>();
        private readonly List<AssignedSliderRow> _assignedRows = new List<AssignedSliderRow>();
        private UIDynamicButton _assignedPrevButton;
        private UIDynamicButton _assignedNextButton;
        private int _assignedPage;
        private string _assignedSlotKey = "";
        private bool _saveHandlersBound;
        private DAZMorph _previewMorph;
        private string _previewLabel;
        // In-memory slot clipboard. Not written by GetJSON. Empty after a reload.
        private bool _clipboardSet;
        private string _clipboardState = "";
        private int _clipboardLevel = 1;
        private int _clipboardSlot = 1;
        private readonly List<MorphEntry> _clipboardMorphs = new List<MorphEntry>();
        private string _slotFeedback;
        private bool _inited;
        private string _phase = PhaseNone;
        private string _activeState = StateNone;
        private int _activeLevel = 1;
        private int _activeSlot;
        private float _blendElapsed;
        private float _blendDuration;
        private float _holdElapsed;
        private float _holdDuration;
        private string _afterBlendPhase = PhaseNone;
        private readonly Dictionary<string, float> _blendFrom = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _blendTo = new Dictionary<string, float>();
        private readonly List<string> _blendKeys = new List<string>();
        private readonly List<int> _filledSlotsScratch = new List<int>();
        private bool _destroyed;
        private bool _savingScene;
        private Coroutine _disableBlendCo;

        private static readonly string[] PoseRegions = new string[] { "Pose", "Expressions" };
        private static readonly string[] IncludeMorphNames = new string[] { "Pupils Dialate", "Eye Roll Back_DD" };
        private static readonly string[] ExcludeMorphNames = new string[] { "Jaw Side-Side" };
        private static readonly string[] ExcludeRegions = new string[]
        {
            "Arms",
            "Body",
            "Chest",
            "Finger",
            "Hip",
            "Legs",
            "Neck",
            "Feet",
            "Waist",
            "Torso",
            "Hands",
            "Eyes Closed Left",
            "Eyes Closed Right",
            "Mouth Smile Simple Left",
            "Mouth Smile Simple Right",
            "Pose Controls/JCM"
        };

        public override void Init()
        {
            try
            {
                pluginLabelJSON.val = "ExpressionStack";
                _store = PoseStore.CreateFallback();
                _statusJSON = new JSONStorableString("status", "Loading...");

                if (containingAtom == null || containingAtom.type != "Person")
                {
                    UIDynamicTextField failField = CreateTextField(_statusJSON, false);
                    failField.height = 140f;
                    string atomType = containingAtom == null ? "none" : containingAtom.type;
                    string msg = "Add to a Person atom, not " + atomType + ".";
                    SetStatus(msg);
                    SuperController.LogError("ExpressionStack: " + msg);
                    enabled = false;
                    return;
                }

                RegisterNoneAction();
                SyncStateActions();
                DisableAutoExpressions();
                BuildMorphBrowser();
                UIDynamicTextField statusField = CreateTextField(_statusJSON, false);
                statusField.height = 140f;
                _loggingJSON = new JSONStorableBool("Enable Logging", false);
                CreateToggle(_loggingJSON, false);
                _backupBeforeLoadJSON = new JSONStorableBool("Backup before Load/Import", false);
                CreateToggle(_backupBeforeLoadJSON, false);
                CreatePlayControls();
                CreateCsvButtons();
                CreateEditorShell();
                BindSaveHandlers();
                _editorLive = true;
                _inited = true;
                StartCoroutine(LoadDefaultTemplateWhenReady());
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack.Init: " + e);
            }
        }

        private void RegisterNoneAction()
        {
            RegisterFixedAction("Set State: None");
        }

        private void RegisterFixedAction(string actionName)
        {
            string captured = actionName;
            JSONStorableAction action = new JSONStorableAction(captured, delegate
            {
                OnTrigger(captured);
            });
            RegisterAction(action);
        }

        private void SyncStateActions()
        {
            for (int i = 0; i < _stateActions.Count; i++)
            {
                JSONStorableAction action = _stateActions[i];
                if (action == null)
                {
                    continue;
                }
                try
                {
                    DeregisterAction(action);
                }
                catch (Exception e)
                {
                    SuperController.LogError("ExpressionStack: deregister '" + action.name + "': " + e);
                }
            }
            _stateActions.Clear();

            if (_store == null)
            {
                return;
            }
            for (int i = 0; i < _store.StateCount; i++)
            {
                string state = _store.StateAt(i);
                RegisterStateAction("Set State: " + state);
                RegisterStateAction("Push: " + state + " 2");
                RegisterStateAction("Push: " + state + " 3");
            }
        }

        private void RegisterStateAction(string actionName)
        {
            if (GetAction(actionName) != null)
            {
                SuperController.LogError("ExpressionStack: '" + actionName + "' is already registered.");
                return;
            }
            string captured = actionName;
            JSONStorableAction action = new JSONStorableAction(captured, delegate
            {
                OnTrigger(captured);
            });
            RegisterAction(action);
            _stateActions.Add(action);
        }

        private void CreatePlayControls()
        {
            List<string> states = _store != null ? _store.CopyStateNames() : new List<string>();
            if (states.Count == 0)
            {
                states.Add("Neutral");
            }
            _playStateChooser = new JSONStorableStringChooser("playState", states, states[0], "State");
            _playStateChooser.isStorable = false;
            _playStateChooser.isRestorable = false;
            _playStateChooser.displayChoices = states;
            CreateScrollablePopup(_playStateChooser, false);

            List<string> levels = PlayLevels();
            _playLevelChooser = new JSONStorableStringChooser("playLevel", levels, "1", "Level");
            _playLevelChooser.isStorable = false;
            _playLevelChooser.isRestorable = false;
            CreateScrollablePopup(_playLevelChooser, false);

            UIDynamicButton playButton = CreateButton("Play", false);
            playButton.button.onClick.AddListener(OnPlayClicked);

            UIDynamicButton noneButton = CreateButton("Set State: None", false);
            noneButton.button.onClick.AddListener(OnNoneClicked);
        }

        private static List<string> PlayLevels()
        {
            List<string> levels = new List<string>();
            levels.Add("1");
            levels.Add("2");
            levels.Add("3");
            return levels;
        }

        private void OnPlayClicked()
        {
            string state = ChooserVal(_playStateChooser, "");
            int level = ParseOneToThree(ChooserVal(_playLevelChooser, "1"), 1);
            if (level <= 1)
            {
                FireAction("Set State: " + state);
            }
            else
            {
                FireAction("Push: " + state + " " + level);
            }
        }

        private void OnNoneClicked()
        {
            FireAction("Set State: None");
        }

        private void FireAction(string actionName)
        {
            JSONStorableAction action = GetAction(actionName);
            if (action != null && action.actionCallback != null)
            {
                action.actionCallback();
            }
            else
            {
                OnTrigger(actionName);
            }
        }

        private void ApplyLoadedStore(PoseStore parsed, bool warnRemoved)
        {
            string warning = null;
            if (warnRemoved)
            {
                warning = BuildRemovedWarning(_store, parsed);
            }
            bool namesChanged = _store == null || parsed == null || !_store.SameNames(parsed);
            _removedWarning = warning;
            if (!string.IsNullOrEmpty(warning))
            {
                LogInfo(warning);
            }
            _store = parsed;
            SyncStateActions();
            SyncChoosers(namesChanged);
            _assignedSlotKey = "";
            RefreshPoseList();
            SyncSliderFromSelection();
            SyncTimingsFromSelection();
        }

        private static string BuildRemovedWarning(PoseStore previous, PoseStore next)
        {
            if (previous == null || next == null)
            {
                return null;
            }
            List<string> removed = new List<string>();
            for (int i = 0; i < previous.StateCount; i++)
            {
                string state = previous.StateAt(i);
                if (next.HasExactState(state))
                {
                    continue;
                }
                removed.Add("Set State: " + state);
                removed.Add("Push: " + state + " 2");
                removed.Add("Push: " + state + " 3");
            }
            if (removed.Count == 0)
            {
                return null;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append("ExpressionStack: removed ");
            for (int i = 0; i < removed.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(removed[i]);
            }
            sb.Append(". Triggers bound to these now do nothing.");
            return sb.ToString();
        }

        private void SyncChoosers(bool resetAuthor)
        {
            RefreshPlayChoices();
            if (_stateChooser == null || _store == null || _store.StateCount == 0)
            {
                return;
            }
            List<string> names = _store.CopyStateNames();
            _stateChooser.choices = new List<string>();
            _stateChooser.choices = names;
            _stateChooser.displayChoices = names;
            string keep = names[0];
            if (!resetAuthor)
            {
                for (int i = 0; i < names.Count; i++)
                {
                    if (names[i] == _stateChooser.val)
                    {
                        keep = _stateChooser.val;
                        break;
                    }
                }
            }
            _stateChooser.val = keep;
            if (!resetAuthor)
            {
                return;
            }
            if (_levelChooser != null)
            {
                _levelChooser.val = "1";
            }
            if (_slotChooser != null)
            {
                _slotChooser.val = "1";
            }
        }

        private void RefreshPlayChoices()
        {
            if (_playStateChooser == null || _store == null || _store.StateCount == 0)
            {
                return;
            }
            List<string> names = _store.CopyStateNames();
            string current = _playStateChooser.val;
            _playStateChooser.choices = new List<string>();
            _playStateChooser.choices = names;
            _playStateChooser.displayChoices = names;
            string keep = names[0];
            for (int i = 0; i < names.Count; i++)
            {
                if (names[i] == current)
                {
                    keep = current;
                    break;
                }
            }
            _playStateChooser.val = keep;

            if (_playLevelChooser == null)
            {
                return;
            }
            List<string> levels = PlayLevels();
            string level = _playLevelChooser.val;
            _playLevelChooser.choices = new List<string>();
            _playLevelChooser.choices = levels;
            if (level != "1" && level != "2" && level != "3")
            {
                level = "1";
            }
            _playLevelChooser.val = level;
        }

        private void CreateCsvButtons()
        {
            EnsureCsvDir();
            EnsureTemplatesDir();
            EnsureStatesDir();
            string parent = CsvDir + "/";
            string library = TemplatesDir + "/";

            List<string> initial = new List<string>();
            initial.Add(NoTemplateChoice);
            _templateChooser = new JSONStorableStringChooser("template", initial, NoTemplateChoice, "Template");
            _templateChooser.isStorable = false;
            _templateChooser.isRestorable = false;
            CreateScrollablePopup(_templateChooser, false);
            FillTemplateChooser("");

            UIDynamicButton loadTemplateButton = CreateButton("Load", false);
            loadTemplateButton.button.onClick.AddListener(OnLoadTemplateClicked);
            UIDynamicButton refreshTemplatesButton = CreateButton("Refresh", false);
            refreshTemplatesButton.button.onClick.AddListener(OnRefreshTemplatesClicked);

            _exportConfigUrl = NewCsvUrl("exportConfig", library);
            _exportConfigUrl.beginBrowseWithObjectCallback = new JSONStorableUrl.BeginBrowseWithObjectCallback(OnBeginSaveBrowse);
            _exportConfigUrl.endBrowseWithObjectCallback = new JSONStorableUrl.EndBrowseWithObjectCallback(OnExportConfigEnded);

            _importConfigUrl = NewCsvUrl("importConfig", parent);
            _importConfigUrl.beginBrowseWithObjectCallback = new JSONStorableUrl.BeginBrowseWithObjectCallback(OnBeginLoadBrowse);
            _importConfigUrl.endBrowseWithObjectCallback = new JSONStorableUrl.EndBrowseWithObjectCallback(OnImportConfigEnded);

            _exportMorphsUrl = NewCsvUrl("exportMorphs", parent);
            _exportMorphsUrl.beginBrowseWithObjectCallback = new JSONStorableUrl.BeginBrowseWithObjectCallback(OnBeginSaveBrowse);
            _exportMorphsUrl.endBrowseWithObjectCallback = new JSONStorableUrl.EndBrowseWithObjectCallback(OnExportMorphsEnded);

            UIDynamicButton exportConfigButton = CreateButton("Save template", false);
            _exportConfigUrl.RegisterFileBrowseButton(exportConfigButton.button);

            UIDynamicButton importConfigButton = CreateButton("Import CSV", false);
            _importConfigUrl.RegisterFileBrowseButton(importConfigButton.button);

            UIDynamicButton exportMorphsButton = CreateButton("Export ALL morphs", false);
            _exportMorphsUrl.RegisterFileBrowseButton(exportMorphsButton.button);
        }

        private static JSONStorableUrl NewCsvUrl(string name, string suggestedPath)
        {
            JSONStorableUrl url = new JSONStorableUrl(name, string.Empty, CsvExt, suggestedPath);
            url.allowFullComputerBrowse = true;
            url.allowBrowseAboveSuggestedPath = true;
            url.hideExtension = false;
            url.showDirs = true;
            url.isStorable = false;
            url.isRestorable = false;
            return url;
        }

        private void OnBeginSaveBrowse(JSONStorableUrl jsu)
        {
            string fileName = _templateName + ".csv";
            if (jsu == _exportMorphsUrl)
            {
                EnsureCsvDir();
                fileName = "ExpressionStack_all_morphs.csv";
            }
            else
            {
                EnsureTemplatesDir();
            }
            AttachCsvShortcuts(jsu);
            StartCoroutine(SetSaveFileBrowserName(fileName));
        }

        private void OnBeginLoadBrowse(JSONStorableUrl jsu)
        {
            EnsureCsvDir();
            AttachCsvShortcuts(jsu);
        }

        private void AttachCsvShortcuts(JSONStorableUrl jsu)
        {
            if (jsu == null)
            {
                return;
            }
            try
            {
                jsu.shortCuts = FileManagerSecure.GetShortCutsForDirectory(CsvDir, true, true, true);
            }
            catch (Exception e)
            {
                LogInfo("csv shortcuts: " + e);
            }
        }

        private IEnumerator SetSaveFileBrowserName(string fileName)
        {
            yield return null;
            if (SuperController.singleton == null || SuperController.singleton.mediaFileBrowserUI == null)
            {
                yield break;
            }
            uFileBrowser.FileBrowser browser = SuperController.singleton.mediaFileBrowserUI;
            browser.browseVarFilesAsDirectories = false;
            browser.SetTextEntry(true);
            if (browser.fileEntryField != null)
            {
                browser.fileEntryField.text = fileName;
            }
            browser.ActivateFileNameField();
        }

        private void OnExportConfigEnded(JSONStorableUrl jsu)
        {
            string path = jsu != null ? jsu.val : "";
            if (jsu != null)
            {
                jsu.val = "";
            }
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            try
            {
                path = PrepareCsvWritePath(path);
                if (_store == null)
                {
                    SuperController.LogError("ExpressionStack: save template failed, store is not ready.");
                    return;
                }
                FileManagerSecure.WriteAllText(path, _store.ToConfigCsv());
                _skipDefaultLoad = true;
                _templateName = FileStem(path);
                _lastTrigger = "Save template";
                FillTemplateChooser(_templateName);
                RefreshStatus();
                LogInfo("saved template to " + path + " (" + PoseCountText() + ")");
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack: save template failed: " + e);
            }
        }

        private void OnExportMorphsEnded(JSONStorableUrl jsu)
        {
            string path = jsu != null ? jsu.val : "";
            if (jsu != null)
            {
                jsu.val = "";
            }
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            try
            {
                path = PrepareCsvWritePath(path);
                FileManagerSecure.WriteAllText(path, BuildMorphWorksheetCsv());
                _lastTrigger = "Export ALL morphs";
                RefreshStatus();
                LogInfo("exported morph worksheet to " + path + " (" + _morphLabels.Count + " morphs)");
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack: export ALL morphs failed: " + e);
            }
        }

        private void OnImportConfigEnded(JSONStorableUrl jsu)
        {
            string path = jsu != null ? jsu.val : "";
            if (jsu != null)
            {
                jsu.val = "";
            }
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            LoadConfigFromPath(path, "Import CSV");
        }

        private void OnLoadTemplateClicked()
        {
            string name = ChooserVal(_templateChooser, "");
            if (string.IsNullOrEmpty(name) || name == NoTemplateChoice)
            {
                _lastTrigger = "No template to load";
                RefreshStatus();
                return;
            }
            string path = ResolveTemplatePath(name);
            if (string.IsNullOrEmpty(path))
            {
                RefuseConfigLoad("ExpressionStack: Load refused, file not found.");
                return;
            }
            LoadConfigFromPath(path, "Load");
        }

        private void OnRefreshTemplatesClicked()
        {
            string keep = ChooserVal(_templateChooser, "");
            FillTemplateChooser(keep);
        }

        private void LoadConfigFromPath(string path, string actionLabel)
        {
            _skipDefaultLoad = true;
            try
            {
                PoseStore parsed;
                string error;
                if (!TryParseTemplateFile(path, out parsed, out error))
                {
                    RefuseConfigLoad("ExpressionStack: " + actionLabel + " refused: " + error);
                    return;
                }

                string backupNote = "";
                if (_backupBeforeLoadJSON != null && _backupBeforeLoadJSON.val)
                {
                    string backupPath = WriteConfigBackup();
                    if (string.IsNullOrEmpty(backupPath))
                    {
                        RefuseConfigLoad("ExpressionStack: " + actionLabel + " refused, backup failed. Live store unchanged.");
                        return;
                    }
                    backupNote = ", backup " + backupPath;
                }

                RestoreTouchedMorphs();
                ResetEngine();
                _templateName = FileStem(path);
                _lastTrigger = actionLabel;
                ApplyLoadedStore(parsed, true);
                _firstRestorePending = false;
                if (_editorLive && EditorMayTouchFace())
                {
                    ApplySlotPreview();
                }
                RefreshStatus();
                LogInfo(
                    actionLabel + " from " + path
                    + " (" + PoseCountText() + ")" + backupNote);
            }
            catch (Exception e)
            {
                RefuseConfigLoad("ExpressionStack: " + actionLabel + " failed: " + e.Message);
            }
        }

        private void RefuseConfigLoad(string message)
        {
            SuperController.LogError(message);
            _removedWarning = null;
            RefreshStatus();
        }

        private IEnumerator LoadDefaultTemplateWhenReady()
        {
            yield return null;
            if (_destroyed || !_inited || _sceneStorePresent || _skipDefaultLoad)
            {
                yield break;
            }
            LoadDefaultTemplate();
        }

        private void LoadDefaultTemplate()
        {
            _skipDefaultLoad = true;
            string path = ResolveTemplatePath(DefaultTemplateName);
            PoseStore parsed = null;
            string error = null;
            if (string.IsNullOrEmpty(path) || !TryParseTemplateFile(path, out parsed, out error))
            {
                string why = error;
                if (string.IsNullOrEmpty(why) || why == "file not found")
                {
                    why = "is missing";
                }
                else
                {
                    why = "refused: " + why;
                }
                LogInfo("ExpressionStack: default.csv " + why + ". Using built-in Neutral.");
                _templateName = BuiltinTemplateName;
                RefreshStatus();
                return;
            }

            _templateName = DefaultTemplateName;
            ApplyLoadedStore(parsed, false);
            _firstRestorePending = false;
            FillTemplateChooser(DefaultTemplateName);
            RefreshStatus();
            LogInfo("ExpressionStack: loaded templates/default.csv");
        }

        private string WriteConfigBackup()
        {
            try
            {
                EnsureCsvDir();
                if (_store == null)
                {
                    return null;
                }
                string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
                string path = CsvDir + "/backup_" + stamp + ".csv";
                path = FileManagerSecure.NormalizePath(path);
                FileManagerSecure.WriteAllText(path, _store.ToConfigCsv());
                return path;
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack: backup failed: " + e);
                return null;
            }
        }

        private void OnBeginExportStateBrowse(JSONStorableUrl jsu)
        {
            EnsureStatesDir();
            AttachCsvShortcuts(jsu);
            string state = ChooserVal(_stateChooser, "state");
            StartCoroutine(SetSaveFileBrowserName(state + ".csv"));
        }

        private void OnBeginImportStateBrowse(JSONStorableUrl jsu)
        {
            EnsureStatesDir();
            AttachCsvShortcuts(jsu);
        }

        private void OnExportStateEnded(JSONStorableUrl jsu)
        {
            string path = jsu != null ? jsu.val : "";
            if (jsu != null)
            {
                jsu.val = "";
            }
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            try
            {
                path = PrepareCsvWritePath(path);
                string state = ChooserVal(_stateChooser, "");
                if (_store == null || string.IsNullOrEmpty(state))
                {
                    SuperController.LogError("ExpressionStack: export state failed, store is not ready.");
                    return;
                }
                PoseStore one = _store.CopyState(state);
                if (one == null)
                {
                    SuperController.LogError("ExpressionStack: export state failed, '" + state + "' is not in the template.");
                    return;
                }
                FileManagerSecure.WriteAllText(path, one.ToConfigCsv());
                _lastTrigger = "Exported state " + state;
                RefreshStatus();
                LogInfo("exported state " + state + " to " + path);
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack: export state failed: " + e);
            }
        }

        private void OnImportStateEnded(JSONStorableUrl jsu)
        {
            string path = jsu != null ? jsu.val : "";
            if (jsu != null)
            {
                jsu.val = "";
            }
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            ImportStateFromPath(path);
        }

        private void ImportStateFromPath(string path)
        {
            PoseStore parsed;
            string error;
            if (!TryParseTemplateFile(path, out parsed, out error))
            {
                if (string.IsNullOrEmpty(error))
                {
                    error = "unreadable CSV";
                }
                RefuseStateEdit("Import State refused: " + error);
                return;
            }
            if (parsed == null || parsed.StateCount != 1)
            {
                int found = parsed == null ? 0 : parsed.StateCount;
                RefuseStateEdit("State file must contain exactly 1 state (found " + found + ")");
                return;
            }

            string name = parsed.StateAt(0);
            if (_store != null && _store.HasStateIgnoreCase(name))
            {
                RefuseStateEdit(
                    "State '" + name + "' already exists. Rename it in the file or delete the existing state");
                return;
            }
            int have = _store == null ? 0 : _store.StateCount;
            if (have >= PoseStore.MaxStates)
            {
                RefuseStateEdit("Template already has 6 states (the maximum). Delete a state first");
                return;
            }
            if (_store == null)
            {
                RefuseStateEdit("Import State refused: store is not ready.");
                return;
            }

            PoseStore merged = _store.AppendState(parsed);
            if (merged == null)
            {
                RefuseStateEdit("Import State refused: could not add '" + name + "'.");
                return;
            }

            _skipDefaultLoad = true;
            _store = merged;
            _removedWarning = null;
            SyncStateActions();
            SyncChoosers(false);
            _assignedSlotKey = "";
            if (_stateChooser != null)
            {
                _stateChooser.val = name;
            }
            _lastTrigger = "Imported state " + name + " (" + merged.StateCount + "/6 states)";
            RefreshPoseList();
            SyncSliderFromSelection();
            SyncTimingsFromSelection();
            RefreshStatus();
            LogInfo("imported state " + name + " from " + path + " (" + merged.StateCount + "/6)");
        }

        private void OnDeleteStateClicked()
        {
            string state = ChooserVal(_stateChooser, "");
            if (_store == null || _store.StateCount < 2)
            {
                RefuseStateEdit("Can't delete the last state");
                return;
            }
            if (string.IsNullOrEmpty(state) || !_store.HasExactState(state))
            {
                RefuseStateEdit("Delete state refused: '" + state + "' is not in the template.");
                return;
            }

            string safety = WriteDeletedStateCopy(state);
            if (string.IsNullOrEmpty(safety))
            {
                return;
            }

            // Blend out before the state leaves the store. A normal None press is
            // ignored during Play's blend lockout, which would leave the face
            // on the removed state.
            bool onFace = _activeState == state;
            if (onFace)
            {
                BeginBlendToNone();
            }

            PoseStore next = _store.WithoutState(state);
            if (next == null)
            {
                RefuseStateEdit("Delete state refused: could not remove '" + state + "'.");
                return;
            }

            string warning = BuildRemovedWarning(_store, next);
            _skipDefaultLoad = true;
            _store = next;
            _removedWarning = warning;
            if (!string.IsNullOrEmpty(warning))
            {
                LogInfo(warning);
            }
            SyncStateActions();
            _suppressEditorFace = onFace;
            try
            {
                SyncChoosers(true);
                if (_playStateChooser != null && _store.StateCount > 0)
                {
                    _playStateChooser.val = _store.StateAt(0);
                }
            }
            finally
            {
                _suppressEditorFace = false;
            }
            _assignedSlotKey = "";
            _lastTrigger = "Deleted state " + state;
            RefreshPoseList();
            SyncSliderFromSelection();
            SyncTimingsFromSelection();
            RefreshStatus();
            LogInfo("deleted state " + state + ", safety copy " + safety);
        }

        private string WriteDeletedStateCopy(string state)
        {
            try
            {
                EnsureCsvDir();
                if (_store == null)
                {
                    RefuseStateEdit("Delete state refused, safety copy failed: store is not ready.");
                    return null;
                }
                PoseStore one = _store.CopyState(state);
                if (one == null)
                {
                    RefuseStateEdit("Delete state refused, safety copy failed: '" + state + "' is not in the template.");
                    return null;
                }
                string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
                string path = CsvDir + "/deleted_" + state + "_" + stamp + ".csv";
                path = FileManagerSecure.NormalizePath(path);
                FileManagerSecure.WriteAllText(path, one.ToConfigCsv());
                return path;
            }
            catch (Exception e)
            {
                RefuseStateEdit("Delete state refused, safety copy failed: " + e.Message);
                return null;
            }
        }

        private void RefuseStateEdit(string statusMessage)
        {
            SuperController.LogError("ExpressionStack: " + statusMessage);
            _lastTrigger = statusMessage;
            RefreshStatus();
        }

        private string BuildMorphWorksheetCsv()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("id,value,region,min,max,has_morph_formulas,drives\n");
            for (int i = 0; i < _morphLabels.Count; i++)
            {
                string id = _morphLabels[i];
                float value = 0f;
                string region = "";
                float min = -1f;
                float max = 1f;
                bool hasMorphFormulas = false;
                string drives = "";
                DAZMorph morph;
                if (_morphsByLabel.TryGetValue(id, out morph) && morph != null)
                {
                    value = morph.morphValue;
                    region = morph.region != null ? morph.region : "";
                    MorphLimits(morph, out min, out max);
                    hasMorphFormulas = morph.hasFormulas && morph.hasMorphValueFormulas;
                    drives = MorphDrives(morph);
                }
                sb.Append(CsvEscape(id));
                sb.Append(',');
                sb.Append(FormatCsvFloat(value));
                sb.Append(',');
                sb.Append(CsvEscape(region));
                sb.Append(',');
                sb.Append(FormatCsvFloat(min));
                sb.Append(',');
                sb.Append(FormatCsvFloat(max));
                sb.Append(',');
                sb.Append(hasMorphFormulas ? "true" : "false");
                sb.Append(',');
                sb.Append(CsvEscape(drives));
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static void MorphLimits(DAZMorph morph, out float min, out float max)
        {
            min = -1f;
            max = 1f;
            if (morph == null)
            {
                return;
            }
            if (morph.jsonFloat != null)
            {
                min = morph.jsonFloat.min;
                max = morph.jsonFloat.max;
                return;
            }
            min = morph.min;
            max = morph.max;
        }

        private static string MorphDrives(DAZMorph morph)
        {
            if (morph == null || !morph.hasFormulas || !morph.hasMorphValueFormulas || morph.formulas == null)
            {
                return "";
            }
            StringBuilder sb = new StringBuilder();
            foreach (DAZMorphFormula formula in morph.formulas)
            {
                if (formula == null || formula.targetType != DAZMorphFormulaTargetType.MorphValue)
                {
                    continue;
                }
                if (string.IsNullOrEmpty(formula.target))
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append(';');
                }
                sb.Append(formula.target);
            }
            return sb.ToString();
        }

        private static string PrepareCsvWritePath(string path)
        {
            path = NormalizeCsvPath(path);
            if (!path.ToLower().EndsWith(".csv"))
            {
                path = path + ".csv";
            }
            string dir = ParentDir(path);
            if (!string.IsNullOrEmpty(dir) && !FileManagerSecure.DirectoryExists(dir))
            {
                FileManagerSecure.CreateDirectory(dir);
            }
            return path;
        }

        private static string NormalizeCsvPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }
            if (SuperController.singleton != null)
            {
                path = SuperController.singleton.NormalizePath(path);
            }
            return FileManagerSecure.NormalizePath(path);
        }

        private static string ParentDir(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return "";
            }
            int slash = path.LastIndexOfAny(new char[] { '/', '\\' });
            if (slash <= 0)
            {
                return "";
            }
            return path.Substring(0, slash);
        }

        private void EnsureCsvDir()
        {
            try
            {
                if (!FileManagerSecure.DirectoryExists(CsvDir))
                {
                    FileManagerSecure.CreateDirectory(CsvDir);
                }
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack: could not create " + CsvDir + ": " + e);
            }
        }

        private void EnsureTemplatesDir()
        {
            EnsureCsvDir();
            try
            {
                if (!FileManagerSecure.DirectoryExists(TemplatesDir))
                {
                    FileManagerSecure.CreateDirectory(TemplatesDir);
                }
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack: could not create " + TemplatesDir + ": " + e);
            }
        }

        private void EnsureStatesDir()
        {
            EnsureCsvDir();
            try
            {
                if (!FileManagerSecure.DirectoryExists(StatesDir))
                {
                    FileManagerSecure.CreateDirectory(StatesDir);
                }
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack: could not create " + StatesDir + ": " + e);
            }
        }

        // Library helpers. They do not read or write _store and they do not touch the UI.
        private static List<string> ListTemplateNames()
        {
            List<string> names = new List<string>();
            try
            {
                if (!FileManagerSecure.DirectoryExists(TemplatesDir))
                {
                    return names;
                }
                string[] files = FileManagerSecure.GetFiles(TemplatesDir, "*.csv");
                if (files == null)
                {
                    return names;
                }
                for (int i = 0; i < files.Length; i++)
                {
                    string stem = FileStem(files[i]);
                    if (string.IsNullOrEmpty(stem))
                    {
                        continue;
                    }
                    if (stem.IndexOf('/') >= 0 || stem.IndexOf('\\') >= 0)
                    {
                        continue;
                    }
                    bool exists = false;
                    for (int n = 0; n < names.Count; n++)
                    {
                        if (string.Equals(names[n], stem, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                    {
                        names.Add(stem);
                    }
                }
                names.Sort(delegate(string a, string b)
                {
                    return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                });
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack: could not list templates: " + e.Message);
            }
            return names;
        }

        private static string ResolveTemplatePath(string name)
        {
            if (string.IsNullOrEmpty(name) || name == NoTemplateChoice)
            {
                return "";
            }
            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf("..") >= 0)
            {
                return "";
            }
            return NormalizeCsvPath(TemplatesDir + "/" + name + ".csv");
        }

        private static bool TryParseTemplateFile(string path, out PoseStore store, out string error)
        {
            store = null;
            error = null;
            try
            {
                path = NormalizeCsvPath(path);
                if (string.IsNullOrEmpty(path) || !FileManagerSecure.FileExists(path))
                {
                    error = "file not found";
                    return false;
                }
                string text = FileManagerSecure.ReadAllText(path);
                if (!PoseStore.TryParseConfigCsv(text, out store, out error))
                {
                    if (string.IsNullOrEmpty(error))
                    {
                        error = "unreadable CSV";
                    }
                    store = null;
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                store = null;
                return false;
            }
        }

        private static string FileStem(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return "";
            }
            int slash = path.LastIndexOfAny(new char[] { '/', '\\' });
            string file = slash >= 0 ? path.Substring(slash + 1) : path;
            if (file.Length > 4 && file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                file = file.Substring(0, file.Length - 4);
            }
            return file;
        }

        private void FillTemplateChooser(string preferred)
        {
            if (_templateChooser == null)
            {
                return;
            }
            List<string> names = ListTemplateNames();
            if (names.Count == 0)
            {
                names.Add(NoTemplateChoice);
            }
            string select = names[0];
            if (!string.IsNullOrEmpty(preferred) && preferred != NoTemplateChoice)
            {
                for (int i = 0; i < names.Count; i++)
                {
                    if (string.Equals(names[i], preferred, StringComparison.OrdinalIgnoreCase))
                    {
                        select = names[i];
                        break;
                    }
                }
            }
            _templateChooser.choices = new List<string>();
            _templateChooser.choices = names;
            _templateChooser.val = select;
        }

        private static string TemplateNameFromJson(JSONClass jc)
        {
            if (jc != null && jc.HasKey("templateName"))
            {
                string raw = jc["templateName"].Value;
                if (!string.IsNullOrEmpty(raw))
                {
                    return raw;
                }
            }
            return SceneTemplateName;
        }

        private static string CsvEscape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }
            bool needQuotes = value.IndexOf(',') >= 0
                || value.IndexOf('"') >= 0
                || value.IndexOf('\n') >= 0
                || value.IndexOf('\r') >= 0;
            if (!needQuotes)
            {
                return value;
            }
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static string FormatCsvFloat(float value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private void CreateEditorShell()
        {
            List<string> states = _store != null ? _store.CopyStateNames() : new List<string>();
            if (states.Count == 0)
            {
                states.Add("Neutral");
            }

            List<string> levels = new List<string>();
            levels.Add("1");
            levels.Add("2");
            levels.Add("3");

            List<string> slots = new List<string>();
            slots.Add("1");
            slots.Add("2");
            slots.Add("3");

            _stateChooser = new JSONStorableStringChooser(
                "editorState",
                states,
                states[0],
                "Author State",
                OnEditorChooserChanged);
            _stateChooser.isStorable = false;
            _stateChooser.isRestorable = false;
            _stateChooser.displayChoices = states;
            CreateScrollablePopup(_stateChooser, true);

            _levelChooser = new JSONStorableStringChooser(
                "editorLevel",
                levels,
                "1",
                "Level",
                OnEditorChooserChanged);
            CreateScrollablePopup(_levelChooser, true);

            _slotChooser = new JSONStorableStringChooser(
                "editorSlot",
                slots,
                "1",
                "Slot",
                OnEditorChooserChanged);
            CreateScrollablePopup(_slotChooser, true);

            _holdJSON = new JSONStorableFloat("editorHold", PoseStore.DefaultHoldL1, 0f, 10f, false);
            _holdJSON.isStorable = false;
            _holdJSON.isRestorable = false;
            _holdJSON.setCallbackFunction = OnHoldChanged;
            UIDynamicSlider holdSlider = CreateSlider(_holdJSON, true);
            holdSlider.label = "Hold";
            holdSlider.valueFormat = "F1";

            _blendInJSON = new JSONStorableFloat("editorBlendIn", PoseStore.DefaultBlendIn, 0f, 3f, false);
            _blendInJSON.isStorable = false;
            _blendInJSON.isRestorable = false;
            _blendInJSON.setCallbackFunction = OnBlendInChanged;
            UIDynamicSlider blendInSlider = CreateSlider(_blendInJSON, true);
            blendInSlider.label = "Blend In";
            blendInSlider.valueFormat = "F2";

            _blendOutJSON = new JSONStorableFloat("editorBlendOut", PoseStore.DefaultBlendOut, 0f, 3f, false);
            _blendOutJSON.isStorable = false;
            _blendOutJSON.isRestorable = false;
            _blendOutJSON.setCallbackFunction = OnBlendOutChanged;
            UIDynamicSlider blendOutSlider = CreateSlider(_blendOutJSON, true);
            blendOutSlider.label = "Blend Out";
            blendOutSlider.valueFormat = "F2";

            _poseListJSON = new JSONStorableString("poseList", "");
            UIDynamicTextField poseListField = CreateTextField(_poseListJSON, true);
            poseListField.height = 120f;

            BuildRegionChoices();
            _regionChooser = new JSONStorableStringChooser(
                "editorRegion",
                _regionChoices,
                RegionAll,
                "Region",
                OnRegionChanged);
            CreateScrollablePopup(_regionChooser, true);

            string defaultMorph = _morphLabels.Count > 0 ? _morphLabels[0] : "";
            _morphChooser = new JSONStorableStringChooser(
                "editorMorph",
                _morphLabels,
                defaultMorph,
                "Morph",
                OnMorphChooserChanged);
            CreateFilterablePopup(_morphChooser, true);
            ApplyRegionFilter("");

            _morphValueJSON = new JSONStorableFloat("editorMorphValue", 0f, -1f, 1f, true);
            _morphValueJSON.setCallbackFunction = OnMorphValueChanged;
            UIDynamicSlider valueSlider = CreateSlider(_morphValueJSON, true);
            valueSlider.label = "Value";

            UIDynamicButton writeButton = CreateButton("Write to slot", true);
            writeButton.button.onClick.AddListener(WriteSelectedMorphToSlot);

            UIDynamicButton removeButton = CreateButton("Remove from slot", true);
            removeButton.button.onClick.AddListener(RemoveSelectedMorphFromSlot);

            UIDynamicButton clearButton = CreateButton("Clear slot", true);
            clearButton.button.onClick.AddListener(ClearCurrentSlot);

            UIDynamicButton copyButton = CreateButton("Copy slot", true);
            copyButton.button.onClick.AddListener(CopyCurrentSlot);

            UIDynamicButton pasteButton = CreateButton("Paste slot", true);
            pasteButton.button.onClick.AddListener(PasteCurrentSlot);

            string statesDir = StatesDir + "/";
            _exportStateUrl = NewCsvUrl("exportState", statesDir);
            _exportStateUrl.beginBrowseWithObjectCallback = new JSONStorableUrl.BeginBrowseWithObjectCallback(OnBeginExportStateBrowse);
            _exportStateUrl.endBrowseWithObjectCallback = new JSONStorableUrl.EndBrowseWithObjectCallback(OnExportStateEnded);
            UIDynamicButton exportStateButton = CreateButton("Export State", true);
            _exportStateUrl.RegisterFileBrowseButton(exportStateButton.button);

            _importStateUrl = NewCsvUrl("importState", statesDir);
            _importStateUrl.beginBrowseWithObjectCallback = new JSONStorableUrl.BeginBrowseWithObjectCallback(OnBeginImportStateBrowse);
            _importStateUrl.endBrowseWithObjectCallback = new JSONStorableUrl.EndBrowseWithObjectCallback(OnImportStateEnded);
            UIDynamicButton importStateButton = CreateButton("Import State", true);
            _importStateUrl.RegisterFileBrowseButton(importStateButton.button);

            UIDynamicButton deleteStateButton = CreateButton("Delete State", true);
            deleteStateButton.button.onClick.AddListener(OnDeleteStateClicked);

            RefreshPoseList();
            SyncSliderFromSelection();
            SyncTimingsFromSelection();
        }

        private void OnEditorChooserChanged(string unused)
        {
            _slotFeedback = null;
            if (!_suppressEditorFace && _editorLive && EditorMayTouchFace())
            {
                RestoreTouchedMorphs();
                ApplySlotPreview();
            }
            RefreshPoseList();
            SyncSliderFromSelection();
            SyncTimingsFromSelection();
        }

        private void OnMorphChooserChanged(string unused)
        {
            ReleaseUncommittedPreview();
            SyncSliderFromSelection();
            if (_editorLive && EditorMayTouchFace())
            {
                PreviewStoredSelection();
            }
        }

        private void OnMorphValueChanged(float value)
        {
            if (_suppressMorphValueCallback)
            {
                return;
            }
            if (EditorMayTouchFace())
            {
                PreviewSelectedMorph(value);
            }
        }

        private void OnHoldChanged(float value)
        {
            WriteTimingFromSlider(value, 0);
        }

        private void OnBlendInChanged(float value)
        {
            WriteTimingFromSlider(value, 1);
        }

        private void OnBlendOutChanged(float value)
        {
            WriteTimingFromSlider(value, 2);
        }

        private void WriteTimingFromSlider(float value, int which)
        {
            if (_suppressTimingCallback || _store == null)
            {
                return;
            }
            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            if (!IsLiveState(state))
            {
                return;
            }
            if (which == 1)
            {
                _store.SetBlendIn(state, level, value);
            }
            else if (which == 2)
            {
                _store.SetBlendOut(state, level, value);
            }
            else
            {
                _store.SetHold(state, level, value);
            }
        }

        private void SyncTimingsFromSelection()
        {
            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            float hold = 0f;
            float blendIn = 0f;
            float blendOut = 0f;
            if (_store != null && IsLiveState(state))
            {
                hold = _store.GetHold(state, level);
                blendIn = _store.GetBlendIn(state, level);
                blendOut = _store.GetBlendOut(state, level);
            }
            _suppressTimingCallback = true;
            if (_holdJSON != null)
            {
                _holdJSON.val = hold;
            }
            if (_blendInJSON != null)
            {
                _blendInJSON.val = blendIn;
            }
            if (_blendOutJSON != null)
            {
                _blendOutJSON.val = blendOut;
            }
            _suppressTimingCallback = false;
        }

        private bool EditorMayTouchFace()
        {
            return _phase == PhaseNone;
        }

        private void RefreshPoseList()
        {
            if (_store == null)
            {
                ClearAssignedSliders();
                return;
            }

            string state = ChooserVal(_stateChooser, StateNone);
            int level = ParseOneToThree(ChooserVal(_levelChooser, "1"), 1);
            int slot = ParseOneToThree(ChooserVal(_slotChooser, "1"), 1);
            List<MorphEntry> morphs = _store.GetSlot(state, level, slot);
            ClampAssignedPage(state, level, slot, morphs.Count);

            if (_poseListJSON != null)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(state);
                sb.Append(" / Level ");
                sb.Append(level);
                sb.Append(" / Slot ");
                sb.Append(slot);
                sb.Append("\n");
                sb.Append(PoseCountText());
                sb.Append(" in scene store");
                sb.Append("\n");
                if (morphs.Count == 0)
                {
                    sb.Append("0 morphs (empty)");
                }
                else
                {
                    sb.Append(morphs.Count);
                    sb.Append(morphs.Count == 1 ? " morph" : " morphs");
                    if (morphs.Count > AssignedPageSize)
                    {
                        int start = _assignedPage * AssignedPageSize + 1;
                        int end = start + AssignedPageSize - 1;
                        if (end > morphs.Count)
                        {
                            end = morphs.Count;
                        }
                        sb.Append(" (");
                        sb.Append(start);
                        sb.Append("-");
                        sb.Append(end);
                        sb.Append(")");
                    }
                }
                if (!string.IsNullOrEmpty(_slotFeedback))
                {
                    sb.Append("\n");
                    sb.Append(_slotFeedback);
                }
                _poseListJSON.val = sb.ToString();
            }

            RebuildAssignedSliders(morphs);
        }

        private void ClampAssignedPage(string state, int level, int slot, int count)
        {
            string key = state + "/" + level + "/" + slot;
            if (key != _assignedSlotKey)
            {
                _assignedPage = 0;
                _assignedSlotKey = key;
            }
            int pages = count <= 0 ? 1 : (count + AssignedPageSize - 1) / AssignedPageSize;
            if (_assignedPage >= pages)
            {
                _assignedPage = pages - 1;
            }
            if (_assignedPage < 0)
            {
                _assignedPage = 0;
            }
        }

        private void RebuildAssignedSliders(List<MorphEntry> morphs)
        {
            ClearAssignedSliders();
            if (morphs == null || morphs.Count == 0)
            {
                return;
            }

            int start = _assignedPage * AssignedPageSize;
            int end = start + AssignedPageSize;
            if (end > morphs.Count)
            {
                end = morphs.Count;
            }
            if (start < 0)
            {
                start = 0;
            }
            for (int i = start; i < end; i++)
            {
                _assignedRows.Add(CreateAssignedRow(morphs[i]));
            }

            if (morphs.Count > AssignedPageSize)
            {
                _assignedPrevButton = CreateButton("Prev assigned", true);
                _assignedPrevButton.button.onClick.AddListener(OnAssignedPrevPage);
                _assignedPrevButton.button.interactable = _assignedPage > 0;

                _assignedNextButton = CreateButton("Next assigned", true);
                _assignedNextButton.button.onClick.AddListener(OnAssignedNextPage);
                _assignedNextButton.button.interactable = end < morphs.Count;
            }
        }

        private AssignedSliderRow CreateAssignedRow(MorphEntry entry)
        {
            string id = entry.id;
            float min = -1f;
            float max = 1f;
            DAZMorph morph;
            if (_morphsByLabel.TryGetValue(id, out morph) && morph != null)
            {
                MorphLimits(morph, out min, out max);
            }

            JSONStorableFloat jsf = new JSONStorableFloat("assigned:" + id, entry.value, min, max, true);
            jsf.isStorable = false;
            jsf.isRestorable = false;
            jsf.setCallbackFunction = delegate(float value)
            {
                OnAssignedMorphChanged(id, value);
            };
            _suppressAssignedCallback = true;
            UIDynamicSlider slider = CreateSlider(jsf, true);
            _suppressAssignedCallback = false;
            slider.label = id;
            slider.valueFormat = "F2";

            AssignedSliderRow row = new AssignedSliderRow();
            row.id = id;
            row.jsf = jsf;
            row.slider = slider;
            return row;
        }

        private void ClearAssignedSliders()
        {
            for (int i = 0; i < _assignedRows.Count; i++)
            {
                AssignedSliderRow row = _assignedRows[i];
                if (row.jsf != null)
                {
                    row.jsf.setCallbackFunction = null;
                }
                if (row.slider != null)
                {
                    RemoveSlider(row.slider);
                }
            }
            _assignedRows.Clear();

            if (_assignedPrevButton != null)
            {
                RemoveButton(_assignedPrevButton);
                _assignedPrevButton = null;
            }
            if (_assignedNextButton != null)
            {
                RemoveButton(_assignedNextButton);
                _assignedNextButton = null;
            }
        }

        private void OnAssignedPrevPage()
        {
            if (_assignedPage > 0)
            {
                _assignedPage--;
                RefreshPoseList();
            }
        }

        private void OnAssignedNextPage()
        {
            _assignedPage++;
            RefreshPoseList();
        }

        private void OnAssignedMorphChanged(string id, float value)
        {
            if (_suppressAssignedCallback || string.IsNullOrEmpty(id) || _store == null)
            {
                return;
            }

            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            if (!IsLiveState(state))
            {
                return;
            }
            if (!_store.UpsertMorph(state, level, slot, id, value))
            {
                return;
            }

            SelectMorphInChooser(id);
            SyncSliderFromSelection();
            if (EditorMayTouchFace())
            {
                PreviewMorphByLabel(id, value);
            }
        }

        private void JumpAssignedPageTo(string id)
        {
            if (_store == null || string.IsNullOrEmpty(id))
            {
                return;
            }
            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            List<MorphEntry> morphs = _store.GetSlot(state, level, slot);
            for (int i = 0; i < morphs.Count; i++)
            {
                if (morphs[i].id == id)
                {
                    _assignedPage = i / AssignedPageSize;
                    _assignedSlotKey = state + "/" + level + "/" + slot;
                    return;
                }
            }
        }

        private void BuildRegionChoices()
        {
            _regionChoices.Clear();
            _regionChoices.Add(RegionAll);
            List<string> regions = new List<string>();
            for (int i = 0; i < _morphLabels.Count; i++)
            {
                string region = RegionOfLabel(_morphLabels[i]);
                if (string.IsNullOrEmpty(region))
                {
                    continue;
                }
                if (regions.IndexOf(region) < 0)
                {
                    regions.Add(region);
                }
            }
            regions.Sort();
            for (int i = 0; i < regions.Count; i++)
            {
                _regionChoices.Add(regions[i]);
            }
        }

        private void OnRegionChanged(string unused)
        {
            if (_suppressRegionCallback)
            {
                return;
            }
            ApplyRegionFilter("");
        }

        private void ApplyRegionFilter(string preferId)
        {
            if (_morphChooser == null)
            {
                return;
            }

            string region = ChooserVal(_regionChooser, RegionAll);
            List<string> filtered = new List<string>();
            for (int i = 0; i < _morphLabels.Count; i++)
            {
                string label = _morphLabels[i];
                if (region == RegionAll || RegionOfLabel(label) == region)
                {
                    filtered.Add(label);
                }
            }

            string keep = preferId;
            if (string.IsNullOrEmpty(keep))
            {
                keep = ChooserVal(_morphChooser, "");
            }

            _morphChooser.choices = filtered;
            if (!string.IsNullOrEmpty(keep) && filtered.IndexOf(keep) >= 0)
            {
                if (_morphChooser.val != keep)
                {
                    _morphChooser.val = keep;
                }
                else
                {
                    SyncSliderFromSelection();
                }
            }
            else
            {
                string next = filtered.Count > 0 ? filtered[0] : "";
                if (_morphChooser.val != next)
                {
                    _morphChooser.val = next;
                }
                else
                {
                    SyncSliderFromSelection();
                }
            }
        }

        private void SelectMorphInChooser(string id)
        {
            if (_morphChooser == null || string.IsNullOrEmpty(id))
            {
                return;
            }

            if (_morphChooser.choices == null || _morphChooser.choices.IndexOf(id) < 0)
            {
                string region = RegionOfLabel(id);
                if (_regionChooser != null && !string.IsNullOrEmpty(region) && _regionChooser.val != region)
                {
                    _suppressRegionCallback = true;
                    _regionChooser.val = region;
                    _suppressRegionCallback = false;
                }
                ApplyRegionFilter(id);
            }

            if (_morphChooser.val != id)
            {
                _morphChooser.val = id;
            }
        }

        private static string RegionOfLabel(string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return "";
            }
            int slash = label.IndexOf('/');
            if (slash <= 0)
            {
                return "";
            }
            return label.Substring(0, slash);
        }

        private void BuildMorphBrowser()
        {
            _morphsByLabel.Clear();
            _morphLabels.Clear();

            DAZCharacterSelector geometry = containingAtom.GetStorableByID("geometry") as DAZCharacterSelector;
            if (geometry == null || geometry.morphsControlUI == null)
            {
                SuperController.LogError("ExpressionStack: no geometry/morphsControlUI on this Person.");
                return;
            }

            foreach (DAZMorph morph in geometry.morphsControlUI.GetMorphs())
            {
                if (morph == null)
                {
                    continue;
                }
                if (morph.hasBoneModificationFormulas || morph.hasBoneRotationFormulas)
                {
                    continue;
                }
                if (!IncludeMorph(morph))
                {
                    continue;
                }

                string label = MorphLabel(morph);
                if (string.IsNullOrEmpty(label) || _morphsByLabel.ContainsKey(label))
                {
                    continue;
                }
                _morphsByLabel.Add(label, morph);
                _morphLabels.Add(label);
            }

            _morphLabels.Sort();
            LogInfo("morph browser " + _morphLabels.Count + " morphs");
        }

        private static bool IncludeMorph(DAZMorph morph)
        {
            string display = morph.displayName != null ? morph.displayName : "";
            string region = morph.region != null ? morph.region : "";
            if (NameContainsAny(display, IncludeMorphNames))
            {
                return true;
            }
            return NameContainsAny(region, PoseRegions)
                && !NameContainsAny(display, ExcludeMorphNames)
                && !NameContainsAny(region, ExcludeRegions);
        }

        private static bool NameContainsAny(string value, string[] needles)
        {
            if (string.IsNullOrEmpty(value) || needles == null)
            {
                return false;
            }
            for (int i = 0; i < needles.Length; i++)
            {
                if (value.Contains(needles[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static string MorphLabel(DAZMorph morph)
        {
            string region = morph.region != null ? morph.region : "";
            string display = morph.displayName != null ? morph.displayName : "";
            string[] parts = region.Split('/');
            string last = parts.Length > 0 ? parts[parts.Length - 1] : "";
            if (string.IsNullOrEmpty(last))
            {
                return display;
            }
            return last + "/" + display;
        }

        private void WriteSelectedMorphToSlot()
        {
            string id = SelectedMorphId();
            if (string.IsNullOrEmpty(id))
            {
                SuperController.LogError("ExpressionStack: no morph selected to write.");
                return;
            }

            float value = _morphValueJSON != null ? _morphValueJSON.val : 0f;
            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            if (!IsLiveState(state))
            {
                SuperController.LogError("ExpressionStack: " + state + " is not a state in this template.");
                return;
            }
            if (!_store.UpsertMorph(state, level, slot, id, value))
            {
                SuperController.LogError("ExpressionStack: write failed for " + state + "/" + level + "/" + slot);
                return;
            }

            if (EditorMayTouchFace())
            {
                PreviewSelectedMorph(value);
            }
            JumpAssignedPageTo(id);
            RefreshPoseList();
            RefreshStatus();
            LogInfo(
                "Write " + state + "/" + level + "/" + slot + " " + id + " = " + value.ToString("0.00")
                + " (" + PoseCountText() + ")");
        }

        private void RemoveSelectedMorphFromSlot()
        {
            string id = SelectedMorphId();
            if (string.IsNullOrEmpty(id))
            {
                return;
            }

            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            if (!IsLiveState(state))
            {
                return;
            }
            if (!_store.RemoveMorph(state, level, slot, id))
            {
                LogInfo(id + " was not in " + state + "/" + level + "/" + slot);
                return;
            }

            if (EditorMayTouchFace())
            {
                RestoreMorphByLabel(id);
            }
            _previewMorph = null;
            _previewLabel = null;
            RefreshPoseList();
            RefreshStatus();
            LogInfo(
                "Remove " + state + "/" + level + "/" + slot + " " + id
                + " (" + PoseCountText() + ")");
        }

        private void ClearCurrentSlot()
        {
            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            if (!IsLiveState(state))
            {
                return;
            }
            List<MorphEntry> morphs = _store.GetSlot(state, level, slot);
            if (EditorMayTouchFace())
            {
                for (int i = 0; i < morphs.Count; i++)
                {
                    RestoreMorphByLabel(morphs[i].id);
                }
            }
            _store.ClearSlot(state, level, slot);
            _previewMorph = null;
            _previewLabel = null;
            RefreshPoseList();
            SyncSliderFromSelection();
            RefreshStatus();
            LogInfo(
                "Clear " + state + "/" + level + "/" + slot
                + " (" + PoseCountText() + ")");
        }

        private void CopyCurrentSlot()
        {
            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            if (!IsLiveState(state))
            {
                SuperController.LogError("ExpressionStack: " + state + " is not a state in this template.");
                return;
            }

            List<MorphEntry> source = _store.GetSlot(state, level, slot);
            _clipboardMorphs.Clear();
            for (int i = 0; i < source.Count; i++)
            {
                MorphEntry entry = source[i];
                if (entry == null || string.IsNullOrEmpty(entry.id))
                {
                    continue;
                }
                _clipboardMorphs.Add(new MorphEntry(entry.id, entry.value));
            }
            _clipboardState = state;
            _clipboardLevel = level;
            _clipboardSlot = slot;
            _clipboardSet = true;

            _slotFeedback = "Copied " + SlotTag(state, level, slot) + " (" + _clipboardMorphs.Count + " morphs)";
            RefreshPoseList();
            LogInfo(
                "Copy " + state + "/" + level + "/" + slot
                + " (" + _clipboardMorphs.Count + " morphs, " + PoseCountText() + ")");
        }

        private void PasteCurrentSlot()
        {
            if (!_clipboardSet)
            {
                _slotFeedback = "Nothing copied yet";
                RefreshPoseList();
                LogInfo("Paste: nothing copied yet");
                return;
            }

            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            if (!IsLiveState(state))
            {
                SuperController.LogError("ExpressionStack: " + state + " is not a state in this template.");
                return;
            }

            List<string> removedIds = null;
            if (EditorMayTouchFace())
            {
                removedIds = new List<string>();
                List<MorphEntry> current = _store.GetSlot(state, level, slot);
                for (int i = 0; i < current.Count; i++)
                {
                    MorphEntry entry = current[i];
                    if (entry == null || string.IsNullOrEmpty(entry.id))
                    {
                        continue;
                    }
                    if (!ClipboardHas(entry.id))
                    {
                        removedIds.Add(entry.id);
                    }
                }
            }

            if (!_store.SetSlot(state, level, slot, _clipboardMorphs))
            {
                SuperController.LogError("ExpressionStack: paste failed for " + state + "/" + level + "/" + slot);
                return;
            }

            if (EditorMayTouchFace())
            {
                for (int i = 0; i < removedIds.Count; i++)
                {
                    RestoreMorphByLabel(removedIds[i]);
                }
                ApplySlotPreview();
            }
            _previewMorph = null;
            _previewLabel = null;
            _slotFeedback = "Pasted " + SlotTag(_clipboardState, _clipboardLevel, _clipboardSlot)
                + " \u2192 " + SlotTag(state, level, slot)
                + " (" + _clipboardMorphs.Count + " morphs)";
            RefreshPoseList();
            SyncSliderFromSelection();
            RefreshStatus();
            LogInfo(
                "Paste " + _clipboardState + "/" + _clipboardLevel + "/" + _clipboardSlot
                + " -> " + state + "/" + level + "/" + slot
                + " (" + _clipboardMorphs.Count + " morphs, " + PoseCountText() + ")");
        }

        private bool ClipboardHas(string id)
        {
            for (int i = 0; i < _clipboardMorphs.Count; i++)
            {
                if (_clipboardMorphs[i].id == id)
                {
                    return true;
                }
            }
            return false;
        }

        private static string SlotTag(string state, int level, int slot)
        {
            return state + " L" + level + " S" + slot;
        }

        private void CurrentEditorTarget(out string state, out int level, out int slot)
        {
            state = ChooserVal(_stateChooser, StateNone);
            level = ParseOneToThree(ChooserVal(_levelChooser, "1"), 1);
            slot = ParseOneToThree(ChooserVal(_slotChooser, "1"), 1);
        }

        private string SelectedMorphId()
        {
            return ChooserVal(_morphChooser, "");
        }

        private DAZMorph SelectedMorph()
        {
            string id = SelectedMorphId();
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }
            DAZMorph morph;
            if (_morphsByLabel.TryGetValue(id, out morph))
            {
                return morph;
            }
            return null;
        }

        private void SyncSliderFromSelection()
        {
            if (_morphValueJSON == null)
            {
                return;
            }

            DAZMorph morph = SelectedMorph();
            float min = -1f;
            float max = 1f;
            if (morph != null && morph.jsonFloat != null)
            {
                min = morph.jsonFloat.min;
                max = morph.jsonFloat.max;
            }
            _morphValueJSON.min = min;
            _morphValueJSON.max = max;

            float value = 0f;
            string id = SelectedMorphId();
            if (!string.IsNullOrEmpty(id) && _store != null)
            {
                string state;
                int level;
                int slot;
                CurrentEditorTarget(out state, out level, out slot);
                MorphEntry entry = _store.FindMorph(state, level, slot, id);
                if (entry != null)
                {
                    value = entry.value;
                }
            }

            _suppressMorphValueCallback = true;
            _morphValueJSON.val = value;
            _suppressMorphValueCallback = false;
        }

        private void PreviewStoredSelection()
        {
            string id = SelectedMorphId();
            if (string.IsNullOrEmpty(id) || _store == null)
            {
                return;
            }
            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            MorphEntry entry = _store.FindMorph(state, level, slot, id);
            if (entry == null)
            {
                return;
            }
            PreviewSelectedMorph(entry.value);
        }

        private void ApplySlotPreview()
        {
            if (_store == null)
            {
                return;
            }
            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            if (!IsLiveState(state))
            {
                return;
            }
            List<MorphEntry> morphs = _store.GetSlot(state, level, slot);
            for (int i = 0; i < morphs.Count; i++)
            {
                DAZMorph morph;
                if (_morphsByLabel.TryGetValue(morphs[i].id, out morph) && morph != null)
                {
                    CaptureBase(morphs[i].id, morph);
                    ApplyMorph(morph, morphs[i].value);
                }
            }
        }

        private void PreviewSelectedMorph(float value)
        {
            PreviewMorphByLabel(SelectedMorphId(), value);
        }

        private void PreviewMorphByLabel(string id, float value)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }
            DAZMorph morph;
            if (!_morphsByLabel.TryGetValue(id, out morph) || morph == null)
            {
                return;
            }
            if (_previewMorph != null && _previewMorph != morph)
            {
                ReleaseUncommittedPreview();
            }
            CaptureBase(id, morph);
            ApplyMorph(morph, value);
            _previewMorph = morph;
            _previewLabel = id;
        }

        private void ReleaseUncommittedPreview()
        {
            if (_previewMorph == null || string.IsNullOrEmpty(_previewLabel) || _store == null)
            {
                _previewMorph = null;
                _previewLabel = null;
                return;
            }

            string state;
            int level;
            int slot;
            CurrentEditorTarget(out state, out level, out slot);
            MorphEntry entry = _store.FindMorph(state, level, slot, _previewLabel);
            if (entry != null)
            {
                ApplyMorph(_previewMorph, entry.value);
            }
            else
            {
                RestoreMorphByLabel(_previewLabel);
            }
            _previewMorph = null;
            _previewLabel = null;
        }

        private void CaptureBase(string label, DAZMorph morph)
        {
            if (string.IsNullOrEmpty(label) || morph == null)
            {
                return;
            }
            if (!_morphBases.ContainsKey(label))
            {
                _morphBases.Add(label, morph.morphValue);
            }
        }

        private static void ApplyMorph(DAZMorph morph, float value)
        {
            if (morph == null)
            {
                return;
            }
            morph.morphValue = value;
            if (morph.jsonFloat != null)
            {
                morph.jsonFloat.val = value;
            }
        }

        private void RestoreMorphByLabel(string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return;
            }
            DAZMorph morph;
            float baseVal;
            if (_morphsByLabel.TryGetValue(label, out morph) && morph != null && _morphBases.TryGetValue(label, out baseVal))
            {
                ApplyMorph(morph, baseVal);
            }
        }

        private void RestoreTouchedMorphs()
        {
            foreach (KeyValuePair<string, float> kv in _morphBases)
            {
                DAZMorph morph;
                if (_morphsByLabel.TryGetValue(kv.Key, out morph) && morph != null)
                {
                    ApplyMorph(morph, kv.Value);
                }
            }
            _previewMorph = null;
            _previewLabel = null;
        }

        private void DisableAutoExpressions()
        {
            JSONStorable autoExpressions = containingAtom.GetStorableByID("AutoExpressions");
            if (autoExpressions == null)
            {
                return;
            }
            _autoExpressionsWasEnabled = autoExpressions.GetBoolParamValue("enabled");
            _autoExpressionsOverridden = true;
            autoExpressions.SetBoolParamValue("enabled", false);
        }

        private void RestoreAutoExpressions()
        {
            if (!_autoExpressionsOverridden || containingAtom == null)
            {
                return;
            }
            try
            {
                JSONStorable autoExpressions = containingAtom.GetStorableByID("AutoExpressions");
                if (autoExpressions != null)
                {
                    autoExpressions.SetBoolParamValue("enabled", _autoExpressionsWasEnabled);
                }
            }
            catch
            {
            }
        }

        private void BindSaveHandlers()
        {
            if (_saveHandlersBound || SuperController.singleton == null)
            {
                return;
            }
            SuperController.singleton.onBeforeSceneSaveHandlers += OnBeforeSceneSave;
            SuperController.singleton.onSceneSavedHandlers += OnSceneSaved;
            _saveHandlersBound = true;
        }

        private void UnbindSaveHandlers()
        {
            if (!_saveHandlersBound || SuperController.singleton == null)
            {
                _saveHandlersBound = false;
                return;
            }
            SuperController.singleton.onBeforeSceneSaveHandlers -= OnBeforeSceneSave;
            SuperController.singleton.onSceneSavedHandlers -= OnSceneSaved;
            _saveHandlersBound = false;
        }

        private void OnBeforeSceneSave()
        {
            _savingScene = true;
            RestoreTouchedMorphs();
        }

        private void OnSceneSaved()
        {
            _savingScene = false;
            if (_destroyed || !_inited)
            {
                return;
            }
            if (_phase == PhaseBlend || _phase == PhaseBlendToNone)
            {
                float u = 1f;
                if (_blendDuration > 0f)
                {
                    u = Mathf.Clamp01(_blendElapsed / _blendDuration);
                }
                ApplyBlend(u);
            }
            else if (_phase == PhaseLevel1 || _phase == PhasePushHold)
            {
                ApplyCurrentPose();
            }
        }

        private void OnTrigger(string actionName)
        {
            LogInfo(actionName);
            _lastTrigger = actionName;
            _removedWarning = null;

            if (IsLockout())
            {
                LogInfo("dropped (blend lockout) " + actionName);
                RefreshStatus();
                return;
            }

            if (actionName.StartsWith("Set State: "))
            {
                HandleSetState(actionName.Substring("Set State: ".Length));
                return;
            }

            if (actionName.StartsWith("Push: "))
            {
                HandlePush(actionName.Substring("Push: ".Length));
                return;
            }

            RefreshStatus();
        }

        private bool IsLockout()
        {
            return _phase == PhaseBlend || _phase == PhaseBlendToNone;
        }

        private void HandleSetState(string state)
        {
            if (state == StateNone)
            {
                if (_phase == PhaseNone && _activeState == StateNone)
                {
                    RestoreTouchedMorphs();
                    RefreshStatus();
                    return;
                }
                BeginBlendToNone();
                RefreshStatus();
                return;
            }

            if (!IsLiveState(state))
            {
                RefreshStatus();
                return;
            }

            _store.CollectFilledSlots(state, 1, _filledSlotsScratch);
            if (_filledSlotsScratch.Count == 0)
            {
                LogInfo("Set State: " + state + " no-op (no Level 1 poses)");
                RefreshStatus();
                return;
            }

            int slot = _filledSlotsScratch[UnityEngine.Random.Range(0, _filledSlotsScratch.Count)];
            BeginBlendToPose(state, 1, slot, _store.GetBlendIn(state, 1), PhaseLevel1);
            RefreshStatus();
        }

        private void HandlePush(string rest)
        {
            if (string.IsNullOrEmpty(rest))
            {
                RefreshStatus();
                return;
            }

            int space = rest.LastIndexOf(' ');
            if (space <= 0 || space >= rest.Length - 1)
            {
                RefreshStatus();
                return;
            }

            string state = rest.Substring(0, space);
            int level = ParseOneToThree(rest.Substring(space + 1), 0);
            if (!IsLiveState(state) || (level != 2 && level != 3))
            {
                RefreshStatus();
                return;
            }

            _store.CollectFilledSlots(state, level, _filledSlotsScratch);
            if (_filledSlotsScratch.Count == 0)
            {
                LogInfo("Push: " + state + " " + level + " no-op (no Level " + level + " poses)");
                RefreshStatus();
                return;
            }

            int slot = _filledSlotsScratch[UnityEngine.Random.Range(0, _filledSlotsScratch.Count)];
            BeginBlendToPose(state, level, slot, _store.GetBlendIn(state, level), PhasePushHold);
            RefreshStatus();
        }

        private void BeginBlendToPose(string state, int level, int slot, float duration, string afterPhase)
        {
            if (_store == null)
            {
                return;
            }

            List<MorphEntry> pose = _store.GetSlot(state, level, slot);
            _blendFrom.Clear();
            _blendTo.Clear();
            _blendKeys.Clear();

            for (int i = 0; i < pose.Count; i++)
            {
                DAZMorph morph;
                if (!_morphsByLabel.TryGetValue(pose[i].id, out morph) || morph == null)
                {
                    continue;
                }
                CaptureBase(pose[i].id, morph);
                AddBlendKey(pose[i].id, morph.morphValue, pose[i].value);
            }

            foreach (KeyValuePair<string, float> kv in _morphBases)
            {
                if (_blendTo.ContainsKey(kv.Key))
                {
                    continue;
                }
                DAZMorph morph;
                if (!_morphsByLabel.TryGetValue(kv.Key, out morph) || morph == null)
                {
                    continue;
                }
                AddBlendKey(kv.Key, morph.morphValue, 0f);
            }

            _activeState = state;
            _activeLevel = level;
            _activeSlot = slot;
            _afterBlendPhase = afterPhase;
            _blendElapsed = 0f;
            _blendDuration = duration < 0f ? 0f : duration;
            _holdDuration = _store.GetHold(state, level);
            _holdElapsed = 0f;
            _phase = PhaseBlend;
            _previewMorph = null;
            _previewLabel = null;

            if (_blendDuration <= 0f || _blendKeys.Count == 0)
            {
                ApplyBlend(1f);
                FinishBlend();
            }
            else
            {
                RefreshStatus();
            }
        }

        private void BeginBlendToNone()
        {
            _blendFrom.Clear();
            _blendTo.Clear();
            _blendKeys.Clear();

            foreach (KeyValuePair<string, float> kv in _morphBases)
            {
                DAZMorph morph;
                if (!_morphsByLabel.TryGetValue(kv.Key, out morph) || morph == null)
                {
                    continue;
                }
                AddBlendKey(kv.Key, morph.morphValue, kv.Value);
            }

            float duration = PoseStore.DefaultBlendOut;
            if (IsLiveState(_activeState) && _store != null)
            {
                duration = _store.GetBlendOut(_activeState, _activeLevel);
            }

            _afterBlendPhase = PhaseNone;
            _blendElapsed = 0f;
            _blendDuration = duration < 0f ? 0f : duration;
            _phase = PhaseBlendToNone;
            _previewMorph = null;
            _previewLabel = null;

            if (_blendDuration <= 0f || _blendKeys.Count == 0)
            {
                ApplyBlend(1f);
                FinishBlend();
            }
            else
            {
                RefreshStatus();
            }
        }

        private void AddBlendKey(string id, float from, float to)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }
            if (!_blendFrom.ContainsKey(id))
            {
                _blendKeys.Add(id);
            }
            _blendFrom[id] = from;
            _blendTo[id] = to;
        }

        private void StepBlend(float dt)
        {
            if (_blendDuration <= 0f)
            {
                ApplyBlend(1f);
                FinishBlend();
                return;
            }
            _blendElapsed += dt;
            float u = Mathf.Clamp01(_blendElapsed / _blendDuration);
            ApplyBlend(u);
            if (u >= 1f)
            {
                FinishBlend();
            }
        }

        private void ApplyBlend(float u)
        {
            for (int i = 0; i < _blendKeys.Count; i++)
            {
                string id = _blendKeys[i];
                DAZMorph morph;
                if (!_morphsByLabel.TryGetValue(id, out morph) || morph == null)
                {
                    continue;
                }
                float from;
                float to;
                if (!_blendFrom.TryGetValue(id, out from))
                {
                    from = morph.morphValue;
                }
                if (!_blendTo.TryGetValue(id, out to))
                {
                    to = 0f;
                }
                ApplyMorph(morph, Mathf.Lerp(from, to, u));
            }
        }

        private void FinishBlend()
        {
            if (_phase == PhaseBlendToNone || _afterBlendPhase == PhaseNone)
            {
                RestoreTouchedMorphs();
                _phase = PhaseNone;
                _activeState = StateNone;
                _activeLevel = 1;
                _activeSlot = 0;
                _holdElapsed = 0f;
                _holdDuration = 0f;
                RefreshStatus();
                return;
            }

            if (_afterBlendPhase == PhasePushHold)
            {
                _phase = PhasePushHold;
            }
            else
            {
                _phase = PhaseLevel1;
            }
            _holdElapsed = 0f;
            ApplyCurrentPose();
            RefreshStatus();
        }

        private void StepHold(float dt)
        {
            ApplyCurrentPose();
            if (_holdDuration <= 0f)
            {
                return;
            }
            _holdElapsed += dt;
            if (_holdElapsed < _holdDuration)
            {
                return;
            }

            if (!IsLiveState(_activeState) || _store == null)
            {
                return;
            }
            _store.CollectFilledSlots(_activeState, 1, _filledSlotsScratch);
            if (_filledSlotsScratch.Count == 0)
            {
                if (_phase == PhasePushHold && _holdDuration > 0f)
                {
                    LogInfo(_activeState + " PushHold ended, no Level 1 poses — parking");
                    _holdDuration = 0f;
                    RefreshStatus();
                }
                return;
            }
            int slot = _filledSlotsScratch[UnityEngine.Random.Range(0, _filledSlotsScratch.Count)];
            BeginBlendToPose(_activeState, 1, slot, _store.GetBlendIn(_activeState, 1), PhaseLevel1);
        }

        private void ApplyCurrentPose()
        {
            if (_store == null || !IsLiveState(_activeState))
            {
                return;
            }
            List<MorphEntry> pose = _store.GetSlot(_activeState, _activeLevel, _activeSlot);
            for (int i = 0; i < pose.Count; i++)
            {
                DAZMorph morph;
                if (_morphsByLabel.TryGetValue(pose[i].id, out morph) && morph != null)
                {
                    ApplyMorph(morph, pose[i].value);
                }
            }
        }

        private void ResetEngine()
        {
            _phase = PhaseNone;
            _activeState = StateNone;
            _activeLevel = 1;
            _activeSlot = 0;
            _blendElapsed = 0f;
            _blendDuration = 0f;
            _holdElapsed = 0f;
            _holdDuration = 0f;
            _afterBlendPhase = PhaseNone;
            _blendFrom.Clear();
            _blendTo.Clear();
            _blendKeys.Clear();
            _previewMorph = null;
            _previewLabel = null;
        }

        private void StopDisableBlend()
        {
            if (_disableBlendCo != null && SuperController.singleton != null)
            {
                SuperController.singleton.StopCoroutine(_disableBlendCo);
            }
            _disableBlendCo = null;
        }

        private IEnumerator DisableBlendRoutine()
        {
            while (!_destroyed && this != null && _phase == PhaseBlendToNone)
            {
                try
                {
                    StepBlend(Time.deltaTime);
                }
                catch (Exception e)
                {
                    SuperController.LogError("ExpressionStack.DisableBlendRoutine: " + e);
                    break;
                }
                yield return null;
            }
            _disableBlendCo = null;
        }

        private void Update()
        {
            if (!_inited || _destroyed || _savingScene || _disableBlendCo != null)
            {
                return;
            }
            try
            {
                if (_phase == PhaseBlend || _phase == PhaseBlendToNone)
                {
                    StepBlend(Time.deltaTime);
                }
                else if (_phase == PhaseLevel1 || _phase == PhasePushHold)
                {
                    StepHold(Time.deltaTime);
                }
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack.Update: " + e);
            }
        }

        public override JSONClass GetJSON(bool includePhysical = true, bool includeAppearance = true, bool forceStore = false)
        {
            JSONClass jc = base.GetJSON(includePhysical, includeAppearance, forceStore);
            try
            {
                if (_store == null)
                {
                    _store = PoseStore.CreateFallback();
                }

                JSONClass payload = _store.ToJSON();
                jc["version"] = payload["version"];
                jc["states"] = payload["states"];
                jc["timings"] = payload["timings"];
                jc["poses"] = payload["poses"];
                if (jc.HasKey("labels"))
                {
                    jc.Remove("labels");
                }
                if (string.IsNullOrEmpty(_templateName))
                {
                    _templateName = BuiltinTemplateName;
                }
                jc["templateName"] = _templateName;
                LogInfo(
                    "ExpressionStack.GetJSON: template=" + _templateName
                    + " v" + _store.version
                    + " " + PoseCountText());
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack.GetJSON: " + e);
            }

            needsStore = true;
            return jc;
        }

        public override void RestoreFromJSON(
            JSONClass jc,
            bool restorePhysical = true,
            bool restoreAppearance = true,
            JSONArray presetAtoms = null,
            bool setMissingToDefault = true)
        {
            string incomingName = "";
            if (jc != null && jc.HasKey("templateName"))
            {
                incomingName = jc["templateName"].Value;
            }
            bool hasStore = PoseStore.ContainsStore(jc);
            LogInfo(
                "ExpressionStack.RestoreFromJSON: hasStore="
                + (hasStore ? "true" : "false")
                + " templateName="
                + incomingName);
            if (!_inited)
            {
                return;
            }

            bool wasLive = _editorLive;
            _editorLive = false;
            _suppressTimingCallback = true;
            try
            {
                base.RestoreFromJSON(jc, restorePhysical, restoreAppearance, presetAtoms, setMissingToDefault);
                if (_store == null)
                {
                    _store = PoseStore.CreateFallback();
                }

                if (hasStore)
                {
                    _sceneStorePresent = true;
                }

                PoseStore parsed;
                string error;
                string labelNote;
                if (!PoseStore.TryFromJSON(jc, out parsed, out error, out labelNote))
                {
                    if (!string.IsNullOrEmpty(error))
                    {
                        SuperController.LogError("ExpressionStack: restore refused: " + error + ". Live store unchanged.");
                    }
                }
                else
                {
                    _templateName = TemplateNameFromJson(jc);
                    ApplyLoadedStore(parsed, !_firstRestorePending);
                    _firstRestorePending = false;
                    FillTemplateChooser(_templateName);
                    if (!string.IsNullOrEmpty(labelNote))
                    {
                        LogInfo(labelNote);
                    }
                }
            }
            catch (Exception e)
            {
                SuperController.LogError("ExpressionStack.RestoreFromJSON: " + e);
            }

            _suppressTimingCallback = false;
            _editorLive = wasLive;
            ResetEngine();
            RefreshStatus();
        }

        private void RefreshStatus()
        {
            string shown = string.IsNullOrEmpty(_templateName) ? BuiltinTemplateName : _templateName;
            string msg = "Template: " + shown;
            msg = msg + "\n" + StoreSummary();
            msg = msg + "\nEngine: " + _activeState + " L" + _activeLevel + " S" + _activeSlot + "  Phase: " + _phase;
            if (!string.IsNullOrEmpty(_lastTrigger))
            {
                msg = msg + "\nLast: " + _lastTrigger;
            }
            if (!string.IsNullOrEmpty(_removedWarning))
            {
                msg = msg + "\n" + _removedWarning;
            }
            SetStatus(msg);
        }

        private bool IsLiveState(string state)
        {
            return _store != null && _store.HasExactState(state);
        }

        private string PoseCountText()
        {
            if (_store == null)
            {
                return "0/0 poses";
            }
            return _store.CountFilled() + "/" + _store.SlotCapacity() + " poses";
        }

        private string StoreSummary()
        {
            if (_store == null)
            {
                return "Store not ready";
            }
            return "Store v" + _store.version + ": " + PoseCountText();
        }

        private void SetStatus(string msg)
        {
            if (_statusJSON != null)
            {
                _statusJSON.val = msg;
            }
            LogInfo(msg);
        }

        private void LogInfo(string msg)
        {
            if (_loggingJSON == null || !_loggingJSON.val || string.IsNullOrEmpty(msg))
            {
                return;
            }
            // Status text keeps its own "ExpressionStack:" prefix. Do not add a second one.
            if (!msg.StartsWith("ExpressionStack: ") && !msg.StartsWith("ExpressionStack."))
            {
                msg = "ExpressionStack: " + msg;
            }
            SuperController.LogMessage(msg);
        }

        private static string ChooserVal(JSONStorableStringChooser chooser, string fallback)
        {
            if (chooser == null || string.IsNullOrEmpty(chooser.val))
            {
                return fallback;
            }
            return chooser.val;
        }

        private static int ParseOneToThree(string raw, int fallback)
        {
            int n;
            if (!int.TryParse(raw, out n))
            {
                return fallback;
            }
            if (n < 1 || n > 3)
            {
                return fallback;
            }
            return n;
        }

        private void OnEnable()
        {
            StopDisableBlend();
        }

        private void OnDisable()
        {
            if (!_inited || _destroyed)
            {
                return;
            }

            bool tearingDown = SuperController.singleton == null || SuperController.singleton.isLoading;
            if (tearingDown)
            {
                StopDisableBlend();
                RestoreTouchedMorphs();
                ResetEngine();
                return;
            }

            if (_phase == PhaseNone)
            {
                RestoreTouchedMorphs();
                return;
            }

            if (_phase != PhaseBlendToNone)
            {
                BeginBlendToNone();
            }

            if (SuperController.singleton != null && _phase == PhaseBlendToNone)
            {
                StopDisableBlend();
                _disableBlendCo = SuperController.singleton.StartCoroutine(DisableBlendRoutine());
            }
        }

        private void OnDestroy()
        {
            _destroyed = true;
            StopDisableBlend();
            UnbindSaveHandlers();
            RestoreTouchedMorphs();
            ResetEngine();
            RestoreAutoExpressions();
        }

        private class AssignedSliderRow
        {
            public string id;
            public JSONStorableFloat jsf;
            public UIDynamicSlider slider;
        }

        private class MorphEntry
        {
            public string id;
            public float value;

            public MorphEntry(string id, float value)
            {
                this.id = id;
                this.value = value;
            }
        }
        private class PoseStore
        {
            public const int LevelCount = 3;
            public const int SlotCount = 3;
            public const int MinStates = 1;
            public const int MaxStates = 6;
            public const int MaxNameLength = 24;
            public const float DefaultHoldL1 = 2.0f;
            public const float DefaultHoldL2 = 2.0f;
            public const float DefaultHoldL3 = 1.5f;
            public const float DefaultBlendIn = 0.4f;
            public const float DefaultBlendOut = 0.8f;

            public int version;
            private string[] _names;
            private string[] _v1Labels;
            private float[][] hold;
            private float[][] blendIn;
            private float[][] blendOut;
            private List<MorphEntry>[][][] poses;

            public static PoseStore CreateFallback()
            {
                List<string> names = new List<string>();
                names.Add("Neutral");
                return CreateFromNames(names);
            }

            public static PoseStore CreateFromNames(List<string> names)
            {
                PoseStore store = new PoseStore();
                store._names = new string[names.Count];
                for (int i = 0; i < names.Count; i++)
                {
                    store._names[i] = names[i];
                }
                store.version = 2;
                store.AllocateDefaults();
                return store;
            }

            private static PoseStore CreateV1Shell()
            {
                List<string> names = new List<string>();
                names.Add("Happy");
                names.Add("Angry");
                names.Add("Sad");
                names.Add("Shocked");
                return CreateFromNames(names);
            }

            private void AllocateDefaults()
            {
                int stateCount = _names.Length;
                hold = new float[stateCount][];
                blendIn = new float[stateCount][];
                blendOut = new float[stateCount][];
                poses = new List<MorphEntry>[stateCount][][];
                for (int s = 0; s < stateCount; s++)
                {
                    hold[s] = new float[LevelCount];
                    blendIn[s] = new float[LevelCount];
                    blendOut[s] = new float[LevelCount];
                    poses[s] = new List<MorphEntry>[LevelCount][];
                    for (int l = 0; l < LevelCount; l++)
                    {
                        hold[s][l] = DefaultHold(l);
                        blendIn[s][l] = DefaultBlendIn;
                        blendOut[s][l] = DefaultBlendOut;
                        poses[s][l] = new List<MorphEntry>[SlotCount];
                        for (int k = 0; k < SlotCount; k++)
                        {
                            poses[s][l][k] = new List<MorphEntry>();
                        }
                    }
                }
            }

            public int StateCount
            {
                get { return _names == null ? 0 : _names.Length; }
            }

            public string StateAt(int index)
            {
                return _names[index];
            }

            public int SlotCapacity()
            {
                return StateCount * LevelCount * SlotCount;
            }

            public List<string> CopyStateNames()
            {
                List<string> copy = new List<string>();
                if (_names == null)
                {
                    return copy;
                }
                for (int i = 0; i < _names.Length; i++)
                {
                    copy.Add(_names[i]);
                }
                return copy;
            }

            public bool HasExactState(string state)
            {
                return IndexOfExact(state) >= 0;
            }

            public bool HasStateIgnoreCase(string state)
            {
                return IndexOfIgnoreCase(state) >= 0;
            }

            public PoseStore CopyState(string state)
            {
                int index = IndexOfExact(state);
                if (index < 0)
                {
                    return null;
                }
                List<string> names = new List<string>();
                names.Add(_names[index]);
                PoseStore copy = CreateFromNames(names);
                CopyStateInto(index, copy, 0);
                return copy;
            }

            public PoseStore WithoutState(string state)
            {
                int remove = IndexOfExact(state);
                if (remove < 0 || _names == null || _names.Length < 2)
                {
                    return null;
                }
                List<string> names = new List<string>();
                for (int i = 0; i < _names.Length; i++)
                {
                    if (i == remove)
                    {
                        continue;
                    }
                    names.Add(_names[i]);
                }
                PoseStore next = CreateFromNames(names);
                int dest = 0;
                for (int i = 0; i < _names.Length; i++)
                {
                    if (i == remove)
                    {
                        continue;
                    }
                    CopyStateInto(i, next, dest);
                    dest++;
                }
                return next;
            }

            public PoseStore AppendState(PoseStore extra)
            {
                if (extra == null || extra._names == null || extra._names.Length != 1 || _names == null)
                {
                    return null;
                }
                List<string> names = CopyStateNames();
                names.Add(extra._names[0]);
                PoseStore next = CreateFromNames(names);
                for (int i = 0; i < _names.Length; i++)
                {
                    CopyStateInto(i, next, i);
                }
                extra.CopyStateInto(0, next, _names.Length);
                return next;
            }

            private void CopyStateInto(int sourceIndex, PoseStore dest, int destIndex)
            {
                for (int l = 0; l < LevelCount; l++)
                {
                    dest.hold[destIndex][l] = hold[sourceIndex][l];
                    dest.blendIn[destIndex][l] = blendIn[sourceIndex][l];
                    dest.blendOut[destIndex][l] = blendOut[sourceIndex][l];
                    for (int k = 0; k < SlotCount; k++)
                    {
                        List<MorphEntry> morphs = poses[sourceIndex][l][k];
                        List<MorphEntry> copied = dest.poses[destIndex][l][k];
                        copied.Clear();
                        for (int m = 0; m < morphs.Count; m++)
                        {
                            MorphEntry entry = morphs[m];
                            if (entry == null || string.IsNullOrEmpty(entry.id))
                            {
                                continue;
                            }
                            copied.Add(new MorphEntry(entry.id, entry.value));
                        }
                    }
                }
            }

            public bool SameNames(PoseStore other)
            {
                if (other == null || other._names == null || _names == null)
                {
                    return false;
                }
                if (other._names.Length != _names.Length)
                {
                    return false;
                }
                for (int i = 0; i < _names.Length; i++)
                {
                    if (_names[i] != other._names[i])
                    {
                        return false;
                    }
                }
                return true;
            }

            public static float DefaultHold(int levelIndex)
            {
                if (levelIndex == 2)
                {
                    return DefaultHoldL3;
                }
                if (levelIndex == 1)
                {
                    return DefaultHoldL2;
                }
                return DefaultHoldL1;
            }

            public List<MorphEntry> GetSlot(string state, int levelOneBased, int slotOneBased)
            {
                List<MorphEntry> morphs = SlotOrNull(state, levelOneBased, slotOneBased);
                if (morphs == null)
                {
                    return new List<MorphEntry>();
                }
                return morphs;
            }

            public MorphEntry FindMorph(string state, int levelOneBased, int slotOneBased, string id)
            {
                List<MorphEntry> morphs = SlotOrNull(state, levelOneBased, slotOneBased);
                if (morphs == null || string.IsNullOrEmpty(id))
                {
                    return null;
                }
                for (int i = 0; i < morphs.Count; i++)
                {
                    if (morphs[i].id == id)
                    {
                        return morphs[i];
                    }
                }
                return null;
            }

            public bool UpsertMorph(string state, int levelOneBased, int slotOneBased, string id, float value)
            {
                List<MorphEntry> morphs = SlotOrNull(state, levelOneBased, slotOneBased);
                if (morphs == null || string.IsNullOrEmpty(id))
                {
                    return false;
                }
                for (int i = 0; i < morphs.Count; i++)
                {
                    if (morphs[i].id == id)
                    {
                        morphs[i].value = value;
                        return true;
                    }
                }
                morphs.Add(new MorphEntry(id, value));
                return true;
            }

            public bool RemoveMorph(string state, int levelOneBased, int slotOneBased, string id)
            {
                List<MorphEntry> morphs = SlotOrNull(state, levelOneBased, slotOneBased);
                if (morphs == null || string.IsNullOrEmpty(id))
                {
                    return false;
                }
                for (int i = 0; i < morphs.Count; i++)
                {
                    if (morphs[i].id == id)
                    {
                        morphs.RemoveAt(i);
                        return true;
                    }
                }
                return false;
            }

            public void ClearSlot(string state, int levelOneBased, int slotOneBased)
            {
                List<MorphEntry> morphs = SlotOrNull(state, levelOneBased, slotOneBased);
                if (morphs != null)
                {
                    morphs.Clear();
                }
            }

            public bool SetSlot(string state, int levelOneBased, int slotOneBased, List<MorphEntry> morphs)
            {
                List<MorphEntry> dest = SlotOrNull(state, levelOneBased, slotOneBased);
                if (dest == null)
                {
                    return false;
                }
                dest.Clear();
                if (morphs == null)
                {
                    return true;
                }
                for (int i = 0; i < morphs.Count; i++)
                {
                    MorphEntry entry = morphs[i];
                    if (entry == null || string.IsNullOrEmpty(entry.id))
                    {
                        continue;
                    }
                    dest.Add(new MorphEntry(entry.id, entry.value));
                }
                return true;
            }

            private List<MorphEntry> SlotOrNull(string state, int levelOneBased, int slotOneBased)
            {
                int s = IndexOfExact(state);
                int l = levelOneBased - 1;
                int k = slotOneBased - 1;
                if (s < 0 || l < 0 || l >= LevelCount || k < 0 || k >= SlotCount)
                {
                    return null;
                }
                return poses[s][l][k];
            }

            public int CountFilled()
            {
                int n = 0;
                if (poses == null || _names == null)
                {
                    return 0;
                }
                for (int s = 0; s < _names.Length; s++)
                {
                    for (int l = 0; l < LevelCount; l++)
                    {
                        for (int k = 0; k < SlotCount; k++)
                        {
                            if (poses[s][l][k].Count > 0)
                            {
                                n++;
                            }
                        }
                    }
                }
                return n;
            }

            public void CollectFilledSlots(string state, int levelOneBased, List<int> dest)
            {
                dest.Clear();
                int s = IndexOfExact(state);
                int l = levelOneBased - 1;
                if (s < 0 || l < 0 || l >= LevelCount)
                {
                    return;
                }
                for (int k = 0; k < SlotCount; k++)
                {
                    if (poses[s][l][k].Count > 0)
                    {
                        dest.Add(k + 1);
                    }
                }
            }

            public float GetHold(string state, int levelOneBased)
            {
                return TimingAt(hold, state, levelOneBased, DefaultHold(levelOneBased - 1));
            }

            public void SetHold(string state, int levelOneBased, float value)
            {
                SetTiming(hold, state, levelOneBased, value);
            }

            public float GetBlendIn(string state, int levelOneBased)
            {
                return TimingAt(blendIn, state, levelOneBased, DefaultBlendIn);
            }

            public void SetBlendIn(string state, int levelOneBased, float value)
            {
                SetTiming(blendIn, state, levelOneBased, value);
            }

            public float GetBlendOut(string state, int levelOneBased)
            {
                return TimingAt(blendOut, state, levelOneBased, DefaultBlendOut);
            }

            public void SetBlendOut(string state, int levelOneBased, float value)
            {
                SetTiming(blendOut, state, levelOneBased, value);
            }

            private float TimingAt(float[][] table, string state, int levelOneBased, float fallback)
            {
                int s = IndexOfExact(state);
                int l = levelOneBased - 1;
                if (s < 0 || l < 0 || l >= LevelCount || table == null || table[s] == null)
                {
                    return fallback;
                }
                return table[s][l];
            }

            private void SetTiming(float[][] table, string state, int levelOneBased, float value)
            {
                int s = IndexOfExact(state);
                int l = levelOneBased - 1;
                if (s < 0 || l < 0 || l >= LevelCount || table == null || table[s] == null)
                {
                    return;
                }
                if (value < 0f)
                {
                    value = 0f;
                }
                table[s][l] = value;
            }

            public JSONClass ToJSON()
            {
                JSONClass root = new JSONClass();
                root["version"].AsInt = 2;

                JSONArray stateArr = new JSONArray();
                JSONClass timings = new JSONClass();
                JSONClass posesJson = new JSONClass();
                for (int s = 0; s < _names.Length; s++)
                {
                    string stateName = _names[s];
                    stateArr.Add(new JSONData(stateName));
                    JSONClass stateTimings = new JSONClass();
                    JSONClass statePoses = new JSONClass();
                    for (int l = 0; l < LevelCount; l++)
                    {
                        string levelKey = (l + 1).ToString();
                        JSONClass timing = new JSONClass();
                        timing["hold"].AsFloat = hold[s][l];
                        timing["blendIn"].AsFloat = blendIn[s][l];
                        timing["blendOut"].AsFloat = blendOut[s][l];
                        stateTimings[levelKey] = timing;

                        JSONClass levelPoses = new JSONClass();
                        for (int k = 0; k < SlotCount; k++)
                        {
                            string slotKey = (k + 1).ToString();
                            JSONArray slotArr = new JSONArray();
                            List<MorphEntry> morphs = poses[s][l][k];
                            for (int m = 0; m < morphs.Count; m++)
                            {
                                JSONClass entry = new JSONClass();
                                entry["id"] = morphs[m].id;
                                entry["value"].AsFloat = morphs[m].value;
                                slotArr.Add(entry);
                            }
                            levelPoses[slotKey] = slotArr;
                        }
                        statePoses[levelKey] = levelPoses;
                    }
                    timings[stateName] = stateTimings;
                    posesJson[stateName] = statePoses;
                }

                root["states"] = stateArr;
                root["timings"] = timings;
                root["poses"] = posesJson;
                return root;
            }

            public static bool ContainsStore(JSONClass jc)
            {
                return jc != null && HasStorePayload(jc);
            }

            public static bool TryFromJSON(JSONClass jc, out PoseStore store, out string error, out string labelNote)
            {
                store = null;
                error = null;
                labelNote = null;
                if (jc == null || !HasStorePayload(jc))
                {
                    return false;
                }

                int version = 0;
                if (jc.HasKey("version"))
                {
                    version = jc["version"].AsInt;
                }
                if (version >= 2 || jc.HasKey("states"))
                {
                    if (version != 2)
                    {
                        error = "unsupported store version '" + version + "'";
                        return false;
                    }
                    return TryFromJSONV2(jc, out store, out error);
                }
                if (version == 1 || jc.HasKey("timings") || jc.HasKey("poses") || jc.HasKey("labels"))
                {
                    return TryFromJSONV1(jc, out store, out error, out labelNote);
                }
                error = "unsupported store version '" + version + "'";
                return false;
            }

            private static bool HasStorePayload(JSONClass jc)
            {
                return jc.HasKey("version")
                    || jc.HasKey("states")
                    || jc.HasKey("timings")
                    || jc.HasKey("poses")
                    || jc.HasKey("labels");
            }

            private static bool TryFromJSONV2(JSONClass jc, out PoseStore store, out string error)
            {
                store = null;
                error = null;
                if (!jc.HasKey("states"))
                {
                    error = "missing state list";
                    return false;
                }
                JSONArray stateArr = jc["states"].AsArray;
                if (stateArr == null)
                {
                    error = "state list is not a list";
                    return false;
                }

                List<string> names = new List<string>();
                for (int i = 0; i < stateArr.Count; i++)
                {
                    JSONNode item = stateArr[i];
                    string raw = item == null ? "" : item.Value;
                    string validated;
                    if (!TryValidateStateName(raw, out validated, out error))
                    {
                        return false;
                    }
                    for (int j = 0; j < names.Count; j++)
                    {
                        if (string.Equals(names[j], validated, StringComparison.OrdinalIgnoreCase))
                        {
                            error = "duplicate state name '" + validated + "'";
                            return false;
                        }
                    }
                    names.Add(validated);
                }
                if (names.Count < MinStates || names.Count > MaxStates)
                {
                    error = "state count " + names.Count + " is outside 1-6";
                    return false;
                }

                PoseStore parsed = CreateFromNames(names);
                JSONClass timings = jc.HasKey("timings") ? jc["timings"].AsObject : null;
                JSONClass posesJson = jc.HasKey("poses") ? jc["poses"].AsObject : null;
                if (jc.HasKey("timings") && timings == null)
                {
                    error = "timings is not an object";
                    return false;
                }
                if (jc.HasKey("poses") && posesJson == null)
                {
                    error = "poses is not an object";
                    return false;
                }
                if (!parsed.RejectUnknownStateKeys(timings, "timing", out error))
                {
                    return false;
                }
                if (!parsed.RejectUnknownStateKeys(posesJson, "pose", out error))
                {
                    return false;
                }
                if (!parsed.ReadTimingsJson(timings, out error))
                {
                    return false;
                }
                if (!parsed.ReadPosesJson(posesJson, out error))
                {
                    return false;
                }
                store = parsed;
                return true;
            }

            private static bool TryFromJSONV1(JSONClass jc, out PoseStore store, out string error, out string labelNote)
            {
                store = null;
                error = null;
                labelNote = V1LabelNote(jc);
                PoseStore parsed = CreateV1Shell();
                JSONClass timings = jc.HasKey("timings") ? jc["timings"].AsObject : null;
                JSONClass posesJson = jc.HasKey("poses") ? jc["poses"].AsObject : null;
                if (!parsed.ReadTimingsJson(timings, out error))
                {
                    return false;
                }
                if (!parsed.ReadPosesJson(posesJson, out error))
                {
                    return false;
                }
                store = parsed;
                return true;
            }

            private static string V1LabelNote(JSONClass jc)
            {
                if (!jc.HasKey("labels"))
                {
                    return "ExpressionStack: v1 scene labels dropped.";
                }
                JSONClass labels = jc["labels"].AsObject;
                if (labels == null)
                {
                    return "ExpressionStack: v1 scene labels dropped.";
                }
                StringBuilder sb = new StringBuilder();
                sb.Append("ExpressionStack: v1 scene labels dropped:");
                bool any = false;
                foreach (KeyValuePair<string, JSONNode> kv in labels)
                {
                    any = true;
                    sb.Append(" ");
                    sb.Append(kv.Key);
                    sb.Append("=");
                    sb.Append(kv.Value == null ? "" : kv.Value.Value);
                }
                if (!any)
                {
                    return "ExpressionStack: v1 scene labels dropped.";
                }
                return sb.ToString();
            }

            private bool RejectUnknownStateKeys(JSONClass obj, string kind, out string error)
            {
                error = null;
                if (obj == null)
                {
                    return true;
                }
                foreach (KeyValuePair<string, JSONNode> kv in obj)
                {
                    if (IndexOfIgnoreCase(kv.Key) < 0)
                    {
                        error = "unknown " + kind + " state '" + kv.Key + "'";
                        return false;
                    }
                }
                return true;
            }

            private bool ReadTimingsJson(JSONClass timings, out string error)
            {
                error = null;
                if (timings == null)
                {
                    return true;
                }
                for (int s = 0; s < _names.Length; s++)
                {
                    JSONNode node = ChildIgnoreCase(timings, _names[s]);
                    if (node == null)
                    {
                        continue;
                    }
                    JSONClass stateTimings = node.AsObject;
                    if (stateTimings == null)
                    {
                        continue;
                    }
                    for (int l = 0; l < LevelCount; l++)
                    {
                        string levelKey = (l + 1).ToString();
                        if (!stateTimings.HasKey(levelKey))
                        {
                            continue;
                        }
                        JSONClass timing = stateTimings[levelKey].AsObject;
                        if (timing == null)
                        {
                            continue;
                        }
                        if (timing.HasKey("hold"))
                        {
                            hold[s][l] = timing["hold"].AsFloat;
                        }
                        if (timing.HasKey("blendIn"))
                        {
                            blendIn[s][l] = timing["blendIn"].AsFloat;
                        }
                        if (timing.HasKey("blendOut"))
                        {
                            blendOut[s][l] = timing["blendOut"].AsFloat;
                        }
                        if (hold[s][l] < 0f)
                        {
                            hold[s][l] = 0f;
                        }
                        if (blendIn[s][l] < 0f)
                        {
                            blendIn[s][l] = 0f;
                        }
                        if (blendOut[s][l] < 0f)
                        {
                            blendOut[s][l] = 0f;
                        }
                    }
                }
                return true;
            }

            private bool ReadPosesJson(JSONClass posesJson, out string error)
            {
                error = null;
                if (posesJson == null)
                {
                    return true;
                }
                for (int s = 0; s < _names.Length; s++)
                {
                    JSONNode node = ChildIgnoreCase(posesJson, _names[s]);
                    if (node == null)
                    {
                        continue;
                    }
                    JSONClass statePoses = node.AsObject;
                    if (statePoses == null)
                    {
                        continue;
                    }
                    for (int l = 0; l < LevelCount; l++)
                    {
                        string levelKey = (l + 1).ToString();
                        if (!statePoses.HasKey(levelKey))
                        {
                            continue;
                        }
                        JSONClass levelPoses = statePoses[levelKey].AsObject;
                        if (levelPoses == null)
                        {
                            continue;
                        }
                        for (int k = 0; k < SlotCount; k++)
                        {
                            string slotKey = (k + 1).ToString();
                            if (!levelPoses.HasKey(slotKey))
                            {
                                continue;
                            }
                            JSONArray slotArr = levelPoses[slotKey].AsArray;
                            if (slotArr == null)
                            {
                                continue;
                            }
                            List<MorphEntry> morphs = poses[s][l][k];
                            morphs.Clear();
                            for (int m = 0; m < slotArr.Count; m++)
                            {
                                JSONClass entry = slotArr[m].AsObject;
                                if (entry == null || !entry.HasKey("id"))
                                {
                                    continue;
                                }
                                string id = entry["id"].Value;
                                if (string.IsNullOrEmpty(id))
                                {
                                    continue;
                                }
                                float value = entry.HasKey("value") ? entry["value"].AsFloat : 0f;
                                morphs.Add(new MorphEntry(id, value));
                            }
                        }
                    }
                }
                return true;
            }

            private static JSONNode ChildIgnoreCase(JSONClass obj, string name)
            {
                if (obj == null || string.IsNullOrEmpty(name))
                {
                    return null;
                }
                if (obj.HasKey(name))
                {
                    return obj[name];
                }
                foreach (KeyValuePair<string, JSONNode> kv in obj)
                {
                    if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return kv.Value;
                    }
                }
                return null;
            }

            public string ToConfigCsv()
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("format,2\n");
                sb.Append("state\n");
                for (int s = 0; s < _names.Length; s++)
                {
                    sb.Append(CsvEscape(_names[s]));
                    sb.Append('\n');
                }
                sb.Append('\n');
                sb.Append("state,level,hold,blendIn,blendOut\n");
                for (int s = 0; s < _names.Length; s++)
                {
                    for (int l = 0; l < LevelCount; l++)
                    {
                        sb.Append(CsvEscape(_names[s]));
                        sb.Append(',');
                        sb.Append(l + 1);
                        sb.Append(',');
                        sb.Append(FormatCsvFloat(hold[s][l]));
                        sb.Append(',');
                        sb.Append(FormatCsvFloat(blendIn[s][l]));
                        sb.Append(',');
                        sb.Append(FormatCsvFloat(blendOut[s][l]));
                        sb.Append('\n');
                    }
                }
                sb.Append('\n');
                sb.Append("state,level,slot,id,value\n");
                for (int s = 0; s < _names.Length; s++)
                {
                    for (int l = 0; l < LevelCount; l++)
                    {
                        for (int k = 0; k < SlotCount; k++)
                        {
                            List<MorphEntry> morphs = poses[s][l][k];
                            if (morphs.Count == 0)
                            {
                                sb.Append(CsvEscape(_names[s]));
                                sb.Append(',');
                                sb.Append(l + 1);
                                sb.Append(',');
                                sb.Append(k + 1);
                                sb.Append(",,\n");
                            }
                            else
                            {
                                for (int m = 0; m < morphs.Count; m++)
                                {
                                    sb.Append(CsvEscape(_names[s]));
                                    sb.Append(',');
                                    sb.Append(l + 1);
                                    sb.Append(',');
                                    sb.Append(k + 1);
                                    sb.Append(',');
                                    sb.Append(CsvEscape(morphs[m].id));
                                    sb.Append(',');
                                    sb.Append(FormatCsvFloat(morphs[m].value));
                                    sb.Append('\n');
                                }
                            }
                        }
                    }
                }
                return sb.ToString();
            }

            public static bool TryParseConfigCsv(string text, out PoseStore store, out string error)
            {
                store = null;
                error = null;
                if (string.IsNullOrEmpty(text))
                {
                    error = "file is empty";
                    return false;
                }
                if (text[0] == '\uFEFF')
                {
                    text = text.Substring(1);
                }

                string normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
                string[] lines = normalized.Split('\n');
                List<string> fields = new List<string>();
                int i = 0;
                bool blank;
                while (i < lines.Length)
                {
                    if (!ReadCsvRow(lines[i], fields, out blank))
                    {
                        error = "unreadable CSV";
                        return false;
                    }
                    if (!blank)
                    {
                        break;
                    }
                    i++;
                }
                if (i >= lines.Length)
                {
                    error = "file is empty";
                    return false;
                }
                if (HeaderKind(fields) == "format")
                {
                    return TryParseV2(lines, i, out store, out error);
                }
                return TryParseV1(lines, i, fields, out store, out error);
            }

            private static bool TryParseV2(string[] lines, int start, out PoseStore store, out string error)
            {
                store = null;
                error = null;
                bool sawFormat = false;
                bool sawStates = false;
                bool sawTimings = false;
                bool sawPoses = false;
                string mode = "";
                List<string> names = new List<string>();
                List<PendingRow> timingRows = new List<PendingRow>();
                List<PendingRow> poseRows = new List<PendingRow>();
                List<string> fields = new List<string>();

                int i = start;
                while (i < lines.Length)
                {
                    string raw = lines[i];
                    bool blank;
                    if (!ReadCsvRow(raw, fields, out blank))
                    {
                        error = "unreadable CSV at line " + (i + 1);
                        return false;
                    }
                    if (blank)
                    {
                        mode = "";
                        i++;
                        continue;
                    }

                    string kind = HeaderKind(fields);
                    bool asStateName = mode == "state" && kind == "state";
                    if (!asStateName && kind.Length > 0)
                    {
                        if (kind == "worksheet")
                        {
                            error = "this is a morph worksheet, not a config (line " + (i + 1) + ")";
                            return false;
                        }
                        if (kind == "labels")
                        {
                            error = "v2 files do not use bank,label (line " + (i + 1) + ")";
                            return false;
                        }
                        if (kind == "format")
                        {
                            if (sawFormat)
                            {
                                error = "duplicate format row (line " + (i + 1) + ")";
                                return false;
                            }
                            if (fields.Count != 2 || fields[1] != "2")
                            {
                                string ver = fields.Count > 1 ? fields[1] : "";
                                error = "unsupported format version '" + ver + "'";
                                return false;
                            }
                            sawFormat = true;
                            mode = "";
                            i++;
                            continue;
                        }
                        if (kind == "state")
                        {
                            if (sawStates)
                            {
                                error = "duplicate state list (line " + (i + 1) + ")";
                                return false;
                            }
                            sawStates = true;
                            mode = "state";
                            i++;
                            continue;
                        }
                        if (kind == "timing")
                        {
                            if (sawTimings)
                            {
                                error = "duplicate timing section (line " + (i + 1) + ")";
                                return false;
                            }
                            sawTimings = true;
                            mode = "timing";
                            i++;
                            continue;
                        }
                        if (kind == "pose")
                        {
                            if (sawPoses)
                            {
                                error = "duplicate pose section (line " + (i + 1) + ")";
                                return false;
                            }
                            sawPoses = true;
                            mode = "pose";
                            i++;
                            continue;
                        }
                    }

                    if (mode == "state")
                    {
                        if (fields.Count != 1)
                        {
                            error = "bad state name '" + raw.Trim() + "' (line " + (i + 1) + ")";
                            return false;
                        }
                        string validated;
                        if (!TryValidateStateName(fields[0], out validated, out error))
                        {
                            error = error + " (line " + (i + 1) + ")";
                            return false;
                        }
                        for (int n = 0; n < names.Count; n++)
                        {
                            if (string.Equals(names[n], validated, StringComparison.OrdinalIgnoreCase))
                            {
                                error = "duplicate state name '" + validated + "' (line " + (i + 1) + ")";
                                return false;
                            }
                        }
                        names.Add(validated);
                    }
                    else if (mode == "timing")
                    {
                        timingRows.Add(PendingRow.Copy(i + 1, fields));
                    }
                    else if (mode == "pose")
                    {
                        poseRows.Add(PendingRow.Copy(i + 1, fields));
                    }
                    else
                    {
                        error = "unexpected row at line " + (i + 1);
                        return false;
                    }
                    i++;
                }

                if (!sawFormat)
                {
                    error = "missing format,2";
                    return false;
                }
                if (!sawStates)
                {
                    error = "missing state list";
                    return false;
                }
                if (names.Count < MinStates || names.Count > MaxStates)
                {
                    error = "state count " + names.Count + " is outside 1-6";
                    return false;
                }
                if (!sawPoses)
                {
                    error = "missing pose section (state,level,slot,id,value)";
                    return false;
                }

                PoseStore parsed = CreateFromNames(names);
                for (int r = 0; r < timingRows.Count; r++)
                {
                    string rowError;
                    if (!parsed.ApplyTimingRow(timingRows[r].fields, true, out rowError))
                    {
                        error = rowError + " (line " + timingRows[r].line + ")";
                        return false;
                    }
                }
                for (int r = 0; r < poseRows.Count; r++)
                {
                    string rowError;
                    if (!parsed.ApplyPoseRow(poseRows[r].fields, true, out rowError))
                    {
                        error = rowError + " (line " + poseRows[r].line + ")";
                        return false;
                    }
                }
                store = parsed;
                return true;
            }

            private static bool TryParseV1(string[] lines, int start, List<string> fields, out PoseStore store, out string error)
            {
                store = null;
                error = null;
                int i = start;
                if (IsMorphWorksheetHeader(fields))
                {
                    error = "this is a morph worksheet, not a template config";
                    return false;
                }
                if (HeaderKind(fields) != "timing")
                {
                    error = "wrong headers (expected state,level,hold,blendIn,blendOut)";
                    return false;
                }

                PoseStore parsed = CreateV1Shell();
                i++;
                bool sawPoseHeader = false;
                while (i < lines.Length)
                {
                    string raw = lines[i];
                    bool blank;
                    if (!ReadCsvRow(raw, fields, out blank))
                    {
                        error = "unreadable CSV at timings line " + (i + 1);
                        return false;
                    }
                    if (blank)
                    {
                        i++;
                        break;
                    }
                    string kind = HeaderKind(fields);
                    if (kind == "pose" || kind == "labels")
                    {
                        if (kind == "pose")
                        {
                            sawPoseHeader = true;
                        }
                        break;
                    }
                    string rowError;
                    if (!parsed.ApplyTimingRow(fields, false, out rowError))
                    {
                        error = rowError + " (line " + (i + 1) + ")";
                        return false;
                    }
                    i++;
                }

                if (!sawPoseHeader)
                {
                    bool blank;
                    while (i < lines.Length)
                    {
                        if (!ReadCsvRow(lines[i], fields, out blank))
                        {
                            error = "unreadable CSV at line " + (i + 1);
                            return false;
                        }
                        if (!blank)
                        {
                            break;
                        }
                        i++;
                    }
                    if (i < lines.Length && HeaderKind(fields) == "labels")
                    {
                        string labelError;
                        if (!parsed.TryConsumeLabelsSection(lines, ref i, fields, out labelError))
                        {
                            error = labelError;
                            return false;
                        }
                        while (i < lines.Length)
                        {
                            if (!ReadCsvRow(lines[i], fields, out blank))
                            {
                                error = "unreadable CSV at line " + (i + 1);
                                return false;
                            }
                            if (!blank)
                            {
                                break;
                            }
                            i++;
                        }
                    }
                    if (i >= lines.Length || HeaderKind(fields) != "pose")
                    {
                        error = "missing pose section (state,level,slot,id,value)";
                        return false;
                    }
                }

                i++;
                while (i < lines.Length)
                {
                    string raw = lines[i];
                    bool blankRow;
                    if (!ReadCsvRow(raw, fields, out blankRow))
                    {
                        error = "unreadable CSV at pose line " + (i + 1);
                        return false;
                    }
                    if (blankRow)
                    {
                        i++;
                        continue;
                    }
                    if (HeaderKind(fields) == "labels")
                    {
                        string labelError;
                        if (!parsed.TryConsumeLabelsSection(lines, ref i, fields, out labelError))
                        {
                            error = labelError;
                            return false;
                        }
                        continue;
                    }
                    string rowError;
                    if (!parsed.ApplyPoseRow(fields, false, out rowError))
                    {
                        error = rowError + " (line " + (i + 1) + ")";
                        return false;
                    }
                    i++;
                }

                string renameError;
                if (!parsed.FinishV1Labels(out renameError))
                {
                    error = renameError;
                    return false;
                }
                store = parsed;
                return true;
            }

            private bool ApplyTimingRow(List<string> fields, bool ignoreCase, out string error)
            {
                error = null;
                if (fields.Count < 5)
                {
                    error = "timing row needs state,level,hold,blendIn,blendOut";
                    return false;
                }
                string canonical;
                if (!TryBindState(fields[0], ignoreCase, out canonical))
                {
                    error = "unknown timing state '" + fields[0] + "'";
                    return false;
                }
                int level;
                if (!TryParseOneToThree(fields[1], out level))
                {
                    error = "invalid timing level '" + fields[1] + "'";
                    return false;
                }
                float holdVal;
                float blendInVal;
                float blendOutVal;
                if (!TryParseCsvFloat(fields[2], out holdVal) || !TryParseCsvFloat(fields[3], out blendInVal) || !TryParseCsvFloat(fields[4], out blendOutVal))
                {
                    error = "invalid timing numbers for " + fields[0] + " " + level;
                    return false;
                }
                SetHold(canonical, level, holdVal);
                SetBlendIn(canonical, level, blendInVal);
                SetBlendOut(canonical, level, blendOutVal);
                return true;
            }

            private bool ApplyPoseRow(List<string> fields, bool ignoreCase, out string error)
            {
                error = null;
                if (fields.Count < 3)
                {
                    error = "pose row needs state,level,slot";
                    return false;
                }
                string canonical;
                if (!TryBindState(fields[0], ignoreCase, out canonical))
                {
                    error = "unknown pose state '" + fields[0] + "'";
                    return false;
                }
                int level;
                int slot;
                if (!TryParseOneToThree(fields[1], out level) || !TryParseOneToThree(fields[2], out slot))
                {
                    error = "invalid pose level/slot for " + fields[0];
                    return false;
                }
                string id = fields.Count > 3 ? fields[3] : "";
                if (string.IsNullOrEmpty(id))
                {
                    return true;
                }
                float value = 0f;
                if (fields.Count > 4 && !string.IsNullOrEmpty(fields[4]))
                {
                    if (!TryParseCsvFloat(fields[4], out value))
                    {
                        error = "invalid morph value for " + id;
                        return false;
                    }
                }
                UpsertMorph(canonical, level, slot, id, value);
                return true;
            }

            private bool TryConsumeLabelsSection(
                string[] lines,
                ref int i,
                List<string> fields,
                out string error)
            {
                error = null;
                i++;
                while (i < lines.Length)
                {
                    string raw = lines[i];
                    bool blank;
                    if (!ReadCsvRow(raw, fields, out blank))
                    {
                        error = "unreadable CSV at label line " + (i + 1);
                        return false;
                    }
                    if (blank)
                    {
                        i++;
                        return true;
                    }
                    string kind = HeaderKind(fields);
                    if (kind == "pose" || kind == "labels" || kind == "timing")
                    {
                        return true;
                    }
                    string rowError;
                    if (!ApplyLabelRow(fields, out rowError))
                    {
                        error = rowError + " (line " + (i + 1) + ")";
                        return false;
                    }
                    i++;
                }
                return true;
            }

            private bool ApplyLabelRow(List<string> fields, out string error)
            {
                error = null;
                if (fields.Count < 1 || string.IsNullOrEmpty(fields[0]))
                {
                    error = "label row needs bank,label";
                    return false;
                }
                int s = IndexOfExact(fields[0]);
                if (s < 0)
                {
                    error = "unknown label bank '" + fields[0] + "'";
                    return false;
                }
                if (fields.Count < 2 || string.IsNullOrEmpty(fields[1]))
                {
                    return true;
                }
                if (_v1Labels == null)
                {
                    _v1Labels = new string[_names.Length];
                }
                _v1Labels[s] = fields[1];
                return true;
            }

            private bool FinishV1Labels(out string error)
            {
                error = null;
                if (_v1Labels == null)
                {
                    return true;
                }
                List<string> next = new List<string>();
                for (int i = 0; i < _names.Length; i++)
                {
                    string raw = _names[i];
                    if (_v1Labels[i] != null)
                    {
                        raw = _v1Labels[i];
                    }
                    string validated;
                    if (!TryValidateStateName(raw, out validated, out error))
                    {
                        return false;
                    }
                    for (int j = 0; j < next.Count; j++)
                    {
                        if (string.Equals(next[j], validated, StringComparison.OrdinalIgnoreCase))
                        {
                            error = "duplicate state name '" + validated + "'";
                            return false;
                        }
                    }
                    next.Add(validated);
                }
                for (int i = 0; i < next.Count; i++)
                {
                    _names[i] = next[i];
                }
                _v1Labels = null;
                return true;
            }

            private bool TryBindState(string raw, bool ignoreCase, out string canonical)
            {
                canonical = null;
                int s = ignoreCase ? IndexOfIgnoreCase(raw) : IndexOfExact(raw);
                if (s < 0)
                {
                    return false;
                }
                canonical = _names[s];
                return true;
            }

            private static bool TryValidateStateName(string raw, out string name, out string error)
            {
                name = raw == null ? "" : raw.Trim();
                error = null;
                if (name.Length == 0)
                {
                    error = "bad state name ''";
                    return false;
                }
                if (name.Length > MaxNameLength)
                {
                    error = "bad state name '" + name + "'";
                    return false;
                }
                if (string.Equals(name, "None", StringComparison.OrdinalIgnoreCase))
                {
                    error = "bad state name '" + name + "'";
                    return false;
                }
                for (int i = 0; i < name.Length; i++)
                {
                    char c = name[i];
                    bool ok = (c >= 'A' && c <= 'Z')
                        || (c >= 'a' && c <= 'z')
                        || (c >= '0' && c <= '9')
                        || c == ' '
                        || c == '-'
                        || c == '_'
                        || c == '\'';
                    if (!ok)
                    {
                        error = "bad state name '" + name + "'";
                        return false;
                    }
                }
                return true;
            }

            private static string HeaderKind(List<string> fields)
            {
                if (fields == null || fields.Count == 0)
                {
                    return "";
                }
                if (IsMorphWorksheetHeader(fields))
                {
                    return "worksheet";
                }
                if (HeadersMatch(fields, new string[] { "state", "level", "hold", "blendIn", "blendOut" }))
                {
                    return "timing";
                }
                if (HeadersMatch(fields, new string[] { "state", "level", "slot", "id", "value" }))
                {
                    return "pose";
                }
                if (HeadersMatch(fields, new string[] { "bank", "label" }))
                {
                    return "labels";
                }
                if (fields.Count == 2 && string.Equals(fields[0], "format", StringComparison.OrdinalIgnoreCase))
                {
                    return "format";
                }
                if (fields.Count == 1 && string.Equals(fields[0], "state", StringComparison.OrdinalIgnoreCase))
                {
                    return "state";
                }
                return "";
            }

            private static bool IsMorphWorksheetHeader(List<string> fields)
            {
                return HeadersMatch(fields, new string[] { "id", "value" })
                    || HeadersMatch(fields, new string[] { "id", "value", "region", "min", "max", "has_morph_formulas", "drives" });
            }

            private static bool HeadersMatch(List<string> fields, string[] expected)
            {
                if (fields == null || expected == null || fields.Count < expected.Length)
                {
                    return false;
                }
                for (int i = 0; i < expected.Length; i++)
                {
                    if (!string.Equals(fields[i], expected[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                for (int i = expected.Length; i < fields.Count; i++)
                {
                    if (!string.IsNullOrEmpty(fields[i]))
                    {
                        return false;
                    }
                }
                return true;
            }

            private static bool ReadCsvRow(string raw, List<string> fields, out bool blank)
            {
                blank = false;
                if (fields == null)
                {
                    return false;
                }
                if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(raw.Trim()))
                {
                    fields.Clear();
                    blank = true;
                    return true;
                }
                if (!ParseCsvLine(raw, fields))
                {
                    return false;
                }
                while (fields.Count > 0 && string.IsNullOrEmpty(fields[fields.Count - 1]))
                {
                    fields.RemoveAt(fields.Count - 1);
                }
                if (fields.Count == 0)
                {
                    blank = true;
                }
                return true;
            }

            private static bool ParseCsvLine(string line, List<string> fields)
            {
                fields.Clear();
                if (line == null)
                {
                    return false;
                }
                StringBuilder cur = new StringBuilder();
                bool inQuotes = false;
                for (int i = 0; i < line.Length; i++)
                {
                    char c = line[i];
                    if (inQuotes)
                    {
                        if (c == '"')
                        {
                            if (i + 1 < line.Length && line[i + 1] == '"')
                            {
                                cur.Append('"');
                                i++;
                            }
                            else
                            {
                                inQuotes = false;
                            }
                        }
                        else
                        {
                            cur.Append(c);
                        }
                    }
                    else if (c == '"')
                    {
                        inQuotes = true;
                    }
                    else if (c == ',')
                    {
                        fields.Add(cur.ToString().Trim());
                        cur.Length = 0;
                    }
                    else
                    {
                        cur.Append(c);
                    }
                }
                fields.Add(cur.ToString().Trim());
                return !inQuotes;
            }

            private static bool TryParseOneToThree(string raw, out int n)
            {
                n = 0;
                if (string.IsNullOrEmpty(raw))
                {
                    return false;
                }
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                {
                    return false;
                }
                return n >= 1 && n <= 3;
            }

            private static bool TryParseCsvFloat(string raw, out float value)
            {
                return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            }

            private int IndexOfExact(string state)
            {
                if (_names == null || string.IsNullOrEmpty(state))
                {
                    return -1;
                }
                for (int i = 0; i < _names.Length; i++)
                {
                    if (_names[i] == state)
                    {
                        return i;
                    }
                }
                return -1;
            }

            private int IndexOfIgnoreCase(string state)
            {
                if (_names == null || string.IsNullOrEmpty(state))
                {
                    return -1;
                }
                for (int i = 0; i < _names.Length; i++)
                {
                    if (string.Equals(_names[i], state, StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }
                return -1;
            }

            private class PendingRow
            {
                public int line;
                public List<string> fields;

                public static PendingRow Copy(int line, List<string> source)
                {
                    PendingRow row = new PendingRow();
                    row.line = line;
                    row.fields = new List<string>();
                    for (int i = 0; i < source.Count; i++)
                    {
                        row.fields.Add(source[i]);
                    }
                    return row;
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Unity;

namespace UnityKits.SaveData.Editor
{
    public sealed class PlayerDataViewerWindow : EditorWindow
    {
        private readonly PlayerDataViewerController _controller = new PlayerDataViewerController();
        private ViewerPanel? _panel;

        [MenuItem(PlayerDataEditorMenu.WindowMenuPath)]
        public static void Open()
        {
            PlayerDataViewerWindow window = GetWindow<PlayerDataViewerWindow>();
            window.titleContent = new GUIContent("SaveData Viewer");
        }

        public void CreateGUI()
        {
            string rootPath = EditorPrefs.GetString(ViewerUI.RootPathPrefsKey, Application.persistentDataPath);
            _panel = ViewerUI.BuildInto(rootVisualElement, _controller, rootPath);
        }

        private void OnDisable()
        {
            _panel?.Dispose();
            _panel = null;
        }
    }

    internal static class ViewerUI
    {
        internal const string RootMenuName = "root-menu";
        internal const string RefreshButtonName = "refresh-button";
        internal const string SessionDropdownName = "session-dropdown";
        internal const string SearchFieldName = "search-field";
        internal const string SplitViewName = "split-view";
        internal const string TreeViewName = "save-tree";
        internal const string DetailPaneName = "detail-pane";
        internal const string DetailContentName = "detail-content";
        internal const string DetailHeaderName = "detail-header";
        internal const string DetailStateLabelName = "detail-state-label";
        internal const string DetailPathLabelName = "detail-path-label";
        internal const string FieldsToggleName = "fields-toggle";
        internal const string JsonToggleName = "json-toggle";
        internal const string FieldsSectionName = "fields-section";
        internal const string JsonTextFieldName = "json-text-field";
        internal const string ApplyButtonName = "apply-button";
        internal const string RevertButtonName = "revert-button";
        internal const string ErrorBoxName = "error-box";
        internal const string EmptyStateName = "empty-state";
        internal const string ConflictSectionName = "conflict-section";
        internal const string ConflictSummaryName = "conflict-summary";
        internal const string ConflictEntriesName = "conflict-entries";
        internal const string ConflictReloadButtonName = "conflict-reload-button";

        internal static string RootPathPrefsKey => "PlayerData.Viewer.RootPath." + PlayerSettings.productGUID;

        internal static string JsonViewPrefsKey => "PlayerData.Viewer.JsonView." + PlayerSettings.productGUID;

        internal static ViewerPanel BuildInto(
            VisualElement root,
            PlayerDataViewerController controller,
            string initialRootPath
        )
        {
            return new ViewerPanel(root, controller, initialRootPath);
        }
    }

    internal sealed class ViewerPanel : IDisposable
    {
        private sealed class DraftIdentity
        {
            public DraftIdentity(
                SaveTreeNodeKind kind,
                string? normalizedDirectory,
                int? slot,
                Type? schemaType,
                string? storageKey,
                Type? payloadType,
                SaveStamp? loadedStamp,
                long? registrationId,
                ISaveSession? liveSession,
                string? propertyName
            )
            {
                Kind = kind;
                NormalizedDirectory = normalizedDirectory;
                Slot = slot;
                SchemaType = schemaType;
                StorageKey = storageKey;
                PayloadType = payloadType;
                LoadedStamp = loadedStamp;
                RegistrationId = registrationId;
                LiveSession = liveSession;
                PropertyName = propertyName;
            }

            public SaveTreeNodeKind Kind { get; }
            public string? NormalizedDirectory { get; }
            public int? Slot { get; }
            public Type? SchemaType { get; }
            public string? StorageKey { get; }
            public Type? PayloadType { get; }
            public SaveStamp? LoadedStamp { get; }
            public long? RegistrationId { get; }
            public ISaveSession? LiveSession { get; }
            public string? PropertyName { get; }
        }

        private readonly PlayerDataViewerController _controller;
        private readonly ToolbarMenu _rootMenu;
        private readonly DropdownField _sessionDropdown;
        private readonly ToolbarSearchField _searchField;
        private readonly TreeView _treeView;
        private readonly VisualElement _detailContent;
        private readonly Label _detailHeader;
        private readonly Label _detailStateLabel;
        private readonly Label _detailPathLabel;
        private readonly ToolbarToggle _fieldsToggle;
        private readonly ToolbarToggle _jsonToggle;
        private readonly ScrollView _fieldsScroll;
        private readonly VisualElement _fieldsSection;
        private readonly ScrollView _jsonScroll;
        private readonly TextField _jsonField;
        private readonly Button _applyButton;
        private readonly Button _revertButton;
        private readonly HelpBox _errorBox;
        private readonly VisualElement _conflictSection;
        private readonly Label _conflictSummaryLabel;
        private readonly ScrollView _conflictEntriesContainer;
        private readonly VisualElement _emptyState;
        private readonly List<TreeViewItemData<SaveTreeNode>> _visibleItems =
            new List<TreeViewItemData<SaveTreeNode>>();
        private readonly Dictionary<long, LiveSessionView> _liveViews = new Dictionary<long, LiveSessionView>();
        private readonly Action _registryChangedHandler;
        private readonly Action<PlayModeStateChange> _playModeChangedHandler;
        private readonly int _mainThreadId;
        private readonly SynchronizationContext? _mainSyncContext;
        private readonly SendOrPostCallback _flushLiveRefreshCallback;
        private readonly EditorApplication.CallbackFunction _flushLiveRefreshDelayCall;
        private int _liveRefreshQueued;
        private bool _disposed;
        private string _rootPath;
        private string _filter = string.Empty;
        private IReadOnlyList<LoadedSave> _cachedLoadedSaves = Array.Empty<LoadedSave>();
        private Dictionary<string, string> _cachedFailedSaveErrors = new Dictionary<string, string>(
            StringComparer.Ordinal
        );
        private IReadOnlyList<SaveTreeNode> _treeRoots = Array.Empty<SaveTreeNode>();
        private SaveTreeNode? _selectedNode;
        private DraftIdentity? _draftIdentity;
        private long _capturedLiveVersion;
        private bool _isOrphaned;
        private string? _orphanReason;
        private bool _hasReadFailure;
        private string? _readFailureReason;
        private DocumentConflictInfo? _activeConflict;
        private Type? _payloadType;
        private Type? _entityType;
        private Type? _keyType;
        private bool _isCollection;
        private bool _editable;
        private bool _jsonViewActive;
        private bool _preferredJsonView;
        private string? _originalJson;
        private IFieldsEditor? _fields;

        internal ViewerPanel(VisualElement root, PlayerDataViewerController controller, string initialRootPath)
        {
            _controller = controller;
            _rootPath = initialRootPath;
            _preferredJsonView = EditorPrefs.GetBool(ViewerUI.JsonViewPrefsKey, false);
            _mainThreadId = Environment.CurrentManagedThreadId;
            _mainSyncContext = SynchronizationContext.Current;
            _flushLiveRefreshCallback = _ => FlushQueuedLiveRefreshOnMainThread();
            _flushLiveRefreshDelayCall = FlushQueuedLiveRefreshOnMainThread;
            controller.RefreshSessionTypes();
            root.Clear();

            string[] styleGuids = AssetDatabase.FindAssets("PlayerDataViewerWindow t:StyleSheet");
            if (styleGuids.Length > 0)
            {
                StyleSheet styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(
                    AssetDatabase.GUIDToAssetPath(styleGuids[0])
                );
                if (styleSheet != null)
                    root.styleSheets.Add(styleSheet);
            }
            else
            {
                Debug.LogWarning("PlayerDataViewerWindow.uss was not found; the split divider will render unstyled.");
            }

            Toolbar toolbar = new Toolbar();
            root.Add(toolbar);

            _rootMenu = new ToolbarMenu();
            _rootMenu.name = ViewerUI.RootMenuName;
            _rootMenu.style.flexShrink = 1;
            _rootMenu.style.overflow = Overflow.Hidden;
            toolbar.Add(_rootMenu);
            UpdateRootMenu();

            ToolbarButton refreshButton = new ToolbarButton(Rescan) { text = "Refresh" };
            refreshButton.name = ViewerUI.RefreshButtonName;
            toolbar.Add(refreshButton);

            List<string> sessionNames = ViewerDisplayNames.DisambiguatedShortNames(controller.SessionTypes);
            _sessionDropdown = new DropdownField(sessionNames, controller.SessionTypes.Count > 0 ? 0 : -1);
            _sessionDropdown.name = ViewerUI.SessionDropdownName;
            _sessionDropdown.style.minWidth = 120;
            _sessionDropdown.RegisterValueChangedCallback(_ => OnSessionChanged());
            toolbar.Add(_sessionDropdown);

            _searchField = new ToolbarSearchField();
            _searchField.name = ViewerUI.SearchFieldName;
            _searchField.style.flexGrow = 1;
            _searchField.RegisterValueChangedCallback(evt => OnSearchChanged(evt.newValue));
            toolbar.Add(_searchField);

            // TwoPaneSplitView は使わない。コードで組み立てたエディターウィンドウではサイズゼロの最初のレイアウトパスで固定ペインが幅 0 に潰れ、ドラッガーでサイズを変えられなくなったため
            VisualElement splitView = new VisualElement();
            splitView.name = ViewerUI.SplitViewName;
            splitView.style.flexGrow = 1;
            splitView.style.flexDirection = FlexDirection.Row;
            root.Add(splitView);

            _treeView = new TreeView
            {
                fixedItemHeight = 18,
                selectionType = SelectionType.Single,
                autoExpand = true,
            };
            _treeView.name = ViewerUI.TreeViewName;
            // width ではなく flexBasis を使う。TreeView 自身のスタイルシートが flex の主軸ではインラインの width より優先されてしまうため
            _treeView.style.flexBasis = 260;
            _treeView.style.flexGrow = 0;
            _treeView.style.flexShrink = 0;
            _treeView.style.minWidth = 120;
            _treeView.makeItem = static () =>
            {
                VisualElement row = new VisualElement();
                row.AddToClassList("savedata-viewer__tree-row");

                VisualElement icon = new VisualElement { name = "tree-icon" };
                icon.AddToClassList("savedata-viewer__tree-icon");
                row.Add(icon);

                Label label = new Label { name = "tree-label" };
                label.AddToClassList("savedata-viewer__tree-label");
                row.Add(label);

                VisualElement dot = new VisualElement { name = "tree-dot" };
                dot.AddToClassList("savedata-viewer__tree-dot");
                row.Add(dot);

                row.AddManipulator(new ContextualMenuManipulator(PopulateTreeContextMenu));
                return row;
            };
            _treeView.bindItem = (element, index) =>
            {
                SaveTreeNode node = _treeView.GetItemDataForIndex<SaveTreeNode>(index);
                element.userData = node;
                element.Q<Label>("tree-label").text = node.DisplayName;
                BindTreeIcon(element.Q<VisualElement>("tree-icon"), node.Kind);
                BindTreeDot(element.Q<VisualElement>("tree-dot"), node);
            };
            _treeView.selectionChanged += OnTreeSelectionChanged;
            splitView.Add(_treeView);

            splitView.Add(BuildSplitDivider(splitView));

            VisualElement detailPane = new VisualElement();
            detailPane.name = ViewerUI.DetailPaneName;
            detailPane.style.flexGrow = 1;
            detailPane.style.minWidth = 160;
            splitView.Add(detailPane);

            _detailContent = new VisualElement();
            _detailContent.name = ViewerUI.DetailContentName;
            _detailContent.AddToClassList("savedata-viewer__detail");
            _detailContent.style.flexGrow = 1;
            _detailContent.style.display = DisplayStyle.None;
            detailPane.Add(_detailContent);

            VisualElement headerRow = new VisualElement();
            headerRow.AddToClassList("savedata-viewer__detail-headerrow");
            _detailHeader = new Label();
            _detailHeader.name = ViewerUI.DetailHeaderName;
            _detailHeader.AddToClassList("savedata-viewer__detail-header");
            headerRow.Add(_detailHeader);

            _detailStateLabel = new Label();
            _detailStateLabel.name = ViewerUI.DetailStateLabelName;
            _detailStateLabel.AddToClassList("savedata-viewer__status-badge");
            headerRow.Add(_detailStateLabel);
            _detailContent.Add(headerRow);

            _detailPathLabel = new Label();
            _detailPathLabel.name = ViewerUI.DetailPathLabelName;
            _detailPathLabel.AddToClassList("savedata-viewer__path");
            _detailPathLabel.style.overflow = Overflow.Hidden;
            _detailContent.Add(_detailPathLabel);

            Toolbar viewModeBar = new Toolbar();
            _fieldsToggle = new ToolbarToggle { text = ViewerDisplayNames.FieldsTabLabel };
            _fieldsToggle.name = ViewerUI.FieldsToggleName;
            _fieldsToggle.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue)
                    SetViewMode(json: false, persist: true);
                else
                    SyncViewToggles();
            });
            viewModeBar.Add(_fieldsToggle);
            _jsonToggle = new ToolbarToggle { text = ViewerDisplayNames.JsonTabLabel };
            _jsonToggle.name = ViewerUI.JsonToggleName;
            _jsonToggle.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue)
                    SetViewMode(json: true, persist: true);
                else
                    SyncViewToggles();
            });
            viewModeBar.Add(_jsonToggle);

            VisualElement viewModeSpacer = new VisualElement();
            viewModeSpacer.style.flexGrow = 1;
            viewModeBar.Add(viewModeSpacer);
            _applyButton = new Button(OnApply) { text = ViewerDisplayNames.ApplyLabel };
            _applyButton.name = ViewerUI.ApplyButtonName;
            _applyButton.SetEnabled(false);
            viewModeBar.Add(_applyButton);
            _revertButton = new Button(OnRevert) { text = ViewerDisplayNames.RevertLabel };
            _revertButton.name = ViewerUI.RevertButtonName;
            _revertButton.SetEnabled(false);
            viewModeBar.Add(_revertButton);
            _detailContent.Add(viewModeBar);

            _conflictSection = new VisualElement { name = ViewerUI.ConflictSectionName };
            _conflictSection.style.display = DisplayStyle.None;
            _conflictSummaryLabel = new Label { name = ViewerUI.ConflictSummaryName, enableRichText = false };
            _conflictSection.Add(_conflictSummaryLabel);
            _conflictEntriesContainer = new ScrollView { name = ViewerUI.ConflictEntriesName };
            _conflictSection.Add(_conflictEntriesContainer);
            _conflictSection.Add(
                new Button(OnRevert)
                {
                    name = ViewerUI.ConflictReloadButtonName,
                    text = "Reload latest (discard draft)",
                }
            );
            _detailContent.Add(_conflictSection);

            _fieldsScroll = new ScrollView();
            _fieldsScroll.AddToClassList("savedata-viewer__edit-surface");
            _fieldsScroll.style.flexGrow = 1;
            _fieldsSection = new VisualElement();
            _fieldsSection.name = ViewerUI.FieldsSectionName;
            _fieldsScroll.Add(_fieldsSection);
            _detailContent.Add(_fieldsScroll);

            _jsonScroll = new ScrollView();
            _jsonScroll.AddToClassList("savedata-viewer__edit-surface");
            _jsonScroll.style.flexGrow = 1;
            _jsonField = new TextField { multiline = true, isReadOnly = true };
            _jsonField.name = ViewerUI.JsonTextFieldName;
            _jsonField.RegisterValueChangedCallback(_ => UpdateApplyState());
            _jsonScroll.Add(_jsonField);
            _detailContent.Add(_jsonScroll);

            _errorBox = new HelpBox(string.Empty, HelpBoxMessageType.Error);
            _errorBox.name = ViewerUI.ErrorBoxName;
            _errorBox.style.display = DisplayStyle.None;
            detailPane.Add(_errorBox);

            _emptyState = new VisualElement();
            _emptyState.name = ViewerUI.EmptyStateName;
            _emptyState.AddToClassList("savedata-viewer__empty");
            Label emptyTitle = new Label(ViewerDisplayNames.NoDocumentSelectedTitle);
            emptyTitle.AddToClassList("savedata-viewer__empty-title");
            _emptyState.Add(emptyTitle);
            Label emptyHint = new Label(ViewerDisplayNames.NoDocumentSelectedHint);
            emptyHint.AddToClassList("savedata-viewer__empty-hint");
            _emptyState.Add(emptyHint);
            detailPane.Add(_emptyState);

            _registryChangedHandler = OnRegistryChanged;
            LiveSessionRegistry.Changed += _registryChangedHandler;
            _playModeChangedHandler = OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += _playModeChangedHandler;

            if (controller.SessionTypes.Count > 0)
                controller.SelectSession(controller.SessionTypes[0]);
            Rescan();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            LiveSessionRegistry.Changed -= _registryChangedHandler;
            EditorApplication.playModeStateChanged -= _playModeChangedHandler;
            EditorApplication.delayCall -= _flushLiveRefreshDelayCall;
            DisposeLiveViews();
        }

        private void OnRegistryChanged()
        {
            if (_disposed)
                return;

            // Live 登録通知が別スレッドから届いた場合は UI を直接触らず Editor メインスレッドへ集約する。
            if (Environment.CurrentManagedThreadId != _mainThreadId)
            {
                if (Interlocked.Exchange(ref _liveRefreshQueued, 1) == 0)
                {
                    if (_mainSyncContext is not null)
                        _mainSyncContext.Post(_flushLiveRefreshCallback, null);
                    else
                        EditorApplication.delayCall += _flushLiveRefreshDelayCall;
                }

                return;
            }

            RefreshLiveSessionsOnly();
        }

        private void FlushQueuedLiveRefreshOnMainThread()
        {
            Interlocked.Exchange(ref _liveRefreshQueued, 0);
            if (_disposed)
                return;

            RefreshLiveSessionsOnly();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode || change == PlayModeStateChange.EnteredEditMode)
                Rescan();
        }

        private VisualElement BuildSplitDivider(VisualElement splitContainer)
        {
            VisualElement divider = new VisualElement();
            divider.AddToClassList("savedata-viewer__split-divider");
            VisualElement line = new VisualElement();
            line.AddToClassList("savedata-viewer__split-divider-line");
            divider.Add(line);
            float dragStartX = 0f;
            float dragStartWidth = 0f;
            divider.RegisterCallback<PointerDownEvent>(evt =>
            {
                divider.CapturePointer(evt.pointerId);
                dragStartX = evt.position.x;
                dragStartWidth = _treeView.resolvedStyle.width;
                evt.StopPropagation();
            });
            divider.RegisterCallback<PointerMoveEvent>(evt =>
            {
                if (!divider.HasPointerCapture(evt.pointerId))
                    return;
                float max = Mathf.Max(120f, splitContainer.resolvedStyle.width - 165f);
                _treeView.style.flexBasis = Mathf.Clamp(dragStartWidth + evt.position.x - dragStartX, 120f, max);
            });
            divider.RegisterCallback<PointerUpEvent>(evt => divider.ReleasePointer(evt.pointerId));
            return divider;
        }

        private void OnChooseFolder()
        {
            string picked = EditorUtility.OpenFolderPanel("Select save data folder", _rootPath, string.Empty);
            if (string.IsNullOrEmpty(picked))
                return;
            SetRoot(picked, persist: true);
        }

        private void SetRoot(string rootPath, bool persist)
        {
            _rootPath = rootPath;
            UpdateRootMenu();
            if (persist)
                EditorPrefs.SetString(ViewerUI.RootPathPrefsKey, rootPath);
            Rescan();
        }

        private void UpdateRootMenu()
        {
            bool isDefault = string.Equals(
                NormalizePathForComparison(_rootPath),
                NormalizePathForComparison(Application.persistentDataPath),
                StringComparison.Ordinal
            );

            _rootMenu.text = isDefault ? ViewerDisplayNames.DefaultRootLabel : _rootPath;
            _rootMenu.tooltip = _rootPath;

            _rootMenu.menu.MenuItems().Clear();
            _rootMenu.menu.AppendAction(
                ViewerDisplayNames.DefaultRootLabel,
                _ => SetRoot(Application.persistentDataPath, persist: true),
                isDefault ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal
            );
            if (!isDefault)
            {
                // 有効なカスタムパスはバックスラッシュで表示する。DropdownMenu が項目名の中の '/' をサブメニューの区切りとして扱うため
                _rootMenu.menu.AppendAction(_rootPath.Replace('/', '\\'), _ => { }, DropdownMenuAction.Status.Checked);
            }

            _rootMenu.menu.AppendAction(
                ViewerDisplayNames.ChooseFolderLabel,
                _ => OnChooseFolder(),
                DropdownMenuAction.Status.Normal
            );
        }

        private static string NormalizePathForComparison(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;

            try
            {
                return Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');
            }
            catch (ArgumentException)
            {
                return path.Replace('\\', '/').TrimEnd('/');
            }
        }

        private void OnSessionChanged()
        {
            int index = _sessionDropdown.index;
            if (index < 0 || index >= _controller.SessionTypes.Count)
                return;

            _controller.SelectSession(_controller.SessionTypes[index]);
            Rescan();
        }

        private void RefreshLiveSessionsOnly()
        {
            SaveTreeNode? previous = _selectedNode;
            bool hadUnappliedEdits = HasUnappliedEdits();

            // Live 登録の変化だけで無関係なオフライン領域を同期再走査しない。
            _treeRoots = SaveTreeModel.Build(_rootPath, _cachedLoadedSaves, CollectLiveSessions());
            RebuildTree();

            if (previous is null)
                return;

            if (previous.Kind == SaveTreeNodeKind.Document)
            {
                if (!_isOrphaned && TryFindSameDocument(_visibleItems, previous, out SaveTreeNode visibleDiskMatch))
                {
                    _treeView.SetSelectionByIdWithoutNotify(new[] { visibleDiskMatch.Id });
                }

                return;
            }

            ReconcileSelectionAfterTreeRebuild(previous, hadUnappliedEdits);
        }

        private void Rescan()
        {
            SaveTreeNode? previous = _selectedNode;
            bool hadUnappliedEdits = HasUnappliedEdits();

            // 未適用編集がある間は CurrentSave と読込世代を破棄せず保持する。
            if (hadUnappliedEdits && previous is not null && previous.Kind == SaveTreeNodeKind.Document)
                _controller.ScanRootOnly(_rootPath);
            else
                _controller.Scan(_rootPath);
            IReadOnlyList<SaveLoadResult> detailedLoads = _controller.LoadScannedSavesDetailed();
            List<LoadedSave> loadedSaves = new List<LoadedSave>(detailedLoads.Count);
            Dictionary<string, string> failedErrors = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (SaveLoadResult item in detailedLoads)
            {
                if (item.Status == SaveLoadStatus.Loaded && item.Save is not null)
                    loadedSaves.Add(item.Save);
                else if (item.Status == SaveLoadStatus.Failed)
                    failedErrors[NormalizePathForComparison(item.Location.Directory)] = item.Error
                        ?? "Failed to read save data.";
            }

            _cachedLoadedSaves = loadedSaves;
            _cachedFailedSaveErrors = failedErrors;

            _treeRoots = SaveTreeModel.Build(_rootPath, _cachedLoadedSaves, CollectLiveSessions());
            RebuildTree();

            if (previous is null)
            {
                ClearDetail();
                return;
            }

            ReconcileSelectionAfterTreeRebuild(previous, hadUnappliedEdits);
        }

        private void ReconcileSelectionAfterTreeRebuild(SaveTreeNode previous, bool hadUnappliedEdits)
        {
            // 一度孤立した下書きは同名・同パスの再出現だけで自動的に復帰させず、明示破棄まで読み取り専用を保つ。
            if (_isOrphaned)
            {
                _treeView.ClearSelection();
                UpdateApplyState();
                return;
            }

            if (TryFindBoundMatchInRoots(_treeRoots, previous, _draftIdentity, out SaveTreeNode match))
            {
                _selectedNode = match;

                if (match.Kind == SaveTreeNodeKind.Document && match.Location is not null)
                {
                    // 未適用編集がある間は読込世代を自動で差し替えない。
                    if (!hadUnappliedEdits)
                        _controller.SelectSave(match.Location);
                }

                if (TryFindSameDocument(_visibleItems, match, out SaveTreeNode visibleMatch))
                    _treeView.SetSelectionByIdWithoutNotify(new[] { visibleMatch.Id });

                if (!hadUnappliedEdits)
                {
                    PopulateDetail();
                    return;
                }

                if (_hasReadFailure)
                {
                    _hasReadFailure = false;
                    _readFailureReason = null;
                    _jsonField.isReadOnly = !_editable;
                    _fieldsSection.SetEnabled(_editable);
                    RestoreCurrentStatusBadge();
                    if (_activeConflict is null)
                        HideError();
                }

                if (match.Kind == SaveTreeNodeKind.LiveDocument && match.PropertyName is not null)
                    _detailHeader.text = $"{match.PropertyName} ({match.SessionName})";

                UpdateApplyState();
                return;
            }

            if (hadUnappliedEdits)
            {
                if (
                    previous.Kind == SaveTreeNodeKind.Document
                    && previous.Location is not null
                    && _draftIdentity is not null
                    && _draftIdentity.SchemaType == _controller.Schema?.SessionType
                    && _cachedFailedSaveErrors.TryGetValue(
                        NormalizePathForComparison(previous.Location.Directory),
                        out string? readError
                    )
                )
                {
                    MarkReadFailure(readError);
                    return;
                }

                string orphanMessage =
                    previous.Kind == SaveTreeNodeKind.Document
                    && _draftIdentity is not null
                    && _draftIdentity.SchemaType != _controller.Schema?.SessionType
                        ? "The selected save type changed. Unapplied edits are kept read-only; revert to discard."
                        : "The source document no longer exists. Unapplied edits are kept read-only; revert to discard.";
                MarkOrphanedDraft(orphanMessage);
                return;
            }

            ClearDetail();
        }

        private void MarkOrphanedDraft(string? reason = null)
        {
            _isOrphaned = true;
            _hasReadFailure = false;
            _readFailureReason = null;
            _orphanReason = reason
                ?? "The source document no longer exists. Unapplied edits are kept read-only; revert to discard.";
            _detailContent.style.display = DisplayStyle.Flex;
            _emptyState.style.display = DisplayStyle.None;
            _jsonField.isReadOnly = true;
            _fieldsSection.SetEnabled(false);
            _treeView.ClearSelection();
            SetOrphanStatusBadge(_orphanReason);
            UpdateApplyState();
            ShowError(_orphanReason, HelpBoxMessageType.Error);
        }

        private void MarkReadFailure(string readError)
        {
            _hasReadFailure = true;
            _readFailureReason =
                $"Failed to read save data ({readError}). Your unapplied edits are preserved; use Refresh to retry.";
            _detailContent.style.display = DisplayStyle.Flex;
            _emptyState.style.display = DisplayStyle.None;
            SetReadFailureStatusBadge(_readFailureReason);
            UpdateApplyState();
            ShowError(_readFailureReason, HelpBoxMessageType.Warning);
        }

        private bool TryFindBoundMatchInRoots(
            IEnumerable<SaveTreeNode> nodes,
            SaveTreeNode previous,
            DraftIdentity? identity,
            out SaveTreeNode match
        )
        {
            foreach (SaveTreeNode node in nodes)
            {
                if (node.Kind == previous.Kind && node.IsSelectableForDetail && IsBoundMatch(node, previous, identity))
                {
                    match = node;
                    return true;
                }

                if (TryFindBoundMatchInRoots(node.Children, previous, identity, out match))
                    return true;
            }

            match = null!;
            return false;
        }

        private bool IsBoundMatch(SaveTreeNode candidate, SaveTreeNode previous, DraftIdentity? identity)
        {
            if (identity is null)
                return IsSameDocument(candidate, previous);

            if (candidate.Kind != identity.Kind)
                return false;

            if (candidate.Kind == SaveTreeNodeKind.Document)
            {
                if (candidate.Location is null || identity.NormalizedDirectory is null)
                    return false;

                if (_controller.Schema?.SessionType != identity.SchemaType)
                    return false;

                return string.Equals(
                        NormalizePathForComparison(candidate.Location.Directory),
                        identity.NormalizedDirectory,
                        StringComparison.Ordinal
                    )
                    && candidate.Location.Slot == identity.Slot
                    && string.Equals(candidate.StorageKey, identity.StorageKey, StringComparison.Ordinal);
            }

            if (
                !candidate.RegistrationId.HasValue
                || !identity.RegistrationId.HasValue
                || candidate.RegistrationId.Value != identity.RegistrationId.Value
            )
            {
                return false;
            }

            if (!string.Equals(candidate.PropertyName, identity.PropertyName, StringComparison.Ordinal))
                return false;

            if (
                identity.LiveSession is not null
                && (
                    !_liveViews.TryGetValue(candidate.RegistrationId.Value, out LiveSessionView view)
                    || !ReferenceEquals(view.Session, identity.LiveSession)
                )
            )
            {
                return false;
            }

            return true;
        }

        private static bool TryFindSameDocument(
            IEnumerable<TreeViewItemData<SaveTreeNode>> items,
            SaveTreeNode previous,
            out SaveTreeNode match
        )
        {
            foreach (TreeViewItemData<SaveTreeNode> item in items)
            {
                SaveTreeNode node = item.data;
                if (node.Kind == previous.Kind && node.IsSelectableForDetail && IsSameDocument(node, previous))
                {
                    match = node;
                    return true;
                }

                if (TryFindSameDocument(item.children, previous, out match))
                    return true;
            }

            match = null!;
            return false;
        }

        private static bool IsSameDocument(SaveTreeNode left, SaveTreeNode right)
        {
            if (left.Kind == SaveTreeNodeKind.Document)
                return left.Location is not null
                    && right.Location is not null
                    && string.Equals(
                        NormalizePathForComparison(left.Location.Directory),
                        NormalizePathForComparison(right.Location.Directory),
                        StringComparison.Ordinal
                    )
                    && string.Equals(left.StorageKey, right.StorageKey, StringComparison.Ordinal);

            if (left.RegistrationId.HasValue && right.RegistrationId.HasValue)
                return left.RegistrationId.Value == right.RegistrationId.Value
                    && string.Equals(left.PropertyName, right.PropertyName, StringComparison.Ordinal);

            return string.Equals(left.SessionName, right.SessionName, StringComparison.Ordinal)
                && string.Equals(left.StorageKey, right.StorageKey, StringComparison.Ordinal)
                && string.Equals(left.PropertyName, right.PropertyName, StringComparison.Ordinal);
        }

        private IReadOnlyList<SaveTreeLiveSession> CollectLiveSessions()
        {
            IReadOnlyList<LiveSessionEntry> entries = LiveSessionRegistry.Entries;
            if (entries.Count == 0)
            {
                DisposeLiveViews();
                return Array.Empty<SaveTreeLiveSession>();
            }

            HashSet<long> activeIds = new HashSet<long>();
            foreach (LiveSessionEntry entry in entries)
                activeIds.Add(entry.Id);

            List<long>? removedIds = null;
            foreach (KeyValuePair<long, LiveSessionView> pair in _liveViews)
            {
                if (!activeIds.Contains(pair.Key))
                {
                    removedIds ??= new List<long>();
                    removedIds.Add(pair.Key);
                }
            }

            if (removedIds is not null)
            {
                foreach (long id in removedIds)
                {
                    _liveViews[id].Dispose();
                    _liveViews.Remove(id);
                }
            }

            List<string> rawNames = new List<string>(entries.Count);
            foreach (LiveSessionEntry entry in entries)
                rawNames.Add(entry.Name);

            List<string> displayNames = ViewerDisplayNames.DisambiguatedNames(rawNames);
            List<SaveTreeLiveSession> sessions = new List<SaveTreeLiveSession>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                LiveSessionEntry entry = entries[i];
                if (!_liveViews.TryGetValue(entry.Id, out LiveSessionView view))
                {
                    view = new LiveSessionView(entry.Session, entry.Id);
                    _liveViews.Add(entry.Id, view);
                }

                sessions.Add(new SaveTreeLiveSession(entry.Id, displayNames[i], view.Documents));
            }

            return sessions;
        }

        private void DisposeLiveViews()
        {
            foreach (KeyValuePair<long, LiveSessionView> pair in _liveViews)
                pair.Value.Dispose();
            _liveViews.Clear();
        }

        private void OnSearchChanged(string filter)
        {
            _filter = filter ?? string.Empty;
            RebuildTree();
            if (
                !_isOrphaned
                && _selectedNode is not null
                && TryFindSameDocument(_visibleItems, _selectedNode, out SaveTreeNode match)
            )
            {
                _treeView.SetSelectionByIdWithoutNotify(new[] { match.Id });
            }
        }

        private void RebuildTree()
        {
            _visibleItems.Clear();
            foreach (SaveTreeNode node in _treeRoots)
            {
                if (TryBuildItem(node, out TreeViewItemData<SaveTreeNode> item))
                    _visibleItems.Add(item);
            }

            _treeView.SetRootItems(_visibleItems);
            _treeView.Rebuild();
        }

        private bool TryBuildItem(SaveTreeNode node, out TreeViewItemData<SaveTreeNode> item)
        {
            List<TreeViewItemData<SaveTreeNode>> children = new List<TreeViewItemData<SaveTreeNode>>();
            foreach (SaveTreeNode child in node.Children)
            {
                if (TryBuildItem(child, out TreeViewItemData<SaveTreeNode> childItem))
                    children.Add(childItem);
            }

            bool keep;
            if (string.IsNullOrEmpty(_filter))
                keep = true;
            else if (node.IsSelectableForDetail)
                keep = node.DisplayName.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0;
            else
                keep = children.Count > 0;

            item = keep ? new TreeViewItemData<SaveTreeNode>(node.Id, node, children) : default;
            return keep;
        }

        private void OnTreeSelectionChanged(IEnumerable<object> selection)
        {
            SaveTreeNode? node = null;
            foreach (object item in selection)
            {
                node = item as SaveTreeNode;
                break;
            }

            if (node is null || !node.IsSelectableForDetail)
            {
                if (HasUnappliedEdits())
                {
                    ResyncTreeSelectionToActiveDraft();
                    return;
                }

                ClearDetail();
                return;
            }

            if (_selectedNode is not null && node.Kind == _selectedNode.Kind && IsSameDocument(node, _selectedNode))
                return;

            ShowNode(node);
        }

        private void ShowNode(SaveTreeNode? node)
        {
            if (node is null || !node.IsSelectableForDetail)
            {
                if (HasUnappliedEdits())
                {
                    ResyncTreeSelectionToActiveDraft();
                    return;
                }

                ClearDetail();
                return;
            }

            if (_selectedNode is not null && node.Kind == _selectedNode.Kind && IsSameDocument(node, _selectedNode))
                return;

            // 別文書への選択変更でも未適用編集や孤立下書きを無言破棄せず保持する。
            if (HasUnappliedEdits())
            {
                ResyncTreeSelectionToActiveDraft();
                string message = _isOrphaned
                    ? "An orphaned draft is open. Revert to discard before switching documents."
                    : "You have unapplied edits. Apply or Revert before switching to another document.";
                ShowError(message, HelpBoxMessageType.Warning);
                return;
            }

            ClearDetail();
            if (node.Kind == SaveTreeNodeKind.Document && node.Location is not null && node.StorageKey is not null)
            {
                _controller.SelectSave(node.Location);
                _selectedNode = node;
                PopulateDetail();
            }
            else if (
                node.Kind == SaveTreeNodeKind.LiveDocument
                && node.RegistrationId.HasValue
                && node.PropertyName is not null
            )
            {
                _selectedNode = node;
                PopulateDetail();
            }
        }

        private void ResyncTreeSelectionToActiveDraft()
        {
            if (_isOrphaned || _selectedNode is null)
            {
                _treeView.ClearSelection();
                return;
            }

            if (TryFindSameDocument(_visibleItems, _selectedNode, out SaveTreeNode visibleMatch))
                _treeView.SetSelectionByIdWithoutNotify(new[] { visibleMatch.Id });
            else
                _treeView.ClearSelection();
        }

        private void PopulateDetail()
        {
            if (_selectedNode!.Kind == SaveTreeNodeKind.LiveDocument)
                PopulateLiveDetail();
            else
                PopulateDiskDetail();
        }

        private void PopulateDiskDetail()
        {
            SaveTreeNode node = _selectedNode!;
            ClearFieldsSurface();
            ClearConflictState();
            HideError();

            DocumentView? view = _controller.GetDocumentView(node.StorageKey!);
            if (view is null)
            {
                string error = _controller.LoadError
                    ?? $"Document '{node.StorageKey}' no longer exists. Refresh the tree.";
                ClearDetail();
                ShowError(error, HelpBoxMessageType.Error);
                return;
            }

            DocumentEntry entry = view.Entry;
            ShowDetailContent();
            _detailHeader.text = ViewerDisplayNames.DocumentDisplayName(
                entry.StorageKey,
                entry.Descriptor?.PropertyName,
                entry.Descriptor?.DocumentType.Name
            );
            string stateReason = ViewerDisplayNames.StateDescription(entry.State);
            if (string.IsNullOrEmpty(stateReason))
                stateReason = entry.StateReason ?? string.Empty;
            SetStatusBadge(entry.State, stateReason);
            _detailPathLabel.text = node.Location!.Directory;

            _editable = view.CanEdit;
            _isCollection = entry.Descriptor?.IsCollection == true;
            _payloadType = entry.Descriptor?.PayloadType;
            _entityType = entry.Descriptor?.DocumentType;
            _keyType = entry.Descriptor?.KeyType;
            _draftIdentity = new DraftIdentity(
                SaveTreeNodeKind.Document,
                NormalizePathForComparison(node.Location.Directory),
                node.Location.Slot,
                _controller.Schema?.SessionType,
                entry.StorageKey,
                _payloadType,
                _controller.CurrentSave?.Stamp,
                registrationId: null,
                liveSession: null,
                propertyName: null
            );

            PresentDocument(view.Json, view.JsonError, FieldsBlockReason(entry, view, stateReason));
        }

        private void PopulateLiveDetail()
        {
            SaveTreeNode node = _selectedNode!;
            ClearFieldsSurface();
            ClearConflictState();
            HideError();

            if (
                !node.RegistrationId.HasValue
                || !_liveViews.TryGetValue(node.RegistrationId.Value, out LiveSessionView view)
            )
            {
                ClearDetail();
                ShowError($"Live session '{node.SessionName}' is gone. Refresh the tree.", HelpBoxMessageType.Error);
                return;
            }

            LiveDocumentDescriptor? descriptor = null;
            foreach (LiveDocumentDescriptor candidate in view.Documents)
            {
                if (string.Equals(candidate.PropertyName, node.PropertyName, StringComparison.Ordinal))
                {
                    descriptor = candidate;
                    break;
                }
            }

            if (descriptor is null)
            {
                ClearDetail();
                ShowError($"Live document '{node.PropertyName}' is gone. Refresh the tree.", HelpBoxMessageType.Error);
                return;
            }

            string? json = null;
            string? jsonError = null;
            long capturedVersion = 0;
            try
            {
                json = view.GetJsonWithVersion(descriptor.PropertyName, out capturedVersion);
            }
            catch (Exception ex)
            {
                jsonError = ex.Message;
            }

            string? editBlockReason = null;
            bool editable = json is not null && view.CanEdit(descriptor.PropertyName, out editBlockReason);

            ShowDetailContent();
            _capturedLiveVersion = capturedVersion;
            _detailHeader.text = $"{descriptor.PropertyName} ({node.SessionName})";
            SetStatusBadge(
                editable ? DocumentState.Editable : DocumentState.ReadOnlyRoundTrip,
                editBlockReason ?? jsonError ?? string.Empty
            );
            _detailPathLabel.text = SaveTreeModel.PlayingNowLabel;

            _editable = editable;
            _isCollection = descriptor.IsCollection;
            _payloadType = descriptor.IsCollection
                ? typeof(Dictionary<,>).MakeGenericType(descriptor.KeyType!, descriptor.EntityType)
                : descriptor.EntityType;
            _entityType = descriptor.EntityType;
            _keyType = descriptor.KeyType;
            _draftIdentity = new DraftIdentity(
                SaveTreeNodeKind.LiveDocument,
                normalizedDirectory: null,
                slot: null,
                schemaType: null,
                storageKey: null,
                _payloadType,
                loadedStamp: null,
                node.RegistrationId.Value,
                view.Session,
                descriptor.PropertyName
            );

            string? fieldsBlockReason = null;
            if (json is null)
                fieldsBlockReason = jsonError ?? "The current value cannot be shown.";
            else if (!editable)
                fieldsBlockReason = editBlockReason ?? "This value can't be edited safely in the viewer.";

            PresentDocument(json, jsonError, fieldsBlockReason);
        }

        private void PresentDocument(string? json, string? jsonError, string? fieldsBlockReason)
        {
            _originalJson = json;
            _jsonField.SetValueWithoutNotify(json ?? string.Empty);
            _jsonField.isReadOnly = !_editable;

            bool fieldsAvailable = fieldsBlockReason is null;
            _fieldsToggle.SetEnabled(fieldsAvailable);
            _fieldsToggle.tooltip = fieldsBlockReason ?? string.Empty;

            _jsonViewActive = _preferredJsonView || !fieldsAvailable;
            if (!_jsonViewActive && !TryBuildFieldsSurface(json ?? string.Empty, validateStrictly: false))
                _jsonViewActive = true;

            SyncViewToggles();
            UpdateEditSurfaceVisibility();
            UpdateApplyState();

            if (jsonError is not null)
                ShowError($"Could not show values: {jsonError}", HelpBoxMessageType.Error);
        }

        private static string? FieldsBlockReason(DocumentEntry entry, DocumentView view, string stateReason)
        {
            if (entry.Descriptor is null)
                return string.IsNullOrEmpty(stateReason) ? "Not part of the selected save type." : stateReason;
            if (view.Json is null)
                return view.JsonError
                    ?? (string.IsNullOrEmpty(stateReason) ? "The stored values cannot be shown." : stateReason);
            if (entry.State == DocumentState.ReadOnlyRoundTrip)
                return string.IsNullOrEmpty(stateReason) ? entry.StateReason ?? "View only" : stateReason;
            return null;
        }

        private void SetViewMode(bool json, bool persist)
        {
            if (_selectedNode is null)
            {
                CommitPreferredViewMode(json, persist);
                SyncViewToggles();
                return;
            }

            if (json == _jsonViewActive)
            {
                CommitPreferredViewMode(json, persist);
                SyncViewToggles();
                return;
            }

            if (!json && !_fieldsToggle.enabledSelf)
            {
                SyncViewToggles();
                return;
            }

            if (json)
            {
                if (_fields is not null)
                {
                    if (!_fields.TryToJson(out string converted, out string? convertError))
                    {
                        ShowError(
                            convertError ?? "Fix the highlighted fields before switching to JSON.",
                            HelpBoxMessageType.Error
                        );
                        SyncViewToggles();
                        UpdateApplyState();
                        return;
                    }

                    _jsonField.SetValueWithoutNotify(converted);
                }

                ClearFieldsSurface();
                ClearTransientErrorPreservingPersistentState();
                _jsonViewActive = true;
            }
            else
            {
                if (!TryBuildFieldsSurface(_jsonField.value, validateStrictly: true))
                {
                    SyncViewToggles();
                    UpdateApplyState();
                    return;
                }

                _jsonViewActive = false;
            }

            // 表示変換と画面切替が成功した後にだけ希望モードと永続設定を確定する。
            CommitPreferredViewMode(json, persist);
            SyncViewToggles();
            UpdateEditSurfaceVisibility();
            UpdateApplyState();
        }

        private void CommitPreferredViewMode(bool json, bool persist)
        {
            _preferredJsonView = json;
            if (persist)
                EditorPrefs.SetBool(ViewerUI.JsonViewPrefsKey, json);
        }

        private bool TryBuildFieldsSurface(string json, bool validateStrictly)
        {
            Type? surfaceType = _isCollection ? _entityType : _payloadType;
            if (surfaceType is null)
                return false;

            if (validateStrictly && _payloadType is not null)
            {
                try
                {
                    _ = MemoryPackJsonConverter.ObjectFromJson(json, _payloadType);
                }
                catch (Exception ex)
                {
                    ShowError($"JSON error: {ex.Message}", HelpBoxMessageType.Error);
                    return false;
                }
            }

            IFieldsEditor built;
            try
            {
                built = _isCollection
                    ? new CollectionFieldsEditor(json, surfaceType, _keyType)
                    : (IFieldsEditor)new FieldEditorView(FieldEditorModel.Create(json, surfaceType));
            }
            catch (Exception ex)
            {
                ShowError($"JSON error: {ex.Message}", HelpBoxMessageType.Error);
                return false;
            }

            if (validateStrictly && built.HasInvalid)
            {
                ShowError(
                    "JSON contains invalid field values or duplicate keys; fix them before switching to Fields.",
                    HelpBoxMessageType.Error
                );
                return false;
            }

            ClearFieldsSurface();
            _fields = built;
            ClearTransientErrorPreservingPersistentState();
            _fields.Changed += UpdateApplyState;
            _fieldsSection.Add(_fields.Root);
            _fieldsSection.SetEnabled(_editable && !_isOrphaned);
            return true;
        }

        private void OnApply()
        {
            SaveTreeNode? node = _selectedNode;
            if (node is null)
                return;

            if (_isOrphaned)
            {
                ShowError("Cannot apply an orphaned draft. Revert to discard.", HelpBoxMessageType.Error);
                return;
            }

            if (_hasReadFailure)
            {
                ShowError(
                    _readFailureReason ?? "Save data could not be read. Use Refresh to retry before applying.",
                    HelpBoxMessageType.Warning
                );
                return;
            }

            string payload;
            if (!_jsonViewActive && _fields is not null)
            {
                if (!_fields.TryToJson(out payload, out string? convertError))
                {
                    ShowError(convertError ?? "Fix the highlighted fields before applying.", HelpBoxMessageType.Error);
                    return;
                }
            }
            else
            {
                payload = _jsonField.value;
            }

            if (_payloadType is not null)
            {
                try
                {
                    _ = MemoryPackJsonConverter.ObjectFromJson(payload, _payloadType);
                }
                catch (Exception ex)
                {
                    ShowError($"JSON error: {ex.Message}", HelpBoxMessageType.Error);
                    return;
                }
            }

            if (node.Kind == SaveTreeNodeKind.LiveDocument)
            {
                ApplyLiveDraft(node, payload);
                return;
            }

            ApplyOfflineDraft(node, payload);
        }

        private void ApplyLiveDraft(SaveTreeNode node, string payload)
        {
            if (
                !node.RegistrationId.HasValue
                || !_liveViews.TryGetValue(node.RegistrationId.Value, out LiveSessionView view)
                || (_draftIdentity is not null && !ReferenceEquals(view.Session, _draftIdentity.LiveSession))
            )
            {
                MarkOrphanedDraft(
                    "Live session registration is no longer active. Unapplied edits are kept read-only; revert to discard."
                );
                return;
            }

            LiveApplyResult result = view.ApplyJsonDetailed(node.PropertyName!, _capturedLiveVersion, payload);
            switch (result.Status)
            {
                case LiveApplyStatus.Applied:
                    ClearConflictState();
                    HideError();
                    PopulateDetail();
                    return;

                case LiveApplyStatus.AppliedWithNotificationError:
                    // 反映自体は確定済みのため最新内容と版を再表示し、通知障害だけを明確に区別して伝える。
                    ClearConflictState();
                    PopulateDetail();
                    ShowError(
                        result.Error
                            ?? "Changes were applied to the live session, but a notification subscriber threw an error.",
                        HelpBoxMessageType.Warning
                    );
                    return;

                case LiveApplyStatus.VersionConflict:
                    ShowConflict(
                        DocumentConflictInfo.Build(
                            isLive: true,
                            documentLabel: $"{node.PropertyName} ({node.SessionName})",
                            expectedVersion: _capturedLiveVersion,
                            currentVersion: result.CurrentVersion,
                            baseJson: _originalJson,
                            currentJson: result.CurrentJson,
                            draftJson: payload,
                            message: result.Error
                                ?? "Document was modified concurrently. Review the differences or reload the latest value."
                        )
                    );
                    return;

                case LiveApplyStatus.RegistrationExpired:
                    MarkOrphanedDraft(result.Error);
                    return;

                default:
                    ShowError(result.Error ?? "Apply failed.", HelpBoxMessageType.Error);
                    return;
            }
        }

        private void ApplyOfflineDraft(SaveTreeNode node, string payload)
        {
            if (node.StorageKey is null)
                return;

            if (
                _draftIdentity is not null
                && (
                    _controller.Schema?.SessionType != _draftIdentity.SchemaType
                    || _controller.CurrentSave is null
                    || !string.Equals(
                        NormalizePathForComparison(_controller.CurrentSave.Location.Directory),
                        _draftIdentity.NormalizedDirectory,
                        StringComparison.Ordinal
                    )
                )
            )
            {
                MarkOrphanedDraft(
                    "The active save type or target save changed. Unapplied edits are kept read-only; revert to discard."
                );
                return;
            }

            OfflineApplyResult result = _controller.ApplyJsonDetailed(node.StorageKey, payload);
            switch (result.Status)
            {
                case OfflineApplyStatus.Applied:
                    ClearConflictState();
                    HideError();
                    PopulateDetail();
                    return;

                case OfflineApplyStatus.GenerationConflict:
                    ShowConflict(
                        DocumentConflictInfo.Build(
                            isLive: false,
                            documentLabel: node.DisplayName,
                            expectedVersion: result.ExpectedGeneration ?? 0L,
                            currentVersion: result.ActualGeneration,
                            baseJson: _originalJson,
                            currentJson: result.CurrentJson,
                            draftJson: payload,
                            message: result.Error
                                ?? "Save data was updated externally. Review the differences or reload the latest value."
                        )
                    );
                    return;

                default:
                    ShowError(result.Error ?? "Apply failed.", HelpBoxMessageType.Error);
                    return;
            }
        }

        private void ShowConflict(DocumentConflictInfo conflict)
        {
            _activeConflict = conflict;
            _conflictEntriesContainer.Clear();

            _conflictEntriesContainer.scrollOffset = Vector2.zero;
            bool dark = EditorGUIUtility.isProSkin;
            Color accent = dark ? new Color32(255, 200, 104, 255) : new Color32(123, 70, 0, 255);
            Color danger = dark ? new Color32(255, 156, 149, 255) : new Color32(148, 32, 32, 255);
            Color divider = dark ? new Color(1, 1, 1, 0.13f) : new Color(0, 0, 0, 0.15f);
            _conflictSection.style.borderLeftColor = accent;
            _conflictSection.style.backgroundColor = new Color(accent.r, accent.g, accent.b, 0.06f);
            _conflictSummaryLabel.style.color = accent;
            string current = conflict.CurrentVersion?.ToString(CultureInfo.InvariantCulture) ?? "unknown";
            string unit = conflict.IsLive ? "version" : "generation";
            _conflictSummaryLabel.text = FormattableString.Invariant(
                $"Save conflict   /   {conflict.DocumentLabel}     ·     Draft based on {unit} {conflict.ExpectedVersion}     ·     Current {current}"
            );

            VisualElement header = AddConflictRow(divider);
            header.AddToClassList("savedata-viewer__conflict-heading");
            AddConflictCell(header, $"Item  ({conflict.Entries.Count})", accent)
                .AddToClassList("savedata-viewer__conflict-key");
            AddConflictCell(header, "Current", accent);
            AddConflictCell(header, "Draft", accent);
            foreach (ConflictDiffEntry entry in conflict.Entries)
            {
                VisualElement row = AddConflictRow(divider);
                VisualElement item = new VisualElement();
                item.AddToClassList("savedata-viewer__conflict-item");
                row.Add(item);
                AddConflictCell(item, entry.Path).AddToClassList("savedata-viewer__conflict-key");
                string kind = entry.Kind switch
                {
                    ConflictDiffKind.RemovedByDraft => "Deletion candidate",
                    ConflictDiffKind.AddedInDraft => "Added in draft",
                    ConflictDiffKind.ChangedExternally => "External change",
                    _ => "Modified",
                };
                AddConflictCell(item, kind, entry.IsDeletionCandidate ? danger : accent)
                    .AddToClassList("savedata-viewer__conflict-kind");
                AddConflictCell(row, FormatConflictValue(entry.CurrentValue, "Absent"));
                AddConflictCell(
                        row,
                        FormatConflictValue(entry.DraftValue, "Removed"),
                        entry.IsDeletionCandidate ? danger : null
                    )
                    .AddToClassList("savedata-viewer__conflict-draft");
            }

            _conflictSection.style.display = DisplayStyle.Flex;
            ShowError(conflict.Message, HelpBoxMessageType.Warning);
            UpdateApplyState();
        }

        private VisualElement AddConflictRow(Color divider)
        {
            VisualElement row = new VisualElement();
            row.AddToClassList("savedata-viewer__conflict-row");
            row.style.borderTopColor = divider;
            _conflictEntriesContainer.Add(row);
            return row;
        }

        private static Label AddConflictCell(VisualElement parent, string text, Color? color = null)
        {
            Label cell = new Label(text) { enableRichText = false, parseEscapeSequences = false };
            cell.AddToClassList("savedata-viewer__conflict-cell");
            if (color.HasValue)
                cell.style.color = color.Value;
            parent.Add(cell);
            return cell;
        }

        private static string FormatConflictValue(string? json, string missing)
        {
            if (json is null)
                return missing;

            // 一律の置換では文字列中のカンマまで変わり、実際には異なる値が同じに見える。
            StringBuilder? formatted = null;
            bool quoted = false;
            int start = 0;
            for (int i = 0; i < json.Length; i++)
            {
                if (quoted && json[i] == '\\')
                    i++;
                else if (json[i] == '"')
                    quoted = !quoted;
                else if (!quoted && json[i] == ',' && i + 1 < json.Length && !char.IsWhiteSpace(json[i + 1]))
                {
                    formatted ??= new StringBuilder(json.Length);
                    formatted.Append(json, start, i + 1 - start).Append(' ');
                    start = i + 1;
                }
            }

            return formatted is null ? json : formatted.Append(json, start, json.Length - start).ToString();
        }

        private void ClearConflictState()
        {
            _activeConflict = null;
            _conflictEntriesContainer.Clear();
            _conflictSummaryLabel.text = string.Empty;
            _conflictSection.style.display = DisplayStyle.None;
        }

        private void OnRevert()
        {
            if (_selectedNode is null)
                return;

            if (_isOrphaned)
            {
                ClearDetail();
                return;
            }

            ClearConflictState();
            _hasReadFailure = false;
            _readFailureReason = null;
            HideError();
            if (_selectedNode.Kind != SaveTreeNodeKind.LiveDocument)
                _controller.Reload();
            PopulateDetail();
        }

        private void UpdateApplyState()
        {
            bool editable = _selectedNode is not null && _editable && !_isOrphaned && !_hasReadFailure;
            bool dirty = editable && IsDirty();
            bool canApply = dirty;
            if (canApply && !_jsonViewActive && _fields is not null && _fields.HasInvalid)
                canApply = false;
            _applyButton.SetEnabled(canApply);
            _revertButton.SetEnabled(_isOrphaned || _hasReadFailure || _activeConflict is not null || dirty);
        }

        private bool HasUnappliedEdits() =>
            _selectedNode is not null && (_isOrphaned || _hasReadFailure || _activeConflict is not null || IsDirty());

        private bool IsDirty()
        {
            if (_originalJson is null)
                return false;

            if (!_jsonViewActive && _fields is not null)
            {
                if (_fields.HasInvalid)
                    return true;
                if (!_fields.TryToJson(out string fieldsJson, out _))
                    return true;
                return !AreCanonicalJsonEqual(fieldsJson, _originalJson);
            }

            return !AreCanonicalJsonEqual(_jsonField.value, _originalJson);
        }

        private static bool AreCanonicalJsonEqual(string candidateJson, string originalJson)
        {
            // 重複キーや余剰ルートを含む不正入力は正規化で同一視せず必ず dirty として保持する。
            if (!MemoryPackJsonConverter.TryCanonicalizeStrictJson(candidateJson, out string canonicalCandidate))
                return false;
            if (!MemoryPackJsonConverter.TryCanonicalizeStrictJson(originalJson, out string canonicalOriginal))
                return string.Equals(candidateJson, originalJson, StringComparison.Ordinal);

            return string.Equals(canonicalCandidate, canonicalOriginal, StringComparison.Ordinal);
        }

        private void UpdateEditSurfaceVisibility()
        {
            _fieldsScroll.style.display = _jsonViewActive ? DisplayStyle.None : DisplayStyle.Flex;
            _jsonScroll.style.display = _jsonViewActive ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void SyncViewToggles()
        {
            _fieldsToggle.SetValueWithoutNotify(!_jsonViewActive);
            _jsonToggle.SetValueWithoutNotify(_jsonViewActive);
        }

        private void ClearDetail()
        {
            _selectedNode = null;
            _draftIdentity = null;
            _capturedLiveVersion = 0;
            _isOrphaned = false;
            _orphanReason = null;
            _hasReadFailure = false;
            _readFailureReason = null;
            ClearConflictState();
            _originalJson = null;
            _payloadType = null;
            _entityType = null;
            _keyType = null;
            _isCollection = false;
            _editable = false;
            _jsonViewActive = _preferredJsonView;
            _detailContent.style.display = DisplayStyle.None;
            ClearCardAccent();
            _emptyState.style.display = DisplayStyle.Flex;
            ClearFieldsSurface();
            _jsonField.SetValueWithoutNotify(string.Empty);
            _jsonField.isReadOnly = true;
            HideError();
            UpdateApplyState();
        }

        private void ClearFieldsSurface()
        {
            _fieldsSection.Clear();
            _fields = null;
        }

        private void ClearTransientErrorPreservingPersistentState()
        {
            if (_isOrphaned && _orphanReason is not null)
            {
                ShowError(_orphanReason, HelpBoxMessageType.Error);
                return;
            }

            if (_hasReadFailure && _readFailureReason is not null)
            {
                ShowError(_readFailureReason, HelpBoxMessageType.Warning);
                return;
            }

            if (_activeConflict is not null)
            {
                ShowError(_activeConflict.Message, HelpBoxMessageType.Warning);
                return;
            }

            HideError();
        }

        private void ShowError(string message, HelpBoxMessageType messageType = HelpBoxMessageType.Error)
        {
            _emptyState.style.display = DisplayStyle.None;
            _errorBox.messageType = messageType;
            _errorBox.text = message;
            _errorBox.style.display = DisplayStyle.Flex;
        }

        private void HideError()
        {
            _errorBox.text = string.Empty;
            _errorBox.style.display = DisplayStyle.None;
        }

        private static void PopulateTreeContextMenu(ContextualMenuPopulateEvent evt)
        {
            VisualElement? element = evt.target as VisualElement;
            while (element != null && element.userData is not SaveTreeNode)
                element = element.parent;

            if (element?.userData is not SaveTreeNode node)
                return;

            string? directory = RevealableDirectory(node);
            if (!string.IsNullOrEmpty(directory))
            {
                evt.menu.AppendAction(ViewerDisplayNames.RevealLabel(Application.platform), _ =>
                    EditorUtility.RevealInFinder(directory)
                );
            }

            string? filePath = DocumentFilePath(node);
            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                evt.menu.AppendAction(ViewerDisplayNames.OpenFileLabel, _ =>
                    EditorUtility.OpenWithDefaultApp(filePath)
                );
            }
        }

        internal static string? RevealableDirectory(SaveTreeNode node) => node?.Location?.Directory;

        internal static string? DocumentFilePath(SaveTreeNode node)
        {
            if (
                node is null
                || node.Kind != SaveTreeNodeKind.Document
                || node.Location is null
                || string.IsNullOrEmpty(node.StorageKey)
            )
                return null;

            if (node.Stamp.HasValue)
                return DirectorySaveBackend.DocumentFilePath(
                    node.Location.Directory,
                    node.StorageKey!,
                    node.Stamp.Value
                );

            return DirectorySaveBackend.DocumentFilePath(node.Location.Directory, node.StorageKey!);
        }

        private void ShowDetailContent()
        {
            _detailContent.style.display = DisplayStyle.Flex;
            _emptyState.style.display = DisplayStyle.None;
        }

        private void RestoreCurrentStatusBadge()
        {
            if (_selectedNode is null)
                return;

            if (_selectedNode.Kind == SaveTreeNodeKind.LiveDocument)
            {
                SetStatusBadge(_editable ? DocumentState.Editable : DocumentState.ReadOnlyRoundTrip, string.Empty);
                return;
            }

            DocumentState state = _selectedNode.State ?? DocumentState.Editable;
            SetStatusBadge(state, ViewerDisplayNames.StateDescription(state));
        }

        private void SetOrphanStatusBadge(string tooltip)
        {
            Color accent = ViewerStatusVisuals.AccentColor(DocumentState.Unreadable);
            _detailStateLabel.text = "Orphaned";
            _detailStateLabel.tooltip = tooltip ?? string.Empty;
            _detailStateLabel.style.color = accent;
            _detailStateLabel.style.backgroundColor = ViewerStatusVisuals.BadgeBackground(accent);
            SetBadgeBorderColor(_detailStateLabel, ViewerStatusVisuals.BadgeBorder(accent));
            _detailContent.style.borderLeftWidth = 3;
            _detailContent.style.borderLeftColor = accent;
        }

        private void SetReadFailureStatusBadge(string tooltip)
        {
            Color accent = ViewerStatusVisuals.AccentColor(DocumentState.ReadOnlyRoundTrip);
            _detailStateLabel.text = "Read error";
            _detailStateLabel.tooltip = tooltip ?? string.Empty;
            _detailStateLabel.style.color = accent;
            _detailStateLabel.style.backgroundColor = ViewerStatusVisuals.BadgeBackground(accent);
            SetBadgeBorderColor(_detailStateLabel, ViewerStatusVisuals.BadgeBorder(accent));
            _detailContent.style.borderLeftWidth = 3;
            _detailContent.style.borderLeftColor = accent;
        }

        private void SetStatusBadge(DocumentState state, string tooltip)
        {
            Color accent = ViewerStatusVisuals.AccentColor(state);
            _detailStateLabel.text = ViewerDisplayNames.StateLabel(state);
            _detailStateLabel.tooltip = tooltip ?? string.Empty;
            _detailStateLabel.style.color = accent;
            _detailStateLabel.style.backgroundColor = ViewerStatusVisuals.BadgeBackground(accent);
            SetBadgeBorderColor(_detailStateLabel, ViewerStatusVisuals.BadgeBorder(accent));
            _detailContent.style.borderLeftWidth = 3;
            _detailContent.style.borderLeftColor = accent;
        }

        private void ClearCardAccent()
        {
            _detailContent.style.borderLeftWidth = 0;
            _detailContent.style.borderLeftColor = StyleKeyword.Null;
        }

        private static void SetBadgeBorderColor(VisualElement badge, Color color)
        {
            badge.style.borderTopColor = color;
            badge.style.borderBottomColor = color;
            badge.style.borderLeftColor = color;
            badge.style.borderRightColor = color;
        }

        private static void BindTreeIcon(VisualElement icon, SaveTreeNodeKind kind)
        {
            Texture2D? texture = TreeIcon(kind);
            if (texture == null)
            {
                icon.style.display = DisplayStyle.None;
                return;
            }

            icon.style.display = DisplayStyle.Flex;
            icon.style.backgroundImage = new StyleBackground(texture);
        }

        private static void BindTreeDot(VisualElement dot, SaveTreeNode node)
        {
            if (
                node.Kind == SaveTreeNodeKind.Document
                && node.State.HasValue
                && node.State.Value != DocumentState.Editable
            )
            {
                DocumentState state = node.State.Value;
                dot.style.display = DisplayStyle.Flex;
                dot.style.backgroundColor = ViewerStatusVisuals.AccentColor(state);
                dot.tooltip = DotTooltip(state);
            }
            else if (node.Kind == SaveTreeNodeKind.LiveDocument)
            {
                dot.style.display = DisplayStyle.Flex;
                dot.style.backgroundColor = ViewerStatusVisuals.LiveAccentColor();
                dot.tooltip = SaveTreeModel.PlayingNowLabel;
            }
            else
            {
                dot.style.display = DisplayStyle.None;
                dot.tooltip = string.Empty;
            }
        }

        private static string DotTooltip(DocumentState state)
        {
            string label = ViewerDisplayNames.StateLabel(state);
            string description = ViewerDisplayNames.StateDescription(state);
            return string.IsNullOrEmpty(description) ? label : $"{label} — {description}";
        }

        private static Texture2D? TreeIcon(SaveTreeNodeKind kind)
        {
            string iconName;
            switch (kind)
            {
                case SaveTreeNodeKind.Save:
                case SaveTreeNodeKind.LiveSession:
                    iconName = "Folder Icon";
                    break;
                case SaveTreeNodeKind.Document:
                case SaveTreeNodeKind.LiveDocument:
                    iconName = "TextAsset Icon";
                    break;
                default:
                    return null;
            }

            GUIContent? content = EditorGUIUtility.IconContent(iconName);
            return content != null ? content.image as Texture2D : null;
        }

        internal IReadOnlyList<TreeViewItemData<SaveTreeNode>> VisibleTreeItemsForTests => _visibleItems;

        internal void SelectSessionForTests(int index)
        {
            _sessionDropdown.index = index;
            OnSessionChanged();
        }

        internal void SelectSessionByTypeForTests(Type sessionType)
        {
            _controller.SelectSession(sessionType);
            Rescan();
        }

        internal void SetRootForTests(string rootPath) => SetRoot(rootPath, persist: false);

        internal void RefreshForTests() => Rescan();

        internal void SetSearchFilterForTests(string filter)
        {
            _searchField.SetValueWithoutNotify(filter);
            OnSearchChanged(filter);
        }

        internal void SelectTreeNodeForTests(SaveTreeNode? node) => ShowNode(node);

        internal void SetViewModeForTests(bool json) => SetViewMode(json, persist: false);

        internal void SetJsonTextForTests(string json)
        {
            _jsonField.SetValueWithoutNotify(json);
            UpdateApplyState();
        }

        internal void ApplyForTests() => OnApply();

        internal void RevertForTests() => OnRevert();

        internal bool IsJsonViewActiveForTests => _jsonViewActive;

        internal bool IsOrphanedForTests => _isOrphaned;

        internal bool HasReadFailureForTests => _hasReadFailure;

        internal DocumentConflictInfo? ActiveConflictForTests => _activeConflict;

        internal VisualElement ConflictSectionForTests => _conflictSection;

        internal SaveTreeNode? SelectedNodeForTests => _selectedNode;

        internal FieldEditorModel? FieldsModelForTests => (_fields as FieldEditorView)?.Model;

        internal FieldEditorView? FieldsViewForTests => _fields as FieldEditorView;

        internal CollectionFieldsEditor? CollectionFieldsForTests => _fields as CollectionFieldsEditor;
    }
}

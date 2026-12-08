using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace UnityKits.MasterSerializer.Editor
{
    internal sealed class MasterDataImportWindow : EditorWindow
    {
        const string SettingsGuidConfigKey = "MasterSerializer.ImportWindow.SettingsGuid";
        const string DialogTitle = "MasterSerializer";
        const int MaxDisplayedProblems = 200;

        [SerializeField]
        MasterDataImportSettings? _settings;

        global::UnityEditor.Editor? _settingsEditor;
        CancellationTokenSource? _cts;
        string? _runningOperation;
        string? _progressMessage;
        ValidationReport? _lastReport;
        Vector2 _scrollPosition;
        bool _isDisabled;

        [MenuItem("Tools/MasterSerializer/Master Data Importer")]
        static void Open() => GetWindow<MasterDataImportWindow>("Master Data Importer");

        void OnEnable()
        {
            _isDisabled = false;
            if (_settings == null)
            {
                _settings = LoadSavedOrFirstSettings();
            }
        }

        void OnDisable()
        {
            _isDisabled = true;
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }

            _runningOperation = null;
            _progressMessage = null;

            if (_settingsEditor != null)
            {
                DestroyImmediate(_settingsEditor);
                _settingsEditor = null;
            }
        }

        static MasterDataImportSettings? LoadSavedOrFirstSettings()
        {
            var savedGuid = EditorUserSettings.GetConfigValue(SettingsGuidConfigKey);
            if (!string.IsNullOrEmpty(savedGuid))
            {
                var saved = AssetDatabase.LoadAssetAtPath<MasterDataImportSettings>(
                    AssetDatabase.GUIDToAssetPath(savedGuid)
                );
                if (saved != null)
                {
                    return saved;
                }
            }

            var guids = AssetDatabase.FindAssets($"t:{nameof(MasterDataImportSettings)}");
            return guids.Length > 0
                ? AssetDatabase.LoadAssetAtPath<MasterDataImportSettings>(AssetDatabase.GUIDToAssetPath(guids[0]))
                : null;
        }

        void OnGUI()
        {
            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);
            try
            {
                DrawContents();
            }
            finally
            {
                EditorGUILayout.EndScrollView();
            }
        }

        void DrawContents()
        {
            var newSettings = (MasterDataImportSettings?)
                EditorGUILayout.ObjectField("Settings", _settings, typeof(MasterDataImportSettings), false);
            if (newSettings != _settings)
            {
                SetSettings(newSettings);
            }

            if (_settings == null)
            {
                EditorGUILayout.HelpBox(
                    "Assign a MasterDataImportSettings asset, or create a new one below.",
                    MessageType.Info
                );
                if (GUILayout.Button("Create Settings Asset..."))
                {
                    CreateSettingsAsset();
                }

                return;
            }

            if (_settingsEditor == null)
            {
                _settingsEditor = global::UnityEditor.Editor.CreateEditor(_settings);
            }

            _settingsEditor.OnInspectorGUI();
            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(_cts != null))
            {
                if (
                    GUILayout.Button(
                        new GUIContent("Sync Templates", "Creates or evolves table templates in the configured store.")
                    )
                )
                {
                    RunSyncTemplates();
                }

                if (
                    GUILayout.Button(
                        new GUIContent("Validate", "Reads every table and lists validation problems without building.")
                    )
                )
                {
                    RunValidate();
                }

                if (
                    GUILayout.Button(
                        new GUIContent(
                            "Build & Register",
                            "Reads every table, builds the MasterMemory binary, and registers it as an Addressable."
                        )
                    )
                )
                {
                    RunBuild();
                }

                if (
                    GUILayout.Button(
                        new GUIContent("Export Schema Manifest", "Writes master-schema.json for headless CLI tooling.")
                    )
                )
                {
                    RunExportManifest();
                }
            }

            DrawRunningStatus();
            DrawReport();
        }

        void DrawRunningStatus()
        {
            if (_cts == null)
            {
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                $"{_runningOperation} is running...\n{_progressMessage ?? "Starting..."}",
                MessageType.Info
            );
            using (new EditorGUI.DisabledScope(_cts.IsCancellationRequested))
            {
                if (GUILayout.Button(_cts.IsCancellationRequested ? "Canceling..." : "Cancel"))
                {
                    _cts.Cancel();
                }
            }
        }

        void DrawReport()
        {
            if (_lastReport == null)
            {
                return;
            }

            EditorGUILayout.Space();

            if (_lastReport.IsValid)
            {
                EditorGUILayout.HelpBox("No problems.", MessageType.Info);
                return;
            }

            var isCsv = _settings != null && _settings.StoreKind == MasterStoreKind.Csv;
            var problems = _lastReport.Problems;
            EditorGUILayout.LabelField(
                $"{problems.Count} problem(s) — click to open {(isCsv ? "in your external editor" : "the spreadsheet")}:",
                EditorStyles.boldLabel
            );
            var displayCount = Math.Min(problems.Count, MaxDisplayedProblems);
            for (var i = 0; i < displayCount; i++)
            {
                var problem = problems[i];
                if (GUILayout.Button(problem.ToString(), EditorStyles.linkLabel))
                {
                    OpenProblem(problem);
                }
            }

            if (problems.Count > MaxDisplayedProblems)
            {
                EditorGUILayout.HelpBox(
                    $"Showing first {MaxDisplayedProblems} of {problems.Count} problem(s) ({problems.Count - MaxDisplayedProblems} omitted).",
                    MessageType.Warning
                );
            }
        }

        void SetSettings(MasterDataImportSettings? settings)
        {
            _settings = settings;
            _lastReport = null;
            if (_settingsEditor != null)
            {
                DestroyImmediate(_settingsEditor);
                _settingsEditor = null;
            }

            var path = settings == null ? null : AssetDatabase.GetAssetPath(settings);
            EditorUserSettings.SetConfigValue(
                SettingsGuidConfigKey,
                string.IsNullOrEmpty(path) ? string.Empty : AssetDatabase.AssetPathToGUID(path)
            );
        }

        void CreateSettingsAsset()
        {
            var path = EditorUtility.SaveFilePanelInProject(
                "Create Import Settings",
                "MasterDataImportSettings",
                "asset",
                "Choose where to save the new settings asset."
            );
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            var asset = CreateInstance<MasterDataImportSettings>();
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            SetSettings(asset);
            EditorGUIUtility.PingObject(asset);
        }

        static void PingTargetAsset(MasterDataImportSettings settings)
        {
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(settings.TargetAssetPath);
            if (asset != null)
            {
                EditorGUIUtility.PingObject(asset);
            }
        }

        void OpenProblem(ValidationProblem problem)
        {
            var settings = _settings;
            if (settings == null)
            {
                return;
            }

            var importer = MasterDataImporter.CreateDefault(settings);
            if (settings.StoreKind == MasterStoreKind.Csv)
            {
                if (!importer.TryFindSchema(problem.TableName, out _))
                {
                    Debug.LogWarning($"[{DialogTitle}] No schema found for table '{problem.TableName}'.");
                    return;
                }

                var path = importer.GetCsvPath(problem.TableName);
                InternalEditorUtility.OpenFileAtLineExternal(path, problem.RowNumber);
                return;
            }

            foreach (var registry in importer.GetRegistries())
            {
                if (!registry.TryGetSchema(problem.TableName, out _))
                {
                    continue;
                }

                var entry = settings.Namespaces.FirstOrDefault(e => e.NamespaceName == registry.Namespace);
                if (entry != null && !string.IsNullOrWhiteSpace(entry.SpreadsheetId))
                {
                    Application.OpenURL($"https://docs.google.com/spreadsheets/d/{entry.SpreadsheetId}");
                    return;
                }
            }

            Debug.LogWarning($"[{DialogTitle}] No spreadsheet found for table '{problem.TableName}'.");
        }

        (IProgress<string> Progress, CancellationToken Token) BeginRun(string operationName)
        {
            _cts = new CancellationTokenSource();
            _runningOperation = operationName;
            _progressMessage = null;
            var progress = new Progress<string>(message =>
            {
                if (_isDisabled)
                {
                    return;
                }

                _progressMessage = message;
                Repaint();
            });
            return (progress, _cts.Token);
        }

        void EndRun()
        {
            if (_cts != null)
            {
                _cts.Dispose();
                _cts = null;
            }

            _runningOperation = null;
            _progressMessage = null;
            if (!_isDisabled)
            {
                Repaint();
            }
        }

        async void RunSyncTemplates()
        {
            var settings = _settings!;
            var (progress, token) = BeginRun("Sync Templates");
            try
            {
                var importer = MasterDataImporter.CreateDefault(settings);
                var results = await importer.SyncTemplatesInternalAsync(
                    TemplateSyncMode.AppendMissing,
                    progress,
                    token
                );
                if (_isDisabled)
                {
                    return;
                }

                var sb = new StringBuilder();
                foreach (var r in results)
                {
                    sb.AppendLine($"{r.TableName}: {r.Action} ({r.Location})");
                }

                var summary = sb.ToString().TrimEnd();
                Debug.Log(summary);
                EditorUtility.DisplayDialog(DialogTitle, $"Templates synced.\n\n{summary}", "OK");
            }
            catch (OperationCanceledException)
            {
                Debug.Log($"[{DialogTitle}] Sync Templates was canceled.");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (!_isDisabled)
                {
                    EditorUtility.DisplayDialog(DialogTitle, $"Sync Templates failed:\n{ex.Message}", "OK");
                }
            }
            finally
            {
                if (!_isDisabled)
                {
                    EndRun();
                }
            }
        }

        async void RunValidate()
        {
            var settings = _settings!;
            var (progress, token) = BeginRun("Validate");
            try
            {
                var importer = MasterDataImporter.CreateDefault(settings);
                var report = await importer.ValidateInternalAsync(progress, token);
                if (!_isDisabled)
                {
                    _lastReport = report;
                }
            }
            catch (OperationCanceledException)
            {
                Debug.Log($"[{DialogTitle}] Validate was canceled.");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (!_isDisabled)
                {
                    EditorUtility.DisplayDialog(DialogTitle, $"Validate failed:\n{ex.Message}", "OK");
                }
            }
            finally
            {
                if (!_isDisabled)
                {
                    EndRun();
                }
            }
        }

        async void RunBuild()
        {
            var settings = _settings!;
            var (progress, token) = BeginRun("Build & Register");
            try
            {
                var importer = MasterDataImporter.CreateDefault(settings);
                var result = await importer.BuildInternalAsync(progress, token);
                if (_isDisabled)
                {
                    return;
                }

                _lastReport = result.Report;
                if (!result.IsSuccess)
                {
                    EditorUtility.DisplayDialog(
                        DialogTitle,
                        $"Build failed: {result.Report.Problems.Count} problem(s). See the list below.",
                        "OK"
                    );
                    return;
                }

                PingTargetAsset(settings);
                EditorUtility.DisplayDialog(DialogTitle, "Build completed.", "OK");
            }
            catch (OperationCanceledException)
            {
                Debug.Log($"[{DialogTitle}] Build & Register was canceled.");
            }
            catch (MasterValidationException ex)
            {
                if (!_isDisabled)
                {
                    _lastReport = ex.Report;
                    EditorUtility.DisplayDialog(
                        DialogTitle,
                        $"Build failed: {ex.Report.Problems.Count} problem(s). See the list below.",
                        "OK"
                    );
                }
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (!_isDisabled)
                {
                    EditorUtility.DisplayDialog(DialogTitle, $"Build failed:\n{ex.Message}", "OK");
                }
            }
            finally
            {
                if (!_isDisabled)
                {
                    EndRun();
                }
            }
        }

        async void RunExportManifest()
        {
            var settings = _settings!;
            var (progress, token) = BeginRun("Export Schema Manifest");
            try
            {
                var importer = MasterDataImporter.CreateDefault(settings);
                var path = await importer.ExportSchemaManifestAsync(cancellationToken: token);
                if (_isDisabled)
                {
                    return;
                }

                progress.Report($"Exported {path}");
                EditorUtility.DisplayDialog(DialogTitle, $"Schema manifest exported to:\n{path}", "OK");
            }
            catch (OperationCanceledException)
            {
                Debug.Log($"[{DialogTitle}] Export Schema Manifest was canceled.");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (!_isDisabled)
                {
                    EditorUtility.DisplayDialog(DialogTitle, $"Export Schema Manifest failed:\n{ex.Message}", "OK");
                }
            }
            finally
            {
                if (!_isDisabled)
                {
                    EndRun();
                }
            }
        }
    }
}

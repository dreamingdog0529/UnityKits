using System;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.Core;
using MasterSheet.Unity.Editor;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace MasterSheet.Unity.Editor.Csv
{
    public sealed class CsvMasterDataImportWindow : EditorWindow
    {
        const string SettingsGuidConfigKey = "MasterSheet.CsvImportWindow.SettingsGuid";

        [SerializeField]
        CsvMasterDataImportSettings? _settings;

        global::UnityEditor.Editor? _settingsEditor;
        CancellationTokenSource? _cts;
        string? _runningOperation;
        string? _progressMessage;
        ValidationReport? _lastReport;
        Vector2 _scrollPosition;

        [MenuItem("MasterSheet/CSV Importer")]
        static void Open() => GetWindow<CsvMasterDataImportWindow>("CSV Master Data Importer");

        void OnEnable()
        {
            if (_settings == null)
            {
                _settings = LoadSavedOrFirstSettings();
            }
        }

        void OnDisable()
        {
            if (_settingsEditor != null)
            {
                DestroyImmediate(_settingsEditor);
                _settingsEditor = null;
            }
        }

        static CsvMasterDataImportSettings? LoadSavedOrFirstSettings()
        {
            var savedGuid = EditorUserSettings.GetConfigValue(SettingsGuidConfigKey);
            if (!string.IsNullOrEmpty(savedGuid))
            {
                var saved = AssetDatabase.LoadAssetAtPath<CsvMasterDataImportSettings>(
                    AssetDatabase.GUIDToAssetPath(savedGuid)
                );
                if (saved != null)
                {
                    return saved;
                }
            }

            var guids = AssetDatabase.FindAssets($"t:{nameof(CsvMasterDataImportSettings)}");
            return guids.Length > 0
                ? AssetDatabase.LoadAssetAtPath<CsvMasterDataImportSettings>(
                    AssetDatabase.GUIDToAssetPath(guids[0])
                )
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
            var newSettings = (CsvMasterDataImportSettings?)
                EditorGUILayout.ObjectField(
                    "Settings",
                    _settings,
                    typeof(CsvMasterDataImportSettings),
                    false
                );
            if (newSettings != _settings)
            {
                SetSettings(newSettings);
            }

            if (_settings == null)
            {
                EditorGUILayout.HelpBox(
                    "Assign a CsvMasterDataImportSettings asset, or create a new one below.",
                    MessageType.Info
                );
                if (GUILayout.Button("Create Settings Asset..."))
                {
                    CreateSettingsAsset();
                }
                return;
            }

            _settingsEditor ??= global::UnityEditor.Editor.CreateEditor(_settings);
            _settingsEditor.OnInspectorGUI();

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(_cts != null))
            {
                if (
                    GUILayout.Button(
                        new GUIContent(
                            "Ensure CSV Templates",
                            "Creates/updates one CSV file per table under the configured root directory."
                        )
                    )
                )
                {
                    RunWithReport(
                        (s, p, progress, ct) =>
                            CsvMasterDataImporter.EnsureTemplatesAsync(
                                s,
                                p,
                                progress: progress,
                                cancellationToken: ct
                            ),
                        "Ensure CSV Templates",
                        "CSV templates ensured.",
                        "Ensure failed"
                    );
                }

                if (
                    GUILayout.Button(
                        new GUIContent(
                            "Validate",
                            "Parses every table and lists the problems without building."
                        )
                    )
                )
                {
                    RunValidate();
                }

                if (
                    GUILayout.Button(
                        new GUIContent(
                            "Build & Register",
                            "Parses every table, builds the MasterMemory binary, and registers it as an Addressable."
                        )
                    )
                )
                {
                    Run(
                        (s, p, progress, ct) =>
                            CsvMasterDataImporter.BuildAsync(s, p, progress, ct),
                        "Build & Register",
                        "Build completed.",
                        "Build failed"
                    );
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

            EditorGUILayout.LabelField(
                $"{_lastReport.Problems.Count} problem(s) — click to open in your external editor:",
                EditorStyles.boldLabel
            );
            foreach (var problem in _lastReport.Problems)
            {
                if (GUILayout.Button(problem.ToString(), EditorStyles.linkLabel))
                {
                    OpenInExternalEditor(problem);
                }
            }
        }

        void SetSettings(CsvMasterDataImportSettings? settings)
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
                string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path)
            );
        }

        void CreateSettingsAsset()
        {
            var path = EditorUtility.SaveFilePanelInProject(
                "Create CSV Import Settings",
                "CsvMasterDataImportSettings",
                "asset",
                "Choose where to save the new settings asset."
            );
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            var asset = CreateInstance<CsvMasterDataImportSettings>();
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            SetSettings(asset);
            EditorGUIUtility.PingObject(asset);
        }

        static void PingTargetAsset(CsvMasterDataImportSettings settings)
        {
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(settings.TargetAssetPath);
            if (asset != null)
            {
                EditorGUIUtility.PingObject(asset);
            }
        }

        void OpenInExternalEditor(ValidationProblem problem)
        {
            var settings = _settings;
            if (settings == null)
            {
                return;
            }

            var provider = EditorProviderResolver.Resolve();
            var schema = CsvMasterDataImporter.FindSchema(provider, problem.Table);
            if (schema == null)
            {
                Debug.LogWarning($"[MasterSheet] No schema found for table '{problem.Table}'.");
                return;
            }

            var path = CsvMasterDataImporter.GetCsvPath(settings, schema);
            var column = CsvMasterDataImporter.ComputeColumnOffset(
                path,
                problem.Row,
                schema,
                problem.Column
            );
            InternalEditorUtility.OpenFileAtLineExternal(path, problem.Row, column);
        }

        IProgress<string> BeginRun(string operationName)
        {
            _cts = new CancellationTokenSource();
            _runningOperation = operationName;
            _progressMessage = null;
            return new Progress<string>(message =>
            {
                _progressMessage = message;
                Repaint();
            });
        }

        void EndRun()
        {
            _cts!.Dispose();
            _cts = null;
            _runningOperation = null;
            _progressMessage = null;
            Repaint();
        }

        async void RunValidate()
        {
            var settings = _settings!;
            var progress = BeginRun("Validate");
            try
            {
                var provider = EditorProviderResolver.Resolve();
                _lastReport = await CsvMasterDataImporter.ValidateAsync(
                    settings,
                    provider,
                    progress,
                    _cts!.Token
                );
            }
            catch (OperationCanceledException)
            {
                Debug.Log("[MasterSheet] Validate was canceled.");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorUtility.DisplayDialog("MasterSheet", $"Validate failed:\n{ex.Message}", "OK");
            }
            finally
            {
                EndRun();
            }
        }

        async void Run(
            Func<
                CsvMasterDataImportSettings,
                IMasterTableRegistryProvider,
                IProgress<string>,
                CancellationToken,
                Task
            > operation,
            string operationName,
            string successMessage,
            string failureTitle
        )
        {
            var settings = _settings!;
            var progress = BeginRun(operationName);
            try
            {
                var provider = EditorProviderResolver.Resolve();
                await operation(settings, provider, progress, _cts!.Token);
                _lastReport = ValidationReport.Empty;
                PingTargetAsset(settings);
                EditorUtility.DisplayDialog("MasterSheet", successMessage, "OK");
            }
            catch (OperationCanceledException)
            {
                Debug.Log($"[MasterSheet] {operationName} was canceled.");
            }
            catch (MasterValidationException ex)
            {
                _lastReport = ex.Report;
                EditorUtility.DisplayDialog(
                    "MasterSheet",
                    $"{failureTitle}: {ex.Report.Problems.Count} problem(s). See the list below.",
                    "OK"
                );
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorUtility.DisplayDialog("MasterSheet", $"{failureTitle}:\n{ex.Message}", "OK");
            }
            finally
            {
                EndRun();
            }
        }

        async void RunWithReport(
            Func<
                CsvMasterDataImportSettings,
                IMasterTableRegistryProvider,
                IProgress<string>,
                CancellationToken,
                Task<string>
            > operation,
            string operationName,
            string successMessage,
            string failureTitle
        )
        {
            var settings = _settings!;
            var progress = BeginRun(operationName);
            try
            {
                var provider = EditorProviderResolver.Resolve();
                var report = await operation(settings, provider, progress, _cts!.Token);
                Debug.Log(report);
                EditorUtility.DisplayDialog("MasterSheet", successMessage, "OK");
            }
            catch (OperationCanceledException)
            {
                Debug.Log($"[MasterSheet] {operationName} was canceled.");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorUtility.DisplayDialog("MasterSheet", $"{failureTitle}:\n{ex.Message}", "OK");
            }
            finally
            {
                EndRun();
            }
        }
    }
}

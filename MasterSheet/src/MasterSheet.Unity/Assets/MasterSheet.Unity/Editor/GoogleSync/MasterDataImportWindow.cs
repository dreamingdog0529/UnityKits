using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using MasterSheet.Core;
using UnityEditor;
using UnityEngine;

namespace MasterSheet.Unity.Editor
{
    public sealed class MasterDataImportWindow : EditorWindow
    {
        const string SettingsGuidConfigKey = "MasterSheet.GoogleSheetsImportWindow.SettingsGuid";

        [SerializeField]
        MasterDataImportSettings? _settings;

        global::UnityEditor.Editor? _settingsEditor;
        CancellationTokenSource? _cts;
        string? _runningOperation;
        string? _progressMessage;
        ValidationReport? _lastReport;
        Vector2 _scrollPosition;

        [MenuItem("MasterSheet/Google Sheets Importer")]
        static void Open() =>
            GetWindow<MasterDataImportWindow>("Google Sheets Master Data Importer");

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
                ? AssetDatabase.LoadAssetAtPath<MasterDataImportSettings>(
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
            var newSettings = (MasterDataImportSettings?)
                EditorGUILayout.ObjectField(
                    "Settings",
                    _settings,
                    typeof(MasterDataImportSettings),
                    false
                );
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

            _settingsEditor ??= global::UnityEditor.Editor.CreateEditor(_settings);
            _settingsEditor.OnInspectorGUI();

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(_cts != null))
            {
                if (
                    GUILayout.Button(
                        new GUIContent(
                            "Sync Namespace Spreadsheets",
                            "Creates/places the per-namespace spreadsheets on Drive and adds any missing sheet tabs."
                        )
                    )
                )
                {
                    RunWithReport(
                        (s, p, progress, ct) =>
                            MasterDataImporter.SyncNamespaceSpreadsheetsAsync(
                                s,
                                p.GetRegistriesByNamespace(),
                                progress,
                                ct
                            ),
                        "Sync Namespace Spreadsheets",
                        "Namespace spreadsheets synced.",
                        "Sync failed"
                    );
                }

                if (
                    GUILayout.Button(
                        new GUIContent(
                            "Build & Register",
                            "Downloads every table, builds the MasterMemory binary, and registers it as an Addressable."
                        )
                    )
                )
                {
                    Run(
                        (s, p, progress, ct) =>
                            MasterDataImporter.RunImportAsync(s, p, progress, ct),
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
            if (_lastReport == null || _lastReport.IsValid)
            {
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(
                $"{_lastReport.Problems.Count} problem(s) — click to open the spreadsheet:",
                EditorStyles.boldLabel
            );
            foreach (var problem in _lastReport.Problems)
            {
                if (GUILayout.Button(problem.ToString(), EditorStyles.linkLabel))
                {
                    OpenSpreadsheet(problem);
                }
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
                string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path)
            );
        }

        void CreateSettingsAsset()
        {
            var path = EditorUtility.SaveFilePanelInProject(
                "Create Google Sheets Import Settings",
                "GoogleSheetsMasterDataImportSettings",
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

        void OpenSpreadsheet(ValidationProblem problem)
        {
            var settings = _settings;
            if (settings == null)
            {
                return;
            }

            var provider = EditorProviderResolver.Resolve();
            foreach (var pair in provider.GetRegistriesByNamespace())
            {
                if (pair.Value.Schemas.All(schema => schema.TableName != problem.Table))
                {
                    continue;
                }

                var entry = settings.Namespaces.FirstOrDefault(e => e.NamespaceName == pair.Key);
                if (entry != null && !string.IsNullOrWhiteSpace(entry.SpreadsheetId))
                {
                    Application.OpenURL(
                        $"https://docs.google.com/spreadsheets/d/{entry.SpreadsheetId}"
                    );
                    return;
                }
            }

            Debug.LogWarning($"[MasterSheet] No spreadsheet found for table '{problem.Table}'.");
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

        async void Run(
            Func<
                MasterDataImportSettings,
                IMasterTableRegistryProvider,
                IProgress<string>,
                CancellationToken,
                UniTask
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
                _lastReport = null;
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
                MasterDataImportSettings,
                IMasterTableRegistryProvider,
                IProgress<string>,
                CancellationToken,
                UniTask<string>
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
                EditorUtility.DisplayDialog("MasterSheet", $"{successMessage}\n\n{report}", "OK");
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

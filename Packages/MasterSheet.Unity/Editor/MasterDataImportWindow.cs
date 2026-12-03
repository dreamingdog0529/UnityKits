using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.Unity.Editor
{
    public sealed class MasterDataImportWindow : EditorWindow
    {
        const string SettingsGuidConfigKey = "MasterSheet.ImportWindow.SettingsGuid";

        [SerializeField]
        MasterDataImportSettings? _settings;

        global::UnityEditor.Editor? _settingsEditor;
        CancellationTokenSource? _cts;
        string? _runningOperation;
        string? _progressMessage;
        ValidationReport? _lastReport;
        Vector2 _scrollPosition;

        [MenuItem("MasterSheet/Master Data Importer")]
        static void Open() => GetWindow<MasterDataImportWindow>("Master Data Importer");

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
                var saved = AssetDatabase.LoadAssetAtPath<MasterDataImportSettings>(AssetDatabase.GUIDToAssetPath(savedGuid));
                if (saved != null)
                {
                    return saved;
                }
            }

            var guids = AssetDatabase.FindAssets($"t:{nameof(MasterDataImportSettings)}");
            return guids.Length > 0 ? AssetDatabase.LoadAssetAtPath<MasterDataImportSettings>(AssetDatabase.GUIDToAssetPath(guids[0])) : null;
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
            var newSettings = (MasterDataImportSettings?)EditorGUILayout.ObjectField("Settings", _settings, typeof(MasterDataImportSettings), false);
            if (newSettings != _settings)
            {
                SetSettings(newSettings);
            }

            if (_settings == null)
            {
                EditorGUILayout.HelpBox("Assign a MasterDataImportSettings asset, or create a new one below.", MessageType.Info);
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
                if (GUILayout.Button(new GUIContent("Prepare Templates", "Creates/updates the per-table templates in the configured store.")))
                {
                    RunWithReport((s, p, progress, ct) => MasterDataImporter.PrepareTemplatesAsync(s, p, progress, ct), "Prepare Templates", "Templates prepared.", "Prepare failed");
                }

                if (GUILayout.Button(new GUIContent("Validate", "Reads every table and lists the problems without building.")))
                {
                    RunValidate();
                }

                if (GUILayout.Button(new GUIContent("Build & Register", "Reads every table, builds the MasterMemory binary, and registers it as an Addressable.")))
                {
                    Run((s, p, progress, ct) => MasterDataImporter.BuildAsync(s, p, progress, ct), "Build & Register", "Build completed.", "Build failed");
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
            EditorGUILayout.HelpBox($"{_runningOperation} is running...\n{_progressMessage ?? "Starting..."}", MessageType.Info);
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

            var isCsv = _settings != null && _settings.StoreKind == MasterDataStoreKind.Csv;
            EditorGUILayout.LabelField($"{_lastReport.Problems.Count} problem(s) — click to open {(isCsv ? "in your external editor" : "the spreadsheet")}:", EditorStyles.boldLabel);
            foreach (var problem in _lastReport.Problems)
            {
                if (GUILayout.Button(problem.ToString(), EditorStyles.linkLabel))
                {
                    OpenProblem(problem);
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
            EditorUserSettings.SetConfigValue(SettingsGuidConfigKey, string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path));
        }

        void CreateSettingsAsset()
        {
            var path = EditorUtility.SaveFilePanelInProject("Create Import Settings", "MasterDataImportSettings", "asset", "Choose where to save the new settings asset.");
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

            if (settings.StoreKind == MasterDataStoreKind.Csv)
            {
                OpenInExternalEditor(settings, problem);
            }
            else
            {
                OpenSpreadsheet(settings, problem);
            }
        }

        void OpenInExternalEditor(MasterDataImportSettings settings, ValidationProblem problem)
        {
            var provider = EditorProviderResolver.Resolve();
            var schema = MasterDataImporter.FindSchema(provider, problem.Table);
            if (schema == null)
            {
                Debug.LogWarning($"[MasterSheet] No schema found for table '{problem.Table}'.");
                return;
            }

            var path = MasterDataImporter.GetCsvPath(settings, schema);
            var column = MasterDataImporter.ComputeColumnOffset(path, problem.Row, schema, problem.Column);
            InternalEditorUtility.OpenFileAtLineExternal(path, problem.Row, column);
        }

        void OpenSpreadsheet(MasterDataImportSettings settings, ValidationProblem problem)
        {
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
                    Application.OpenURL($"https://docs.google.com/spreadsheets/d/{entry.SpreadsheetId}");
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

        async void RunValidate()
        {
            var settings = _settings!;
            var progress = BeginRun("Validate");
            try
            {
                var provider = EditorProviderResolver.Resolve();
                _lastReport = await MasterDataImporter.ValidateAsync(settings, provider, progress, _cts!.Token);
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

        async void Run(Func<MasterDataImportSettings, IMasterTableRegistryProvider, IProgress<string>, CancellationToken, Task> operation, string operationName, string successMessage, string failureTitle)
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
                EditorUtility.DisplayDialog("MasterSheet", $"{failureTitle}: {ex.Report.Problems.Count} problem(s). See the list below.", "OK");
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

        async void RunWithReport(Func<MasterDataImportSettings, IMasterTableRegistryProvider, IProgress<string>, CancellationToken, Task<string>> operation, string operationName, string successMessage, string failureTitle)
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

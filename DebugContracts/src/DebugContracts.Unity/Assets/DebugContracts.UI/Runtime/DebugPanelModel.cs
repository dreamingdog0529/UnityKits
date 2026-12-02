#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using R3;

namespace DebugContracts.UI
{
    /// <summary>デバッグパネルの1セクション分の表示内容</summary>
    public sealed class DebugPanelSection
    {
        public DebugPanelSection(string name, string text)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Text = text ?? throw new ArgumentNullException(nameof(text));
        }

        /// <summary>セクション名（プロバイダの SectionName）</summary>
        public string Name { get; }

        /// <summary>セクションの内容（JSON 文字列。取得に失敗した場合はエラーを表す JSON）</summary>
        public string Text { get; }
    }

    /// <summary>
    /// デバッグパネルの状態。登録済みの状態プロバイダと操作要素レジストリを参照し、
    /// 表示用のセクションと操作要素の記述子へ写す。操作の実行はレジストリの要素へ委譲し、
    /// 結果はそのまま返す
    /// </summary>
    public sealed class DebugPanelModel : IDisposable
    {
        // パネルは人が読む面のため、日本語を \uXXXX へエスケープせずそのまま出す
        private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private readonly IReadOnlyList<IDebugStateProvider> _providers;
        private readonly IDebugControlRegistry _controlRegistry;
        private readonly ILogger<DebugPanelModel> _logger;
        private readonly Subject<Unit> _changed = new();
        private bool _disposed;

        public DebugPanelModel(IEnumerable<IDebugStateProvider> providers, IDebugControlRegistry controlRegistry, ILogger<DebugPanelModel>? logger = null)
        {
            if (providers is null)
                throw new ArgumentNullException(nameof(providers));

            _providers = new List<IDebugStateProvider>(providers);
            _controlRegistry = controlRegistry ?? throw new ArgumentNullException(nameof(controlRegistry));
            _logger = logger ?? NullLogger<DebugPanelModel>.Instance;
            Sections = Array.Empty<DebugPanelSection>();
            Controls = Array.Empty<DebugControlDescriptor>();
        }

        /// <summary>最後に取り込んだセクション（プロバイダの登録順）</summary>
        public IReadOnlyList<DebugPanelSection> Sections { get; private set; }

        /// <summary>最後に取り込んだ操作要素の記述子（ID の辞書順）</summary>
        public IReadOnlyList<DebugControlDescriptor> Controls { get; private set; }

        /// <summary>Refresh のたびに流れる変更通知</summary>
        public Observable<Unit> Changed => _changed;

        /// <summary>プロバイダとレジストリの現在内容を取り直す</summary>
        public void Refresh()
        {
            var sections = new List<DebugPanelSection>(_providers.Count);
            foreach (var provider in _providers)
            {
                sections.Add(CaptureSection(provider));
            }

            Sections = sections;

            var controls = new List<DebugControlDescriptor>();
            foreach (var control in _controlRegistry.Controls)
            {
                controls.Add(control.Describe());
            }

            Controls = controls;
            _changed.OnNext(Unit.Default);
        }

        public DebugControlResult InvokeControl(string id) => Execute(id, static control => control.TryInvoke());

        public DebugControlResult SetControlValue(string id, JsonElement value) => Execute(id, control => control.TrySetValue(value));

        public DebugControlResult CloseControl(string id) => Execute(id, static control => control.TryClose());

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _changed.Dispose();
        }

        private DebugPanelSection CaptureSection(IDebugStateProvider provider)
        {
            try
            {
                var state = provider.CaptureState();
                var text = state is null ? string.Empty : JsonSerializer.Serialize(state, state.GetType(), SerializerOptions);
                return new DebugPanelSection(provider.SectionName, text);
            }
            catch (Exception exception)
            {
                // プロバイダの失敗でパネル全体を落とさないため、そのセクションだけをエラー表現へ置き換える
                _logger.LogError(exception, "デバッグ状態の取得に失敗しました (セクション: {SectionName})", provider.SectionName);
                var errorText = JsonSerializer.Serialize(new SectionError(exception.Message), SerializerOptions);
                return new DebugPanelSection(provider.SectionName, errorText);
            }
        }

        private DebugControlResult Execute(string id, Func<IDebugControl, DebugControlResult> operation)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            if (!_controlRegistry.TryGet(id, out var control))
                return DebugControlResult.Fail(DebugControlErrorCodes.OperationFailed, $"Control '{id}' is not registered.");

            return operation(control);
        }

        private sealed class SectionError
        {
            public SectionError(string error)
            {
                Error = error;
            }

            public string Error { get; }
        }
    }
}

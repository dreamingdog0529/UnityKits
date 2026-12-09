using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.UIElements;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelControlBuilder
    {
        private const string HiddenClassName = "unitykits-debug-panel__hidden";

        private readonly DebugPanelUiFactory _uiFactory;
        private readonly DebugPanelModel _model;
        private readonly VisualElement _controlList;
        private readonly Action<SignalCommandResult, bool> _applyResult;
        private readonly CancellationToken _disposeToken;
        private int _renderGeneration;

        public DebugPanelControlBuilder(
            DebugPanelUiFactory uiFactory,
            DebugPanelModel model,
            VisualElement controlList,
            Action<SignalCommandResult, bool> applyResult,
            CancellationToken disposeToken = default
        )
        {
            _uiFactory = uiFactory;
            _model = model;
            _controlList = controlList;
            _applyResult = applyResult;
            _disposeToken = disposeToken;
        }

        public int DisplayedCount => _controlList.childCount;

        public void Render(IReadOnlyList<SignalNodeSnapshot> nodes)
        {
            _renderGeneration++;
            _controlList.Clear();

            for (var i = 0; i < nodes.Count; i++)
            {
                BuildNodeRow(nodes[i]);
            }
        }

        private void BuildNodeRow(SignalNodeSnapshot snapshot)
        {
            var canInvoke = snapshot.SupportsAction(SignalActions.Invoke);
            var canSetValue = snapshot.SupportsAction(SignalActions.SetValue);

            switch (snapshot.Kind)
            {
                case SignalNodeKind.Button when canInvoke:
                    BuildButtonRow(snapshot);
                    break;
                case SignalNodeKind.Toggle when canSetValue:
                    BuildToggleRow(snapshot);
                    break;
                case SignalNodeKind.Slider when canSetValue && snapshot.Range is { } range:
                    BuildSliderRow(snapshot, range);
                    break;
                case SignalNodeKind.Select when canSetValue && snapshot.Options is { Values.Count: > 0 } options:
                    BuildSelectRow(snapshot, options.Values);
                    break;
                case SignalNodeKind.Input when canSetValue:
                    BuildInputRow(snapshot);
                    break;
                default:
                    BuildCustomRow(snapshot, canInvoke, canSetValue);
                    break;
            }
        }

        private VisualElement InstantiateRow(VisualTreeAsset template, SignalNodeSnapshot snapshot)
        {
            var row = DebugPanelUiFactory.CloneInto(template, _controlList);
            row.name = "Control_" + snapshot.Id;
            var nameLabel = row.Q<Label>("Name")
                ?? throw new InvalidOperationException($"Missing required Label 'Name' in '{template.name}'.");
            nameLabel.text = snapshot.Label;
            return row;
        }

        private void BuildButtonRow(SignalNodeSnapshot snapshot)
        {
            var row = InstantiateRow(_uiFactory.ButtonRowTemplate, snapshot);
            var button = row.Q<Button>("Button_実行")
                ?? throw new InvalidOperationException("Missing required Button 'Button_実行' in button row template.");
            button.clicked += () => DispatchCommand(ct => _model.InvokeAsync(snapshot.Id, ct), true);
            button.SetEnabled(snapshot.IsEnabled);
        }

        private void BuildToggleRow(SignalNodeSnapshot snapshot)
        {
            var row = InstantiateRow(_uiFactory.ToggleRowTemplate, snapshot);
            var toggle = row.Q<Toggle>("Toggle")
                ?? throw new InvalidOperationException("Missing required Toggle 'Toggle' in toggle row template.");
            toggle.SetValueWithoutNotify(snapshot.Value.TryGetBool(out var current) && current);
            toggle.SetEnabled(snapshot.IsEnabled);
            var latestRequestSeq = 0;
            toggle.RegisterValueChangedCallback(evt =>
            {
                var requestSeq = ++latestRequestSeq;
                DispatchCommand(
                    ct => _model.SetValueAsync(snapshot.Id, SignalValue.FromBool(evt.newValue), ct),
                    true,
                    isCurrent: () => requestSeq == latestRequestSeq
                );
            });
        }

        private void BuildSliderRow(SignalNodeSnapshot snapshot, SignalRange range)
        {
            if (!IsWithinFloatRange(range.Min) || !IsWithinFloatRange(range.Max))
            {
                BuildCustomRow(snapshot, snapshot.SupportsAction(SignalActions.Invoke), true);
                return;
            }

            var row = InstantiateRow(_uiFactory.SliderRowTemplate, snapshot);
            var slider = row.Q<Slider>("Slider")
                ?? throw new InvalidOperationException("Missing required Slider 'Slider' in slider row template.");
            var valueLabel = row.Q<Label>("Value")
                ?? throw new InvalidOperationException("Missing required Label 'Value' in slider row template.");

            var current = snapshot.Value.TryGetNumber(out var number) ? number : range.Min;
            slider.lowValue = (float)range.Min;
            slider.highValue = (float)range.Max;
            slider.SetValueWithoutNotify((float)ClampToRange(current, range));
            slider.SetEnabled(snapshot.IsEnabled);
            valueLabel.text = DebugPanelFormatter.FormatNodeValue(snapshot.Value);

            // ドラッグ中に行を作り直すと操作が途切れるため、スライダーだけは再描画せず値ラベルだけを追従させる
            var latestRequestSeq = 0;
            slider.RegisterValueChangedCallback(evt =>
            {
                var raw = (double)evt.newValue;
                if (double.IsNaN(raw) || double.IsInfinity(raw))
                {
                    return;
                }

                var snapped = SnapToRange(ClampToRange(raw, range), range);
                var requestSeq = ++latestRequestSeq;
                DispatchCommand(
                    ct => _model.SetValueAsync(snapshot.Id, SignalValue.FromNumber(snapped), ct),
                    false,
                    result =>
                    {
                        if (result.IsSuccess)
                        {
                            valueLabel.text = snapped.ToString("0.##", CultureInfo.InvariantCulture);
                        }
                    },
                    isCurrent: () => requestSeq == latestRequestSeq
                );
            });
        }

        private void BuildSelectRow(SignalNodeSnapshot snapshot, IReadOnlyList<string> options)
        {
            var row = InstantiateRow(_uiFactory.SelectRowTemplate, snapshot);
            var button = row.Q<Button>("SelectButton")
                ?? throw new InvalidOperationException(
                    "Missing required Button 'SelectButton' in select row template."
                );
            var current = DebugPanelFormatter.FormatNodeValue(snapshot.Value);
            button.name = "Button_" + current;
            button.text = current;
            button.clicked += () =>
            {
                var index = -1;
                for (var i = 0; i < options.Count; i++)
                {
                    if (string.Equals(options[i], current, StringComparison.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }

                var next = options[(index + 1) % options.Count];
                DispatchCommand(ct => _model.SetValueAsync(snapshot.Id, SignalValue.FromString(next), ct), true);
            };
            button.SetEnabled(snapshot.IsEnabled);
        }

        private void BuildInputRow(SignalNodeSnapshot snapshot)
        {
            var row = InstantiateRow(_uiFactory.InputRowTemplate, snapshot);
            var input = row.Q<TextField>("Input")
                ?? throw new InvalidOperationException("Missing required TextField 'Input' in input row template.");
            input.SetValueWithoutNotify(DebugPanelFormatter.FormatNodeValue(snapshot.Value));
            input.SetEnabled(snapshot.IsEnabled);
            var latestRequestSeq = 0;
            input.RegisterValueChangedCallback(evt =>
            {
                var requestSeq = ++latestRequestSeq;
                DispatchCommand(
                    ct => _model.SetValueAsync(snapshot.Id, SignalValue.FromString(evt.newValue), ct),
                    false,
                    isCurrent: () => requestSeq == latestRequestSeq
                );
            });
        }

        private void BuildCustomRow(SignalNodeSnapshot snapshot, bool canInvoke, bool canSetValue)
        {
            var row = InstantiateRow(_uiFactory.CustomRowTemplate, snapshot);
            var input = row.Q<TextField>("Input")
                ?? throw new InvalidOperationException("Missing required TextField 'Input' in custom row template.");
            var valueLabel = row.Q<Label>("Value")
                ?? throw new InvalidOperationException("Missing required Label 'Value' in custom row template.");
            var button = row.Q<Button>("Button_実行")
                ?? throw new InvalidOperationException("Missing required Button 'Button_実行' in custom row template.");

            if (canSetValue)
            {
                input.SetValueWithoutNotify(DebugPanelFormatter.FormatRawJson(snapshot.Value));
                input.SetEnabled(snapshot.IsEnabled);
                var latestRequestSeq = 0;
                input.RegisterValueChangedCallback(evt =>
                {
                    var requestSeq = ++latestRequestSeq;
                    ApplyCustomJson(snapshot.Id, evt.newValue, () => requestSeq == latestRequestSeq);
                });
                valueLabel.AddToClassList(HiddenClassName);
            }
            else if (!snapshot.Value.IsNone)
            {
                input.AddToClassList(HiddenClassName);
                valueLabel.text = DebugPanelFormatter.FormatNodeValue(snapshot.Value);
            }
            else
            {
                input.AddToClassList(HiddenClassName);
                valueLabel.AddToClassList(HiddenClassName);
            }

            if (canInvoke)
            {
                button.clicked += () => DispatchCommand(ct => _model.InvokeAsync(snapshot.Id, ct), true);
                button.SetEnabled(snapshot.IsEnabled);
            }
            else if (snapshot.SupportsAction(SignalActions.Close))
            {
                button.clicked += () => DispatchCommand(ct => _model.CloseAsync(snapshot.Id, ct), true);
                button.SetEnabled(snapshot.IsEnabled);
            }
            else
            {
                button.AddToClassList(HiddenClassName);
            }
        }

        private void ApplyCustomJson(string id, string rawJson, Func<bool> isCurrent)
        {
            if (_disposeToken.IsCancellationRequested)
            {
                return;
            }

            SignalValue parsed;
            try
            {
                using var document = JsonDocument.Parse(rawJson);
                parsed = SignalValue.FromJsonElement(document.RootElement);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                var failed = new SignalCommandResult(
                    "ui-invalid",
                    SignalCommand.SetValue(id, SignalValue.None),
                    SignalResult.Rejected("InvalidValue", ex.Message),
                    0,
                    DateTimeOffset.UtcNow
                );
                ApplyCompletedResult(failed, false, _renderGeneration, null, isCurrent);
                return;
            }

            DispatchCommand(ct => _model.SetValueAsync(id, parsed, ct), false, isCurrent: isCurrent);
        }

        private void DispatchCommand(
            Func<CancellationToken, Task<SignalCommandResult>> commandFactory,
            bool refreshAfter,
            Action<SignalCommandResult>? onCompleted = null,
            Func<bool>? isCurrent = null
        )
        {
            if (_disposeToken.IsCancellationRequested)
            {
                return;
            }

            var generation = _renderGeneration;
            Task<SignalCommandResult> task;
            try
            {
                task = commandFactory(_disposeToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogException(ex);
                return;
            }

            if (task.IsCompleted)
            {
                if (task.Status == TaskStatus.RanToCompletion)
                {
                    ApplyCompletedResult(task.Result, refreshAfter, generation, onCompleted, isCurrent);
                }
                else if (task.IsFaulted && task.Exception is not null)
                {
                    UnityEngine.Debug.LogException(task.Exception.GetBaseException());
                }

                return;
            }

            ObserveCommandAsync(task, refreshAfter, generation, onCompleted, isCurrent);
        }

        private async void ObserveCommandAsync(
            Task<SignalCommandResult> task,
            bool refreshAfter,
            int generation,
            Action<SignalCommandResult>? onCompleted,
            Func<bool>? isCurrent
        )
        {
            try
            {
                var result = await task;
                ApplyCompletedResult(result, refreshAfter, generation, onCompleted, isCurrent);
            }
            catch (OperationCanceledException)
            {
                // 破棄やキャンセルによる中断は正常終了扱い
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogException(ex);
            }
        }

        private void ApplyCompletedResult(
            SignalCommandResult result,
            bool refreshAfter,
            int generation,
            Action<SignalCommandResult>? onCompleted,
            Func<bool>? isCurrent
        )
        {
            if (_disposeToken.IsCancellationRequested || generation != _renderGeneration)
            {
                return;
            }

            if (isCurrent is not null && !isCurrent())
            {
                return;
            }

            try
            {
                _applyResult(result, refreshAfter);
                onCompleted?.Invoke(result);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogException(ex);
            }
        }

        private static bool IsWithinFloatRange(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value) && value >= -float.MaxValue && value <= float.MaxValue;

        private static double ClampToRange(double value, SignalRange range)
        {
            if (value < range.Min)
            {
                return range.Min;
            }

            if (value > range.Max)
            {
                return range.Max;
            }

            return value;
        }

        private static double SnapToRange(double value, SignalRange range)
        {
            if (!range.Step.HasValue || range.Step.Value <= 0d)
            {
                return value;
            }

            var steps = Math.Round((value - range.Min) / range.Step.Value);
            var snapped = range.Min + (steps * range.Step.Value);
            return ClampToRange(snapped, range);
        }
    }
}

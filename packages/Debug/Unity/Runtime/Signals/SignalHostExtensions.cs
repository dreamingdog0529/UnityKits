using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    public static class SignalHostExtensions
    {
        public static IDisposable RegisterSection(this SignalHost host, string name, Func<JsonElement> capture)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.RegisterSection(SignalSection.Create(name, capture));
        }

        public static IDisposable RegisterSection<T>(
            this SignalHost host,
            string name,
            Func<T> capture,
            JsonSerializerOptions? options = null
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.RegisterSection(SignalSection.Create(name, capture, options));
        }

        public static IDisposable RegisterButton(
            this SignalHost host,
            string id,
            Action onInvoke,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.RegisterNode(SignalNode.Button(id, onInvoke, label, isEnabled, parentId));
        }

        public static IDisposable RegisterToggle(
            this SignalHost host,
            string id,
            Func<bool> getter,
            Action<bool> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.RegisterNode(SignalNode.Toggle(id, getter, setter, label, isEnabled, parentId));
        }

        public static IDisposable RegisterSlider(
            this SignalHost host,
            string id,
            double min,
            double max,
            Func<double> getter,
            Action<double> setter,
            double? step = null,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.RegisterNode(SignalNode.Slider(id, min, max, getter, setter, step, label, isEnabled, parentId));
        }

        public static IDisposable RegisterSelect(
            this SignalHost host,
            string id,
            IReadOnlyList<string> options,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.RegisterNode(SignalNode.Select(id, options, getter, setter, label, isEnabled, parentId));
        }

        public static IDisposable RegisterInput(
            this SignalHost host,
            string id,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.RegisterNode(SignalNode.Input(id, getter, setter, label, isEnabled, parentId));
        }

        public static IDisposable RegisterDialog(
            this SignalHost host,
            string id,
            Action onClose,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.RegisterNode(SignalNode.Dialog(id, onClose, label, isEnabled, parentId));
        }

        public static SignalCommandResult Invoke(this SignalHost host, string nodeId)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.Execute(SignalCommand.Invoke(nodeId));
        }

        public static SignalCommandResult SetValue(this SignalHost host, string nodeId, SignalValue value)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.Execute(SignalCommand.SetValue(nodeId, value));
        }

        public static SignalCommandResult SetValue(this SignalHost host, string nodeId, bool value) =>
            SetValue(host, nodeId, SignalValue.FromBool(value));

        public static SignalCommandResult SetValue(this SignalHost host, string nodeId, double value) =>
            SetValue(host, nodeId, SignalValue.FromNumber(value));

        public static SignalCommandResult SetValue(this SignalHost host, string nodeId, string? value) =>
            SetValue(host, nodeId, SignalValue.FromString(value));

        public static SignalCommandResult Close(this SignalHost host, string nodeId)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.Execute(SignalCommand.Close(nodeId));
        }

        public static Task<SignalCommandResult> InvokeAsync(
            this SignalHost host,
            string nodeId,
            CancellationToken cancellationToken = default
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.Invoke(nodeId), cancellationToken);
        }

        public static Task<SignalCommandResult> SetValueAsync(
            this SignalHost host,
            string nodeId,
            SignalValue value,
            CancellationToken cancellationToken = default
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.SetValue(nodeId, value), cancellationToken);
        }

        public static Task<SignalCommandResult> SetValueAsync(
            this SignalHost host,
            string nodeId,
            bool value,
            CancellationToken cancellationToken = default
        ) => SetValueAsync(host, nodeId, SignalValue.FromBool(value), cancellationToken);

        public static Task<SignalCommandResult> SetValueAsync(
            this SignalHost host,
            string nodeId,
            double value,
            CancellationToken cancellationToken = default
        ) => SetValueAsync(host, nodeId, SignalValue.FromNumber(value), cancellationToken);

        public static Task<SignalCommandResult> SetValueAsync(
            this SignalHost host,
            string nodeId,
            string? value,
            CancellationToken cancellationToken = default
        ) => SetValueAsync(host, nodeId, SignalValue.FromString(value), cancellationToken);

        public static Task<SignalCommandResult> CloseAsync(
            this SignalHost host,
            string nodeId,
            CancellationToken cancellationToken = default
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.Close(nodeId), cancellationToken);
        }
    }
}

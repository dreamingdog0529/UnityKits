using System;
using System.Buffers;
using System.Text.Json;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;

namespace UnityKits.Navigation.Debug
{
    public static class NavigationDebugExtensions
    {
        public static IDisposable BindDebug(
            this ISceneNavigator navigator,
            SignalHost host,
            string sectionName = "navigation",
            string controlPrefix = "navigation"
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));
            if (host is null)
                throw new ArgumentNullException(nameof(host));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            var normalizedSection = sectionName.Trim();
            var normalizedPrefix = controlPrefix.Trim();

            return host.Scope()
                .AddSection(normalizedSection, () => BuildSceneSnapshot(navigator))
                .AddButton(
                    $"{normalizedPrefix}.back",
                    () => FireAndForget(navigator.TryGoBackAsync),
                    label: "Go Back",
                    isEnabled: () => !navigator.IsTransitioning
                )
                .AddButton(
                    $"{normalizedPrefix}.pop",
                    () => FireAndForget(navigator.TryPopAsync),
                    label: "Pop Scene",
                    isEnabled: () => navigator.CanGoBack && !navigator.IsTransitioning
                )
                .Build();
        }

        public static IDisposable BindDebug(
            this IScreenNavigator navigator,
            SignalHost host,
            string sectionName = "navigation.screens",
            string controlPrefix = "navigation.screens"
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));
            if (host is null)
                throw new ArgumentNullException(nameof(host));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            var normalizedSection = sectionName.Trim();
            var normalizedPrefix = controlPrefix.Trim();

            return host.Scope()
                .AddSection(normalizedSection, () => BuildScreenSnapshot(navigator))
                .AddButton(
                    $"{normalizedPrefix}.back",
                    () => FireAndForget(navigator.TryGoBackAsync),
                    label: "Screen Back",
                    isEnabled: () => !navigator.IsTransitioning
                )
                .AddButton(
                    $"{normalizedPrefix}.pop",
                    () => FireAndForget(navigator.TryPopAsync),
                    label: "Pop Screen",
                    isEnabled: () => navigator.CanGoBack && !navigator.IsTransitioning
                )
                .Build();
        }

        private static JsonElement BuildSceneSnapshot(ISceneNavigator navigator)
        {
            var stack = navigator.Stack;
            var stackCount = stack.Count;

            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("count", stackCount);
                writer.WriteBoolean("canGoBack", navigator.CanGoBack);
                if (stackCount > 0)
                {
                    writer.WriteString("currentScene", stack[stackCount - 1].Name);
                }
                else
                {
                    writer.WriteNull("currentScene");
                }

                writer.WriteStartArray("stack");
                for (var i = 0; i < stackCount; i++)
                {
                    writer.WriteStringValue(stack[i].Name);
                }

                writer.WriteEndArray();
                writer.WriteBoolean("isTransitioning", navigator.IsTransitioning);
                writer.WriteNumber("transitionProgress", navigator.TransitionProgress);
                writer.WriteEndObject();
            }

            using var document = JsonDocument.Parse(buffer.WrittenMemory);
            return document.RootElement.Clone();
        }

        private static JsonElement BuildScreenSnapshot(IScreenNavigator navigator)
        {
            var stack = navigator.Stack;
            var stackCount = stack.Count;

            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("count", stackCount);
                writer.WriteBoolean("canGoBack", navigator.CanGoBack);
                if (stackCount > 0)
                {
                    writer.WriteString("currentScreen", stack[stackCount - 1].GetType().Name);
                }
                else
                {
                    writer.WriteNull("currentScreen");
                }

                writer.WriteStartArray("stack");
                for (var i = 0; i < stackCount; i++)
                {
                    writer.WriteStringValue(stack[i].GetType().Name);
                }

                writer.WriteEndArray();
                writer.WriteBoolean("isTransitioning", navigator.IsTransitioning);
                writer.WriteEndObject();
            }

            using var document = JsonDocument.Parse(buffer.WrittenMemory);
            return document.RootElement.Clone();
        }

        private static void FireAndForget(Func<System.Threading.CancellationToken, ValueTask<bool>> action)
        {
            ValueTask<bool> task;
            try
            {
                task = action(default);
            }
            catch
            {
                return;
            }

            if (task.IsCompletedSuccessfully)
            {
                _ = task.Result;
                return;
            }

            _ = ObserveAsync(task);
        }

        private static async Task ObserveAsync(ValueTask<bool> task)
        {
            try
            {
                await task;
            }
            catch { }
        }
    }
}

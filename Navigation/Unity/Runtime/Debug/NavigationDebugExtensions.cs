using System;
using System.Text.Json;
using System.Threading.Tasks;
using UnityKits.Debug;

namespace UnityKits.Navigation.Debug
{
    public static class NavigationDebugExtensions
    {
        private const int MinimumEntriesForBack = 2;

        public static IDisposable BindDebug(
            this ISceneNavigator navigator,
            DebugHub hub,
            string sectionName = "navigation",
            string controlPrefix = "navigation"
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            var normalizedSection = sectionName.Trim();
            var normalizedPrefix = controlPrefix.Trim();

            return hub.Scope()
                .AddSection(normalizedSection, () =>
                {
                    var stack = navigator.Stack;
                    var stackCount = stack.Count;
                    var stackNames = new string[stackCount];
                    for (var i = 0; i < stackCount; i++)
                    {
                        stackNames[i] = stack[i].Name;
                    }

                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            count = stackCount,
                            canGoBack = stackCount >= MinimumEntriesForBack,
                            currentScene = stackCount > 0 ? stackNames[stackCount - 1] : null,
                            stack = stackNames,
                            isTransitioning = navigator.IsTransitioning,
                            transitionProgress = navigator.TransitionProgress,
                        }
                    );
                })
                .AddButton(
                    $"{normalizedPrefix}.back",
                    () => FireAndForget(navigator.TryGoBackAsync),
                    label: "Go Back",
                    isInteractable: () => !navigator.IsTransitioning
                )
                .AddButton(
                    $"{normalizedPrefix}.pop",
                    () => FireAndForget(navigator.TryPopAsync),
                    label: "Pop Scene",
                    isInteractable: () => navigator.CanGoBack && !navigator.IsTransitioning
                )
                .Build();
        }

        public static IDisposable BindDebug(
            this IScreenNavigator navigator,
            DebugHub hub,
            string sectionName = "navigation.screens",
            string controlPrefix = "navigation.screens"
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            var normalizedSection = sectionName.Trim();
            var normalizedPrefix = controlPrefix.Trim();

            return hub.Scope()
                .AddSection(normalizedSection, () =>
                {
                    var stack = navigator.Stack;
                    var stackCount = stack.Count;
                    var stackNames = new string[stackCount];
                    for (var i = 0; i < stackCount; i++)
                    {
                        stackNames[i] = stack[i].GetType().Name;
                    }

                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            count = stackCount,
                            canGoBack = stackCount >= MinimumEntriesForBack,
                            currentScreen = stackCount > 0 ? stackNames[stackCount - 1] : null,
                            stack = stackNames,
                            isTransitioning = navigator.IsTransitioning,
                        }
                    );
                })
                .AddButton(
                    $"{normalizedPrefix}.back",
                    () => FireAndForget(navigator.TryGoBackAsync),
                    label: "Screen Back",
                    isInteractable: () => !navigator.IsTransitioning
                )
                .AddButton(
                    $"{normalizedPrefix}.pop",
                    () => FireAndForget(navigator.TryPopAsync),
                    label: "Pop Screen",
                    isInteractable: () => navigator.CanGoBack && !navigator.IsTransitioning
                )
                .Build();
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
                // デバッグ操作の同期例外でハブ実行を落とさない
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
            catch
            {
                // デバッグ操作の非同期例外を未観測タスクとして落とさない
            }
        }
    }
}

using System;
using System.Text.Json;
using System.Threading.Tasks;
using UnityKits.Debug;

namespace UnityKits.Navigation.Debug
{
    public static class NavigationDebugExtensions
    {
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

            return hub.Scope()
                .AddSection(sectionName, () =>
                {
                    var stack = navigator.Stack;
                    var stackNames = new string[stack.Count];
                    for (var i = 0; i < stack.Count; i++)
                    {
                        stackNames[i] = stack[i].Name;
                    }

                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            count = navigator.Count,
                            canGoBack = navigator.CanGoBack,
                            currentScene = navigator.Current?.Name,
                            stack = stackNames,
                            isTransitioning = navigator.IsTransitioning,
                            transitionProgress = navigator.TransitionProgress,
                        }
                    );
                })
                .AddButton(
                    $"{controlPrefix}.back",
                    () => FireAndForget(navigator.TryGoBackAsync()),
                    label: "Go Back",
                    isInteractable: () => !navigator.IsTransitioning
                )
                .AddButton(
                    $"{controlPrefix}.pop",
                    () => FireAndForget(navigator.TryPopAsync()),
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

            return hub.Scope()
                .AddSection(sectionName, () =>
                {
                    var stack = navigator.Stack;
                    var stackNames = new string[stack.Count];
                    for (var i = 0; i < stack.Count; i++)
                    {
                        stackNames[i] = stack[i].GetType().Name;
                    }

                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            count = navigator.Count,
                            canGoBack = navigator.CanGoBack,
                            currentScreen = navigator.Current?.GetType().Name,
                            stack = stackNames,
                            isTransitioning = navigator.IsTransitioning,
                        }
                    );
                })
                .AddButton(
                    $"{controlPrefix}.back",
                    () => FireAndForget(navigator.TryGoBackAsync()),
                    label: "Screen Back",
                    isInteractable: () => !navigator.IsTransitioning
                )
                .AddButton(
                    $"{controlPrefix}.pop",
                    () => FireAndForget(navigator.TryPopAsync()),
                    label: "Pop Screen",
                    isInteractable: () => navigator.CanGoBack && !navigator.IsTransitioning
                )
                .Build();
        }

        private static void FireAndForget(ValueTask<bool> task)
        {
            if (task.IsCompleted)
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

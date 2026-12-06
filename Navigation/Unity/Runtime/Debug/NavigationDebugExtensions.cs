using System;
using System.Text.Json;
using Cysharp.Threading.Tasks;
using UnityKits.Debug;

namespace UnityKits.Navigation.Debug
{
    public static class NavigationDebugExtensions
    {
        public static IDisposable BindDebug(this ISceneNavigator navigator, DebugHub hub, string sectionName = "navigation", string controlPrefix = "navigation")
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));
            if (string.IsNullOrWhiteSpace(sectionName))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            if (string.IsNullOrWhiteSpace(controlPrefix))
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

            return hub.Register(new NavigationDebugSection(navigator, sectionName), new DebugButton($"{controlPrefix}.back", () => navigator.TryGoBackAsync().Forget(), label: "Go Back", isInteractable: () => !navigator.IsTransitioning.CurrentValue), new DebugButton($"{controlPrefix}.pop", () => navigator.TryPopAsync().Forget(), label: "Pop Scene", isInteractable: () => navigator.CanGoBack && !navigator.IsTransitioning.CurrentValue));
        }

        private sealed class NavigationDebugSection : IDebugSection
        {
            private readonly ISceneNavigator _navigator;

            public NavigationDebugSection(ISceneNavigator navigator, string name)
            {
                _navigator = navigator;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var stack = _navigator.Stack;
                var stackNames = new string[stack.Count];
                for (var i = 0; i < stack.Count; i++)
                {
                    stackNames[i] = stack[i].Name;
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        count = _navigator.Count,
                        canGoBack = _navigator.CanGoBack,
                        currentScene = _navigator.Current?.Name,
                        stack = stackNames,
                        isTransitioning = _navigator.IsTransitioning.CurrentValue,
                        transitionProgress = _navigator.TransitionProgress.CurrentValue,
                    }
                );
            }
        }
    }
}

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

            return hub.Register(new NavigationDebugSection(navigator, sectionName), new DebugButton($"{controlPrefix}.back", () => navigator.HandleBackInputAsync().Forget(), label: "Handle Back Input", isInteractable: () => !navigator.IsTransitioning.CurrentValue), new DebugButton($"{controlPrefix}.pop", () => navigator.TryPopAsync().Forget(), label: "Pop Scene", isInteractable: () => navigator.Depth > 1 && !navigator.IsTransitioning.CurrentValue));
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
                var history = _navigator.History;
                var historyNames = new string[history.Count];
                for (var i = 0; i < history.Count; i++)
                {
                    historyNames[i] = history[i].Name;
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        depth = _navigator.Depth,
                        currentScene = _navigator.Current?.Name,
                        history = historyNames,
                        isTransitioning = _navigator.IsTransitioning.CurrentValue,
                        transitionProgress = _navigator.TransitionProgress.CurrentValue,
                    }
                );
            }
        }
    }
}

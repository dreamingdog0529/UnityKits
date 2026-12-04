using System;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    internal sealed class SceneEntry
    {
        private IInstaller _paramInstaller = NoopInstaller.Instance;

        public SceneReference Scene { get; }

        public IInstaller ParamInstaller
        {
            get => _paramInstaller;
            set => _paramInstaller = value ?? NoopInstaller.Instance;
        }

        public object? CapturedState { get; set; }

        public ILoadedScene? LoadedHandle { get; set; }

        public SceneEntry(SceneReference scene, IInstaller? paramInstaller)
        {
            Scene = scene ?? throw new ArgumentNullException(nameof(scene));
            ParamInstaller = paramInstaller!;
        }

        private sealed class NoopInstaller : IInstaller
        {
            public static readonly NoopInstaller Instance = new();

            public void Install(IContainerBuilder builder) { }
        }
    }
}

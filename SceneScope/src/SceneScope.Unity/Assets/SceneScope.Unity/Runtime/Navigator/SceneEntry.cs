using System;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    internal sealed class SceneEntry
    {
        public SceneReference Scene { get; }

        IInstaller _paramInstaller;

        public IInstaller ParamInstaller
        {
            get => _paramInstaller;
            set => _paramInstaller = value ?? NoopInstaller.Instance;
        }

        public object Param { get; set; }

        public object CapturedState { get; set; }

        public ILoadedScene LoadedHandle { get; set; }

        public SceneEntry(SceneReference scene, IInstaller paramInstaller, object param)
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            Scene = scene;
            ParamInstaller = paramInstaller;
            Param = param;
        }

        sealed class NoopInstaller : IInstaller
        {
            public static readonly NoopInstaller Instance = new();

            public void Install(IContainerBuilder builder) { }
        }
    }
}

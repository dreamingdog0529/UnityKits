using System;
using System.Collections.Generic;
using Godot;
using UnityKits.Navigation;
using UnityKits.Navigation.Godot;

namespace UnityKits.SandboxGodot
{
    public sealed partial class NavSandboxSceneContentNode : Control, IGodotSceneContent
    {
        public SceneHandler? Handler { get; set; }

        public IScreenNavigator? ScreenNavigator { get; set; }

        public List<IAsyncDisposable> Cleanups { get; } = [];

        IReadOnlyList<IAsyncDisposable> IGodotSceneContent.AsyncCleanups => Cleanups;
    }
}

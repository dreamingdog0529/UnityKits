using System;
using System.Collections.Generic;

namespace UnityKits.Navigation.Unity
{
    public interface IUnitySceneContent
    {
        SceneHandler? Handler { get; }

        IScreenNavigator? ScreenNavigator { get; }

        IReadOnlyList<IAsyncDisposable> AsyncCleanups { get; }
    }
}

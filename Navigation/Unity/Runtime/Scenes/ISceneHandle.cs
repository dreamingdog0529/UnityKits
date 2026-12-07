using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace UnityKits.Navigation
{
    public interface ISceneHandle : IAsyncDisposable
    {
        string Name { get; }

        bool IsUnloaded { get; }

        SceneHandler? Handler { get; }

        IScreenNavigator? ScreenNavigator { get; }

        IReadOnlyList<IAsyncDisposable> AsyncCleanups { get; }

        void Activate();

        ValueTask UnloadAsync();
    }
}

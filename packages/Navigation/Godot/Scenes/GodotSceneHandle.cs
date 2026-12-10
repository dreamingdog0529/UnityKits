using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnityKits.Navigation.Godot
{
    /// <summary>
    /// Godot のサブシーンルート <see cref="Node"/> をラップする <see cref="ISceneHandle"/> 実装です。
    /// </summary>
    public sealed class GodotSceneHandle : ISceneHandle
    {
        private const int StateActive = 0;
        private const int StateUnloading = 1;
        private const int StateUnloaded = 2;

        private readonly object _unloadGate = new();
        private readonly Func<ValueTask> _unloadAsync;
        private readonly Func<Node, IGodotSceneContent?>? _contentResolver;
        private IGodotSceneContent? _content;
        private bool _contentResolved;
        private int _state = StateActive;
        private Task? _inFlightUnload;

        /// <summary>
        /// シーンルートノードとアンロード処理を指定してハンドルを生成します。
        /// </summary>
        /// <param name="rootNode">インスタンス化されたシーンのルートノード。</param>
        /// <param name="unloadAsync">アンロード時に実行する非同期解放処理。</param>
        /// <param name="contentResolver">ノードから <see cref="IGodotSceneContent"/> を解決する任意のデリゲート。</param>
        /// <param name="name">ハンドル識別名。省略時は <paramref name="rootNode"/> の名前を使用します。</param>
        public GodotSceneHandle(
            Node rootNode,
            Func<ValueTask> unloadAsync,
            Func<Node, IGodotSceneContent?>? contentResolver = null,
            string? name = null
        )
        {
            ArgumentNullException.ThrowIfNull(rootNode);
            ArgumentNullException.ThrowIfNull(unloadAsync);

            RootNode = rootNode;
            _unloadAsync = unloadAsync;
            _contentResolver = contentResolver;
            Name =
                !string.IsNullOrWhiteSpace(name) ? name
                : GodotObject.IsInstanceValid(rootNode) ? rootNode.Name.ToString()
                : string.Empty;
        }

        /// <summary>
        /// シーンのルートノードを取得します。
        /// </summary>
        public Node RootNode { get; }

        /// <inheritdoc />
        public string Name { get; }

        /// <inheritdoc />
        public bool IsUnloaded => Volatile.Read(ref _state) == StateUnloaded;

        /// <inheritdoc />
        public SceneHandler? Handler => ResolveContent()?.Handler;

        /// <inheritdoc />
        public IScreenNavigator? ScreenNavigator => ResolveContent()?.ScreenNavigator;

        /// <inheritdoc />
        public IReadOnlyList<IAsyncDisposable> AsyncCleanups =>
            ResolveContent()?.AsyncCleanups ?? Array.Empty<IAsyncDisposable>();

        /// <inheritdoc />
        public void Activate()
        {
            if (!GodotObject.IsInstanceValid(RootNode) || RootNode.IsQueuedForDeletion())
            {
                return;
            }

            if (RootNode is CanvasItem canvasItem)
            {
                canvasItem.Visible = true;
            }
        }

        /// <inheritdoc />
        public ValueTask UnloadAsync()
        {
            TaskCompletionSource<bool> tcs;
            lock (_unloadGate)
            {
                if (_state == StateUnloaded)
                {
                    return default;
                }

                if (_state == StateUnloading && _inFlightUnload is not null)
                {
                    return new ValueTask(_inFlightUnload);
                }

                tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref _state, StateUnloading);
                _inFlightUnload = tcs.Task;
            }

            _ = RunUnloadAsync(tcs);
            return new ValueTask(tcs.Task);
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync() => UnloadAsync();

        private async Task RunUnloadAsync(TaskCompletionSource<bool> tcs)
        {
            try
            {
                await _unloadAsync();
                lock (_unloadGate)
                {
                    Volatile.Write(ref _state, StateUnloaded);
                    _inFlightUnload = null;
                }

                tcs.TrySetResult(true);
            }
            catch (OperationCanceledException ex)
            {
                lock (_unloadGate)
                {
                    Volatile.Write(ref _state, StateActive);
                    _inFlightUnload = null;
                }

                tcs.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                lock (_unloadGate)
                {
                    Volatile.Write(ref _state, StateActive);
                    _inFlightUnload = null;
                }

                tcs.TrySetException(ex);
            }
        }

        private IGodotSceneContent? ResolveContent()
        {
            if (!GodotObject.IsInstanceValid(RootNode) || RootNode.IsQueuedForDeletion())
            {
                return null;
            }

            if (_contentResolved)
            {
                if (
                    _content is GodotObject godotObj
                    && (!GodotObject.IsInstanceValid(godotObj) || (godotObj is Node n && n.IsQueuedForDeletion()))
                )
                {
                    return null;
                }

                return _content;
            }

            if (_contentResolver is not null)
            {
                _content = _contentResolver(RootNode);
            }
            else if (RootNode is IGodotSceneContent rootContent)
            {
                _content = rootContent;
            }
            else
            {
                var childCount = RootNode.GetChildCount();
                for (var i = 0; i < childCount; i++)
                {
                    if (RootNode.GetChild(i) is IGodotSceneContent childContent)
                    {
                        _content = childContent;
                        break;
                    }
                }
            }

            _contentResolved = true;
            return _content;
        }
    }
}

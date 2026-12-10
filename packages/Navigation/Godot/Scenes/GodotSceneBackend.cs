using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnityKits.Navigation.Godot
{
    /// <summary>
    /// 指定されたコンテナ <see cref="Node"/> 配下に <see cref="PackedSceneSource"/> をロード・アタッチする <see cref="ISceneBackend"/> 実装です。
    /// </summary>
    /// <remarks>
    /// Godot の <see cref="PackedScene"/> モデルでは Unity の <c>LocalPhysicsMode</c> に相当する自動物理空間生成が存在しないため、
    /// <see cref="SceneLoadOptions.PhysicsMode"/> は参照せず無視します。
    /// </remarks>
    public sealed class GodotSceneBackend : ISceneBackend
    {
        private readonly Node _container;
        private readonly Func<Node, IGodotSceneContent?>? _contentResolver;

        /// <summary>
        /// シーンを子要素として追加する親コンテナノードを指定してバックエンドを生成します。
        /// </summary>
        /// <param name="container">ロードしたサブシーンを <see cref="Node.AddChild"/> で追加するコンテナノード。</param>
        /// <param name="contentResolver">ルートノードから <see cref="IGodotSceneContent"/> を解決する任意のデリゲート。</param>
        public GodotSceneBackend(Node container, Func<Node, IGodotSceneContent?>? contentResolver = null)
        {
            ArgumentNullException.ThrowIfNull(container);
            ObjectDisposedException.ThrowIf(!IsAlive(container), container);

            _container = container;
            _contentResolver = contentResolver;
        }

        /// <summary>
        /// シーンをアタッチするコンテナノードを取得します。
        /// </summary>
        public Node Container => _container;

        /// <inheritdoc />
        public async ValueTask<ISceneHandle> LoadAsync(
            SceneSource source,
            SceneLoadRequest request,
            IProgress<float>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            ArgumentNullException.ThrowIfNull(source);
            if (source is not PackedSceneSource packedSource)
            {
                throw new ArgumentException(
                    $"Scene source '{source.GetType().Name}' must be {nameof(PackedSceneSource)} to be loaded by {nameof(GodotSceneBackend)}.",
                    nameof(source)
                );
            }

            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(!IsAlive(_container), _container);

            var packedScene = await ResolvePackedSceneAsync(packedSource, progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(!IsAlive(_container), _container);

            var instance = packedScene.Instantiate();
            if (instance is null)
            {
                throw new SceneLoadException($"Failed to instantiate packed scene '{packedSource.Name}'.");
            }

            try
            {
                if (instance is CanvasItem canvasItem)
                {
                    canvasItem.Visible = false;
                }

                _container.AddChild(instance);
                if (!ReferenceEquals(instance.GetParent(), _container))
                {
                    throw new SceneLoadException(
                        $"Failed to attach scene '{packedSource.Name}' to container '{_container.Name}'."
                    );
                }
            }
            catch
            {
                if (GodotObject.IsInstanceValid(instance) && !instance.IsQueuedForDeletion())
                {
                    instance.GetParent()?.RemoveChild(instance);
                    instance.QueueFree();
                }

                throw;
            }

            return new GodotSceneHandle(instance, () => UnloadNodeAsync(instance), _contentResolver, packedSource.Name);
        }

        private async ValueTask<PackedScene> ResolvePackedSceneAsync(
            PackedSceneSource source,
            IProgress<float>? progress,
            CancellationToken cancellationToken
        )
        {
            if (source.PackedScene is not null)
            {
                ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(source.PackedScene), source.PackedScene);
                ReportProgressSafe(progress, 1f);
                return source.PackedScene;
            }

            var scenePath = source.ScenePath!;
            if (!ResourceLoader.Exists(scenePath))
            {
                throw new SceneLoadException($"PackedScene resource '{scenePath}' was not found.");
            }

            if (!_container.IsInsideTree())
            {
                throw new InvalidOperationException(
                    $"Container node '{_container.Name}' must be inside a SceneTree to load '{scenePath}' asynchronously."
                );
            }

            var tree = _container.GetTree();
            var requestError = ResourceLoader.LoadThreadedRequest(scenePath, nameof(PackedScene), useSubThreads: false);
            if (requestError != Error.Ok)
            {
                throw new SceneLoadException(
                    $"Failed to begin loading PackedScene '{scenePath}' (error: {requestError})."
                );
            }

            using var progressArray = new global::Godot.Collections.Array();
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(!IsAlive(_container), _container);
                ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(tree), tree);

                var status = ResourceLoader.LoadThreadedGetStatus(scenePath, progressArray);
                switch (status)
                {
                    case ResourceLoader.ThreadLoadStatus.InProgress:
                        if (progressArray.Count > 0)
                        {
                            ReportProgressSafe(progress, (float)progressArray[0].AsDouble());
                        }

                        await AwaitProcessFrameAsync(tree, cancellationToken);
                        break;

                    case ResourceLoader.ThreadLoadStatus.Loaded:
                        ReportProgressSafe(progress, 1f);
                        var loaded = ResourceLoader.LoadThreadedGet(scenePath);
                        if (loaded is not PackedScene packedScene)
                        {
                            throw new SceneLoadException(
                                $"Resource '{scenePath}' did not load as a {nameof(PackedScene)}."
                            );
                        }

                        return packedScene;

                    default:
                        throw new SceneLoadException($"Failed to load PackedScene '{scenePath}' (status: {status}).");
                }
            }
        }

        private async Task AwaitProcessFrameAsync(SceneTree tree, CancellationToken cancellationToken)
        {
            var signalTask = AwaitSignalCoreAsync(_container.ToSignal(tree, SceneTree.SignalName.ProcessFrame));
            if (!cancellationToken.CanBeCanceled)
            {
                await signalTask;
                return;
            }

            try
            {
                await signalTask.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                _ = signalTask.ContinueWith(
                    static t => _ = t.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default
                );
                throw;
            }
        }

        private static async Task AwaitSignalCoreAsync(SignalAwaiter signalAwaiter)
        {
            await signalAwaiter;
        }

        private static ValueTask UnloadNodeAsync(Node instance)
        {
            if (GodotObject.IsInstanceValid(instance) && !instance.IsQueuedForDeletion())
            {
                instance.GetParent()?.RemoveChild(instance);
                instance.QueueFree();
            }

            return default;
        }

        private static bool IsAlive(Node? node) =>
            node is not null && GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion();

        private static void ReportProgressSafe(IProgress<float>? progress, float value)
        {
            if (progress is null)
            {
                return;
            }

            try
            {
                progress.Report(value);
            }
            catch
            {
                // 進捗報告の例外でロード本体を妨げない
            }
        }
    }
}

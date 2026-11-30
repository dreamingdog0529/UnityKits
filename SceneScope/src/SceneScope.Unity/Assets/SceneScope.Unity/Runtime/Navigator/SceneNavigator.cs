using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// <see cref="ISceneNavigator"/> の実装です。ふつうはアプリのルートの LifetimeScope に
    /// 1つ登録して、アプリが終わるまでずっと置いておきます。
    ///
    /// レイヤー（既定では <see cref="SceneLayer.Screen"/> と <see cref="SceneLayer.Overlay"/>）は
    /// それぞれ独立したスタックを持ちますが、Push / Pop / Replace / ResetTo は、全レイヤーで
    /// 共有する1つの <see cref="_gate"/> で順番に並べています。シーンのロード中、本番用の
    /// ローダー（<see cref="EnqueueScopeSceneLoader"/>）は
    /// <see cref="LifetimeScope.EnqueueParent"/> と <see cref="LifetimeScope.Enqueue"/> を使って、
    /// 静的なスタック経由で親とパラメータを次に Awake する LifetimeScope へ渡します。この仕組みは
    /// 「どのシーンのものか」「誰が呼んだか」を一切区別しません。そのため、2つ以上のシーンの
    /// ロードで Awake のタイミングが重なると、渡す相手を取り違えることがあります（VContainer
    /// 公式の Issue #319 で報告されている問題と同じ種類のものです）。
    ///
    /// <b>この <see cref="_gate"/> を1つだけにして、どのロードも必ずこのゲートを通すことが、
    /// レイヤーを増やしても取り違えを防げる唯一の保証です。</b> レイヤーを足したり機能を
    /// 増やしたりするときも、この決めごと（全ロードが単一のゲートを通ること）は壊さないで
    /// ください。なお、これは「待ち時間の外で、関係ない LifetimeScope が Instantiate されない」
    /// こと（つまり、どのシーンのロードもこの Navigator を通ること）を前提にしています。
    /// この制約は VContainer の公式パターン自体に由来するもので、このクラスの実装では
    /// 避けようがありません。
    /// </summary>
    public sealed class SceneNavigator : ISceneNavigator, IDisposable
    {
        readonly ISceneLoader _loader;
        readonly SemaphoreSlim _gate = new(1, 1);

        // ライフサイクルコールバック（Enter / Exit / 状態の保存）を呼んでいる間だけ、
        // その呼び出しの流れ（await の連鎖）の中でのみ true になります。コールバックの
        // 中から遷移を始めると、外側がゲートを持ったままコールバックの完了を待ち、
        // 内側がゲートを待つため止まってしまいます。その再入を検出して明示的な例外に
        // するための印です。遷移全体ではなくコールバックの区間だけに立てるので、
        // 通常の並行呼び出しは影響を受けず、今までどおりゲートで順番待ちをします。
        readonly AsyncLocal<bool> _operationInProgress = new();
        readonly AsyncReactiveProperty<bool> _isTransitioningState = new(false);
        readonly AsyncReactiveProperty<float> _transitionProgressState = new(0f);
        readonly TransitionProgressSink _progressSink;
        SceneLayer? _transitioningLayer;
        readonly Dictionary<SceneLayer, LayerState> _layers = new();

        readonly List<SceneLayer> _layerOrder = new();

        bool _disposed;

        public SceneNavigator(LifetimeScope root)
            : this(new EnqueueScopeSceneLoader(root)) { }

        internal SceneNavigator(ISceneLoader loader)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _progressSink = new TransitionProgressSink(this);
            _layers[SceneLayer.Screen] = new LayerState(
                new LayerPolicy(PushBehavior.Replace, preserveOnPopDefault: false)
            );
            _layers[SceneLayer.Overlay] = new LayerState(
                new LayerPolicy(PushBehavior.Stack, preserveOnPopDefault: true)
            );
            _layerOrder.Add(SceneLayer.Screen);
            _layerOrder.Add(SceneLayer.Overlay);
        }

        public int Depth => Layer(SceneLayer.Screen).Depth;
        public bool CanGoBack => Layer(SceneLayer.Screen).CanGoBack;
        public SceneReference Current => Layer(SceneLayer.Screen).Current;

        public bool IsTransitioning => _isTransitioningState.Value;
        public SceneLayer? TransitioningLayer => _transitioningLayer;
        public float TransitionProgress => _transitionProgressState.Value;
        public IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState => _isTransitioningState;
        public IReadOnlyAsyncReactiveProperty<float> TransitionProgressState =>
            _transitionProgressState;
        public IReadOnlyCollection<SceneLayer> RegisteredLayers => _layerOrder;

        public INavigatorLayerView Layer(SceneLayer layer)
        {
            ThrowIfDisposed();
            return new LayerView(GetLayerStateOrThrow(layer));
        }

        public void RegisterLayer(SceneLayer layer, LayerPolicy policy)
        {
            ThrowIfDisposed();
            if (_layers.ContainsKey(layer))
                throw new InvalidOperationException($"Layer '{layer}' is already registered.");
            _layers[layer] = new LayerState(policy);
            _layerOrder.Add(layer);
        }

        public UniTask PushAsync(
            SceneReference scene,
            CancellationToken cancellationToken = default
        ) => PushCoreAsync(SceneLayer.Screen, scene, null, null, cancellationToken);

        public UniTask PushAsync<TParam>(
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        ) =>
            PushCoreAsync(
                SceneLayer.Screen,
                scene,
                MakeParamInstaller(param),
                param,
                cancellationToken
            );

        public UniTask PushAsync(
            SceneLayer layer,
            SceneReference scene,
            CancellationToken cancellationToken = default
        ) => PushCoreAsync(layer, scene, null, null, cancellationToken);

        public UniTask PushAsync<TParam>(
            SceneLayer layer,
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        ) => PushCoreAsync(layer, scene, MakeParamInstaller(param), param, cancellationToken);

        public UniTask ReplaceAsync(
            SceneReference scene,
            CancellationToken cancellationToken = default
        ) => ReplaceCoreAsync(SceneLayer.Screen, scene, null, null, cancellationToken);

        public UniTask ReplaceAsync<TParam>(
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        ) =>
            ReplaceCoreAsync(
                SceneLayer.Screen,
                scene,
                MakeParamInstaller(param),
                param,
                cancellationToken
            );

        public UniTask ReplaceAsync(
            SceneLayer layer,
            SceneReference scene,
            CancellationToken cancellationToken = default
        ) => ReplaceCoreAsync(layer, scene, null, null, cancellationToken);

        public UniTask ReplaceAsync<TParam>(
            SceneLayer layer,
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        ) => ReplaceCoreAsync(layer, scene, MakeParamInstaller(param), param, cancellationToken);

        public UniTask ResetToAsync(
            SceneReference scene,
            CancellationToken cancellationToken = default
        ) => ResetToCoreAsync(SceneLayer.Screen, scene, null, null, cancellationToken);

        public UniTask ResetToAsync<TParam>(
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        ) =>
            ResetToCoreAsync(
                SceneLayer.Screen,
                scene,
                MakeParamInstaller(param),
                param,
                cancellationToken
            );

        public UniTask ResetToAsync(
            SceneLayer layer,
            SceneReference scene,
            CancellationToken cancellationToken = default
        ) => ResetToCoreAsync(layer, scene, null, null, cancellationToken);

        public UniTask ResetToAsync<TParam>(
            SceneLayer layer,
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        ) => ResetToCoreAsync(layer, scene, MakeParamInstaller(param), param, cancellationToken);

        public UniTask PopAsync(CancellationToken cancellationToken = default) =>
            PopCoreAsync(SceneLayer.Screen, throwIfCannotGoBack: true, cancellationToken);

        public UniTask PopAsync(SceneLayer layer, CancellationToken cancellationToken = default) =>
            PopCoreAsync(layer, throwIfCannotGoBack: true, cancellationToken);

        public UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default) =>
            PopCoreAsync(SceneLayer.Screen, throwIfCannotGoBack: false, cancellationToken);

        public UniTask<bool> TryPopAsync(
            SceneLayer layer,
            CancellationToken cancellationToken = default
        ) => PopCoreAsync(layer, throwIfCannotGoBack: false, cancellationToken);

        public async UniTask<bool> TryBackAsync(
            SceneLayer layer,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            if (await PopCoreAsync(layer, throwIfCannotGoBack: false, cancellationToken))
            {
                return true;
            }

            if (layer == SceneLayer.Screen)
                return false;
            if (GetLayerStateOrThrow(layer).Stack.Count != 1)
                return false;

            await CloseLayerCoreAsync(layer, cancellationToken);
            return true;
        }

        public UniTask ClearHistoryAsync(CancellationToken cancellationToken = default) =>
            ClearHistoryAsync(SceneLayer.Screen, cancellationToken);

        public async UniTask ClearHistoryAsync(
            SceneLayer layer,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            var layerState = await AcquireGateAndResolveLayerAsync(layer, cancellationToken);
            try
            {
                // 片付けるたびにスタックからも取り除くので、途中で失敗しても、
                // まだ手が付いていないエントリは追跡されたまま残ります。
                while (layerState.Stack.Count > 1)
                {
                    var entry = layerState.Stack[^2];
                    if (entry.LoadedHandle is { } handle)
                    {
                        await ExitEntryAsync(
                            entry,
                            SceneTransitionMode.Reset,
                            layerState.Stack[^1].Scene,
                            cancellationToken
                        );
                        await handle.UnloadAsync();
                        entry.LoadedHandle = null;
                        entry.LoadedEntrypoint = null;
                    }

                    layerState.Stack.RemoveAt(layerState.Stack.Count - 2);
                }

                await UnloadPreservedAsync(layerState);
            }
            finally
            {
                _gate.Release();
            }
        }

        static IInstaller MakeParamInstaller<TParam>(TParam param) =>
            new ParamInstaller<TParam>(param);

        sealed class ParamInstaller<TParam> : IInstaller
        {
            readonly TParam _param;

            public ParamInstaller(TParam param) => _param = param;

            public void Install(IContainerBuilder builder) => builder.RegisterInstance(_param);
        }

        async UniTask PushCoreAsync(
            SceneLayer layer,
            SceneReference scene,
            IInstaller paramInstaller,
            object param,
            CancellationToken cancellationToken
        )
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            var layerState = await AcquireGateAndResolveLayerAsync(layer, cancellationToken);
            BeginTransition(layer);
            var reused = TakePreserved(layerState, scene);
            SceneEntry newEntry;
            ILoadedScene loaded;
            if (reused is not null)
            {
                newEntry = reused;
                newEntry.ParamInstaller = paramInstaller;
                newEntry.Param = param;
                newEntry.CapturedState = null;
                loaded = reused.LoadedHandle;
            }
            else
            {
                // SceneEntry のコンストラクタが null を何もしないものに直してくれるので、
                // 先にここでエントリを作り、直された ParamInstaller をロードへ渡します
                // （LifetimeScope.Enqueue には null を渡せないためです）。
                newEntry = new SceneEntry(scene, paramInstaller, param);
                // ロード失敗時のゲート解放は LoadForTransitionAsync 側で済んでいます。
                loaded = await LoadForTransitionAsync(
                    scene,
                    newEntry.ParamInstaller,
                    cancellationToken
                );
            }

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                newEntry.LoadedEntrypoint = loaded.Entrypoint;
                var previousTop = layerState.Stack.Count > 0 ? layerState.Stack[^1] : null;
                // 入場コンテキストを先に作っておくと、出ていくシーンに触る前に、新しいシーンの
                // エントリポイントに対してパラメータの型が合っているかも確認できます。
                var context = newEntry.LoadedEntrypoint?.CreateEnterContext(
                    scene,
                    SceneTransitionMode.Push,
                    previousTop?.Scene,
                    newEntry.Param,
                    null
                );

                if (
                    layerState.Policy.PushBehavior == PushBehavior.Replace
                    && previousTop is { LoadedHandle: { } previousHandle }
                )
                {
                    // 出ていくシーンは履歴に残るので、あとで Pop で戻ってこられるよう状態を
                    // 覚えてから、離脱させてアンロードします。ハンドルはアンロードが
                    // 成功してから外します（失敗してもエントリがシーンを追跡し続け、
                    // 次の遷移で離脱とアンロードをやり直せるようにするためです）。
                    previousTop.CapturedState = CaptureStateGuarded(previousTop.LoadedEntrypoint);
                    await ExitEntryAsync(
                        previousTop,
                        SceneTransitionMode.Push,
                        scene,
                        cancellationToken
                    );
                    await previousHandle.UnloadAsync();
                    previousTop.LoadedHandle = null;
                    previousTop.LoadedEntrypoint = null;
                }

                layerState.Stack.Add(newEntry);
                committed = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(
                    newEntry.LoadedEntrypoint,
                    context,
                    cancellationToken
                );
                succeeded = true;
            }
            catch
            {
                if (!committed)
                {
                    if (reused is not null)
                    {
                        layerState.Preserved.Add(newEntry);
                    }
                    else
                    {
                        newEntry.LoadedHandle = null;
                        newEntry.LoadedEntrypoint = null;
                        await UnloadQuietlyAsync(loaded);
                    }
                }
                throw;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        async UniTask ReplaceCoreAsync(
            SceneLayer layer,
            SceneReference scene,
            IInstaller paramInstaller,
            object param,
            CancellationToken cancellationToken
        )
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            var layerState = await AcquireGateAndResolveLayerAsync(layer, cancellationToken);
            if (layerState.Stack.Count == 0)
            {
                _gate.Release();
                throw new InvalidOperationException(
                    $"Cannot replace: the stack is empty for layer '{layer}'. Call ResetToAsync first."
                );
            }

            BeginTransition(layer);

            var newEntry = new SceneEntry(scene, paramInstaller, param);
            var loaded = await LoadForTransitionAsync(
                scene,
                newEntry.ParamInstaller,
                cancellationToken
            );

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                newEntry.LoadedEntrypoint = loaded.Entrypoint;
                var previousTop = layerState.Stack[^1];
                var context = newEntry.LoadedEntrypoint?.CreateEnterContext(
                    scene,
                    SceneTransitionMode.Replace,
                    previousTop.Scene,
                    newEntry.Param,
                    null
                );

                if (previousTop.LoadedHandle is { } previousHandle)
                {
                    // 出ていくエントリは捨てられるので、状態は覚えません。ハンドルは
                    // アンロードが成功してから外します（失敗したらエントリはスタックに
                    // 残ったままなので、追跡が続きます）。
                    await ExitEntryAsync(
                        previousTop,
                        SceneTransitionMode.Replace,
                        scene,
                        cancellationToken
                    );
                    await previousHandle.UnloadAsync();
                    previousTop.LoadedHandle = null;
                    previousTop.LoadedEntrypoint = null;
                }

                layerState.Stack[^1] = newEntry;
                committed = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(
                    newEntry.LoadedEntrypoint,
                    context,
                    cancellationToken
                );
                succeeded = true;
            }
            catch
            {
                if (!committed)
                {
                    newEntry.LoadedHandle = null;
                    newEntry.LoadedEntrypoint = null;
                    await UnloadQuietlyAsync(loaded);
                }
                throw;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        async UniTask ResetToCoreAsync(
            SceneLayer layer,
            SceneReference scene,
            IInstaller paramInstaller,
            object param,
            CancellationToken cancellationToken
        )
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            var layerState = await AcquireGateAndResolveLayerAsync(layer, cancellationToken);
            BeginTransition(layer);
            var newEntry = new SceneEntry(scene, paramInstaller, param);
            var loaded = await LoadForTransitionAsync(
                scene,
                newEntry.ParamInstaller,
                cancellationToken
            );

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                newEntry.LoadedEntrypoint = loaded.Entrypoint;
                var previousTop = layerState.Stack.Count > 0 ? layerState.Stack[^1] : null;
                var context = newEntry.LoadedEntrypoint?.CreateEnterContext(
                    scene,
                    SceneTransitionMode.Reset,
                    previousTop?.Scene,
                    newEntry.Param,
                    null
                );

                while (layerState.Stack.Count > 0)
                {
                    var top = layerState.Stack[^1];
                    if (top.LoadedHandle is { } handle)
                    {
                        await ExitEntryAsync(
                            top,
                            SceneTransitionMode.Reset,
                            scene,
                            cancellationToken
                        );
                        await handle.UnloadAsync();
                        top.LoadedHandle = null;
                        top.LoadedEntrypoint = null;
                    }
                    layerState.Stack.RemoveAt(layerState.Stack.Count - 1);
                }

                await UnloadPreservedAsync(layerState);

                layerState.Stack.Add(newEntry);
                committed = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(
                    newEntry.LoadedEntrypoint,
                    context,
                    cancellationToken
                );
                succeeded = true;
            }
            catch
            {
                if (!committed)
                {
                    newEntry.LoadedHandle = null;
                    newEntry.LoadedEntrypoint = null;
                    await UnloadQuietlyAsync(loaded);
                }
                throw;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        async UniTask<bool> PopCoreAsync(
            SceneLayer layer,
            bool throwIfCannotGoBack,
            CancellationToken cancellationToken
        )
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            var layerState = await AcquireGateAndResolveLayerAsync(layer, cancellationToken);
            return await PopWithGateHeldAsync(
                layer,
                layerState,
                throwIfCannotGoBack,
                cancellationToken
            );
        }

        /// <summary>
        /// ゲートを持っている前提の Pop 本体です。ゲートはすべての経路でこのメソッドが
        /// 手放します（ロード失敗時の解放は、従来どおりロード側の仕組みに任せます）。
        /// </summary>
        async UniTask<bool> PopWithGateHeldAsync(
            SceneLayer layer,
            LayerState layerState,
            bool throwIfCannotGoBack,
            CancellationToken cancellationToken
        )
        {
            if (layerState.Stack.Count <= 1)
            {
                _gate.Release();
                if (throwIfCannotGoBack)
                {
                    throw new InvalidOperationException(
                        $"Cannot go back: there is no previous scene in layer '{layer}'."
                    );
                }
                return false;
            }

            BeginTransition(layer);

            var outgoing = layerState.Stack[^1];
            var target = layerState.Stack[^2];

            var loadedNow = false;
            if (target.LoadedHandle is null)
            {
                target.LoadedHandle = await LoadForTransitionAsync(
                    target.Scene,
                    target.ParamInstaller,
                    cancellationToken
                );
                loadedNow = true;
            }

            // エントリポイントの解決は例外を投げ得ます（コンテナ解決の失敗など）。
            // ここが try の外にあると、ゲートと遷移状態が解放されずに残ってしまいます。
            // 失敗しても戻り先のハンドルはエントリに残るので、再試行で解決からやり直せます。
            try
            {
                target.LoadedEntrypoint = target.LoadedHandle.Entrypoint;
            }
            catch
            {
                EndTransition(completed: false);
                _gate.Release();
                throw;
            }

            var succeeded = false;
            try
            {
                var context = target.LoadedEntrypoint?.CreateEnterContext(
                    target.Scene,
                    SceneTransitionMode.Back,
                    outgoing.Scene,
                    target.Param,
                    target.CapturedState
                );

                try
                {
                    await ExitEntryAsync(
                        outgoing,
                        SceneTransitionMode.Back,
                        target.Scene,
                        cancellationToken
                    );
                }
                catch
                {
                    // 出ていくシーンが離脱できなかったので、この Pop のために読み込んだ戻り先は
                    // アンロードして、両方のエントリをスタックに残します。アンロード自体が
                    // 失敗したら、ハンドルは戻り先に残して追跡を続けます。
                    if (loadedNow && await TryUnloadAsync(target.LoadedHandle))
                    {
                        target.LoadedHandle = null;
                        target.LoadedEntrypoint = null;
                    }
                    throw;
                }

                layerState.Stack.RemoveAt(layerState.Stack.Count - 1);
                target.LoadedHandle.Activate();

                if (layerState.Policy.PreserveOnPopDefault)
                {
                    PreserveEntry(layerState, outgoing);
                }
                else if (outgoing.LoadedHandle is { } outgoingHandle)
                {
                    try
                    {
                        await outgoingHandle.UnloadAsync();
                    }
                    catch
                    {
                        // アンロードに失敗したシーンは保持エントリへ移して追跡を続けます。
                        // 次の ResetTo / ClearHistory でアンロードを再試行します。
                        layerState.Preserved.Add(outgoing);
                        throw;
                    }
                    outgoing.LoadedHandle = null;
                    outgoing.LoadedEntrypoint = null;
                }

                target.CapturedState = null;
                await InvokeEnterGuardedAsync(target.LoadedEntrypoint, context, cancellationToken);

                succeeded = true;
                return true;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        public async UniTask<bool> HandleBackInputAsync(
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            if (FindFrontmost() is not { } frontmost)
                return false;
            var (layer, layerState) = frontmost;
            var top = layerState.Stack[^1];

            if (top.LoadedEntrypoint is { } entrypoint)
            {
                var result = await entrypoint.HandleBackInputAsync(cancellationToken);
                if (result == BackInputResult.Consumed)
                    return true;
            }

            return await BackFallbackAsync(layer, top, cancellationToken);
        }

        /// <summary>
        /// 戻る入力のフォールバック（1つ戻る／レイヤーを閉じる）です。入力を渡した
        /// エントリが、ゲートの中で見てもまだ最前面のままのときだけ実行します。
        /// コールバックを待っている間に並行した別の戻る入力が先に1つ戻していた場合、
        /// こちらはもう1つ戻したりはしません。
        /// </summary>
        async UniTask<bool> BackFallbackAsync(
            SceneLayer layer,
            SceneEntry expectedTop,
            CancellationToken cancellationToken
        )
        {
            var layerState = await AcquireGateAndResolveLayerAsync(layer, cancellationToken);

            if (
                FindFrontmost() is not { } frontmost
                || frontmost.Layer != layer
                || frontmost.State.Stack[^1] != expectedTop
            )
            {
                _gate.Release();
                // 対象エントリがスタックから外れていたら、並行した別の呼び出しが
                // この入力で既に1つ戻したということなので、処理済みとして扱います。
                // スタックに残っているのに最前面でない場合は、別の遷移で覆われたので
                // この入力では何もしません。
                return !layerState.Stack.Contains(expectedTop);
            }

            if (layerState.Stack.Count > 1)
            {
                return await PopWithGateHeldAsync(
                    layer,
                    layerState,
                    throwIfCannotGoBack: true,
                    cancellationToken
                );
            }

            if (layer != SceneLayer.Screen)
            {
                await CloseWithGateHeldAsync(layer, layerState, cancellationToken);
                return true;
            }

            _gate.Release();
            return false;
        }

        /// <summary>
        /// 戻る入力の結果として、<see cref="SceneLayer.Screen"/> 以外のレイヤーの唯一の
        /// エントリを取り除きます。シーンは離脱してからアンロードします。ただし、そのレイヤーが
        /// Pop でシーンを保持する設定の場合は、保持された Pop とまったく同じように、レイヤーの
        /// 保持エントリとしてロードされたまま残ります。アクティブなシーンは、新しく一番手前に
        /// なったシーンへ移ります。
        /// </summary>
        async UniTask CloseLayerCoreAsync(SceneLayer layer, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();

            var layerState = await AcquireGateAndResolveLayerAsync(layer, cancellationToken);
            await CloseWithGateHeldAsync(layer, layerState, cancellationToken);
        }

        /// <summary>
        /// ゲートを持っている前提の、レイヤーを閉じる本体です。ゲートはすべての経路で
        /// このメソッドが手放します。
        /// </summary>
        async UniTask CloseWithGateHeldAsync(
            SceneLayer layer,
            LayerState layerState,
            CancellationToken cancellationToken
        )
        {
            BeginTransition(layer);
            var succeeded = false;
            try
            {
                var outgoing = layerState.Stack[^1];
                var to = FindFrontmostSceneExcluding(outgoing) ?? outgoing.Scene;

                await ExitEntryAsync(outgoing, SceneTransitionMode.Back, to, cancellationToken);
                layerState.Stack.RemoveAt(layerState.Stack.Count - 1);

                if (layerState.Policy.PreserveOnPopDefault)
                {
                    PreserveEntry(layerState, outgoing);
                }
                else if (outgoing.LoadedHandle is { } outgoingHandle)
                {
                    try
                    {
                        await outgoingHandle.UnloadAsync();
                    }
                    catch
                    {
                        // アンロードに失敗したシーンは保持エントリへ移して追跡を続けます。
                        layerState.Preserved.Add(outgoing);
                        throw;
                    }
                    outgoing.LoadedHandle = null;
                    outgoing.LoadedEntrypoint = null;
                }

                if (
                    FindFrontmost() is { } frontmost
                    && frontmost.State.Stack[^1].LoadedHandle is { } frontmostHandle
                )
                {
                    frontmostHandle.Activate();
                }

                succeeded = true;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        public async UniTask<bool> TryEnterLoadedSceneAsync(
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();
            ThrowIfAnySceneEntered();

            var layerState = await AcquireGateAndResolveLayerAsync(
                SceneLayer.Screen,
                cancellationToken
            );
            try
            {
                // ゲートを取ったあとにもう一度確認します。この呼び出しがゲートを待っている間に、
                // 進行中だった操作がシーンを確定させているかもしれないためです。
                ThrowIfAnySceneEntered();

                var scene = SceneManager.GetActiveScene();
                if (FindAdoptableScope(scene) is null)
                    return false;

                cancellationToken.ThrowIfCancellationRequested();

                BeginTransition(SceneLayer.Screen);
                var succeeded = false;
                try
                {
                    // 情報はシーン自体から作るので、あとで Pop でこのエントリに戻るときは
                    // パスでの読み直しになります（そのため Build Settings への登録が要ります。
                    // 取り込んだシーン自体への出入りとアンロードは、登録がなくても動きます）。
                    // 実行時に作られたシーンはパスを持たないので、その場合だけ名前で指します
                    // （Build Settings にないため、Pop での読み直しはどちらにせよできません）。
                    var reference = new BuiltinSceneReference(
                        string.IsNullOrEmpty(scene.path) ? scene.name : scene.path
                    );
                    var handle = new AdoptedLoadedScene(scene);
                    var entry = new SceneEntry(reference, null, null)
                    {
                        LoadedHandle = handle,
                        LoadedEntrypoint = handle.Entrypoint,
                    };
                    var context = entry.LoadedEntrypoint?.CreateEnterContext(
                        reference,
                        SceneTransitionMode.Reset,
                        null,
                        null,
                        null
                    );

                    layerState.Stack.Add(entry);
                    handle.Activate();
                    await InvokeEnterGuardedAsync(
                        entry.LoadedEntrypoint,
                        context,
                        cancellationToken
                    );

                    succeeded = true;
                    return true;
                }
                finally
                {
                    EndTransition(succeeded);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        void ThrowIfAnySceneEntered()
        {
            foreach (var state in _layers.Values)
            {
                if (state.Stack.Count > 0)
                {
                    throw new InvalidOperationException(
                        "A scene has already been entered. TryEnterLoadedSceneAsync can only adopt a scene before any transition has run."
                    );
                }
            }
        }

        /// <summary>
        /// <paramref name="scene"/> を取り込めるようにするスコープを探します。各ルート
        /// オブジェクトとその子を探して、最初に見つかった、コンテナが作り終わっている
        /// <see cref="SceneLifetimeScope"/> です。シーンがロードされていない場合、そういう
        /// スコープがない場合（SceneScope のシーンとして用意されていない場合）、スコープが
        /// まだ Awake していない場合（コンテナは Awake で作られます）は null を返します。
        /// </summary>
        static SceneLifetimeScope FindAdoptableScope(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

            foreach (var root in scene.GetRootGameObjects())
            {
                var scope = root.GetComponentInChildren<SceneLifetimeScope>(true);
                if (scope != null && scope.Container != null)
                    return scope;
            }

            return null;
        }

        (SceneLayer Layer, LayerState State)? FindFrontmost()
        {
            for (var i = _layerOrder.Count - 1; i >= 0; i--)
            {
                var layer = _layerOrder[i];
                var state = _layers[layer];
                if (state.Stack.Count > 0)
                    return (layer, state);
            }

            return null;
        }

        SceneReference FindFrontmostSceneExcluding(SceneEntry excluded)
        {
            for (var i = _layerOrder.Count - 1; i >= 0; i--)
            {
                var state = _layers[_layerOrder[i]];
                if (state.Stack.Count > 0 && state.Stack[^1] != excluded)
                {
                    return state.Stack[^1].Scene;
                }
            }

            return null;
        }

        async UniTask ExitEntryAsync(
            SceneEntry entry,
            SceneTransitionMode mode,
            SceneReference to,
            CancellationToken cancellationToken
        )
        {
            if (entry.LoadedEntrypoint is { } entrypoint)
            {
                _operationInProgress.Value = true;
                try
                {
                    await entrypoint.ExitAsync(
                        new SceneExitContext(entry.Scene, mode, to),
                        cancellationToken
                    );
                }
                finally
                {
                    _operationInProgress.Value = false;
                }
            }
        }

        async UniTask InvokeEnterGuardedAsync(
            SceneEntrypoint entrypoint,
            SceneEnterContext context,
            CancellationToken cancellationToken
        )
        {
            if (context is null)
                return;

            _operationInProgress.Value = true;
            try
            {
                await entrypoint.InvokeEnterAsync(context, cancellationToken);
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        object CaptureStateGuarded(SceneEntrypoint entrypoint)
        {
            if (entrypoint is null)
                return null;

            _operationInProgress.Value = true;
            try
            {
                return entrypoint.InvokeCaptureState();
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        /// <summary>
        /// 巻き戻し中の遷移のために読み込んだシーンをアンロードします。失敗は飲み込んで、
        /// 巻き戻しのきっかけになった元の例外のほうを伝えるようにしています。
        /// </summary>
        static async UniTask UnloadQuietlyAsync(ILoadedScene loaded)
        {
            try
            {
                await loaded.UnloadAsync();
            }
            catch { }
        }

        /// <summary>
        /// アンロードを試し、成功したかどうかを返します。巻き戻しの後片付けで、
        /// 失敗しても元の例外を優先したい一方、ハンドルを外してよいのは成功した
        /// ときだけ、という場合に使います。
        /// </summary>
        static async UniTask<bool> TryUnloadAsync(ILoadedScene loaded)
        {
            try
            {
                await loaded.UnloadAsync();
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// ゲートを持ち、早い段階の確認を通ったあとにだけ呼びます（最初から断られた操作が
        /// 「遷移中」に見えないようにするためです）。
        /// </summary>
        void BeginTransition(SceneLayer layer)
        {
            _transitioningLayer = layer;
            _progressSink.Reset();
            SetTransitionProgress(0f);
            if (!_isTransitioningState.Value)
                _isTransitioningState.Value = true;
        }

        /// <summary>
        /// 今の遷移の終わりを記録します。うまくいった場合は、進み具合を 1（ロード完了）のまま
        /// 次の遷移が始まるまで保ちます。失敗したりキャンセルされた場合は 0 に戻します。
        /// </summary>
        void EndTransition(bool completed)
        {
            SetTransitionProgress(completed ? 1f : 0f);
            _transitioningLayer = null;
            if (_isTransitioningState.Value)
                _isTransitioningState.Value = false;
        }

        void SetTransitionProgress(float value)
        {
            if (_transitionProgressState.Value != value)
                _transitionProgressState.Value = value;
        }

        /// <summary>
        /// 遷移のすべてのロードへ渡す、たった1つの <see cref="IProgress{T}"/> です。
        /// ロードは <see cref="_gate"/> で順番に並んでいるので、1つを使い回しても安全です。
        /// 報告された値は 0 から 1 の間に収めて、1回の遷移の中では進み具合が後戻りしないように
        /// しています（同じ値の報告は間引くので、購読側に何度も流れることもありません）。
        /// </summary>
        sealed class TransitionProgressSink : IProgress<float>
        {
            readonly SceneNavigator _owner;
            float _reported;

            public TransitionProgressSink(SceneNavigator owner) => _owner = owner;

            public void Reset() => _reported = 0f;

            public void Report(float value)
            {
                if (value < 0f)
                    value = 0f;
                else if (value > 1f)
                    value = 1f;
                if (value <= _reported)
                    return;
                _reported = value;
                _owner.SetTransitionProgress(value);
            }
        }

        /// <summary>
        /// 今の遷移の一部としてシーンをロードし、ロードの進み具合を
        /// <see cref="TransitionProgress"/> に流します（ロードが終わったら 1 を報告します）。
        /// 失敗した場合は、例外が伝わる前に遷移の状態を（失敗として）終わらせます。その場合、
        /// ゲートは <see cref="LoadOrThrowReleasingGateOnFailureAsync"/> がすでに手放しているので、
        /// 今までどおり、どの本体処理も try ブロック（finally でゲートを手放すほう）に入る前に
        /// このメソッドを await しています。
        /// </summary>
        async UniTask<ILoadedScene> LoadForTransitionAsync(
            SceneReference scene,
            IInstaller paramInstaller,
            CancellationToken cancellationToken
        )
        {
            ILoadedScene loaded;
            try
            {
                loaded = await LoadOrThrowReleasingGateOnFailureAsync(
                    scene,
                    paramInstaller,
                    cancellationToken
                );
            }
            catch
            {
                EndTransition(completed: false);
                throw;
            }

            _progressSink.Report(1f);
            return loaded;
        }

        /// <summary>
        /// <see cref="_gate"/> を待つのはここだけです。Push / Replace / ResetTo / Pop のどの
        /// 操作もここを通るので、レイヤーが増えても「単一ゲートで順番に」という保証（VContainer
        /// の静的スタックの取り違えを防ぐ唯一の守りです）が保たれます。失敗した場合
        /// （登録されていないレイヤーなど）は、ゲートを手放してから例外を投げ直します。
        /// うまくいった場合は、ゲートを手放す役目は呼び出し側に移ります。
        /// </summary>
        async UniTask<LayerState> AcquireGateAndResolveLayerAsync(
            SceneLayer layer,
            CancellationToken cancellationToken
        )
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                return GetLayerStateOrThrow(layer);
            }
            catch
            {
                _gate.Release();
                throw;
            }
        }

        /// <summary>
        /// ゲートをすでに持っているときだけ呼んでください（つまり
        /// <see cref="AcquireGateAndResolveLayerAsync"/> のあとです）。ロードがうまく終われば、
        /// ゲートを手放す役目は呼び出し側に残ります。<paramref name="cancellationToken"/> が
        /// キャンセルされてロードが打ち切られた場合、このメソッドは
        /// <see cref="OperationCanceledException"/> を投げます。ただ、Unity / Addressables の
        /// ロード自体は止められないので、裏で最後まで進ませてから自動でアンロードします
        /// （<see cref="ObserveLoadOnceAsync"/> を見てください）。その場合、ゲートを手放す役目は
        /// その後片付けのタスクへ渡し済みなので、呼び出し側は <see cref="_gate"/> を絶対に
        /// 手放してはいけません。それ以外の例外（実際のロード失敗）では、このメソッドが自分で
        /// ゲートを手放してから投げ直します。
        /// </summary>
        async UniTask<ILoadedScene> LoadOrThrowReleasingGateOnFailureAsync(
            SceneReference scene,
            IInstaller paramInstaller,
            CancellationToken cancellationToken
        )
        {
            try
            {
                return await LoadWithCancellationRaceAsync(
                    scene,
                    paramInstaller,
                    cancellationToken
                );
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                _gate.Release();
                throw;
            }
        }

        /// <summary>
        /// 呼び出し側のキャンセルと、裏で進むロードを競わせます。UniTask は同じインスタンスを
        /// 複数の場所から await できません（<see cref="UniTask{T}.Preserve"/> で包んでも、完了前に
        /// 継続を2つ登録すると「Already continuation registered」で失敗します）。なので
        /// <paramref name="loadTask"/> を await するのは <see cref="ObserveLoadOnceAsync"/> の
        /// 中の1か所だけにして、結果は独立した <see cref="UniTaskCompletionSource{T}"/> 経由で
        /// このメソッドへ届けてもらいます。
        ///
        /// ロードの持ち主は <see cref="LoadRaceState"/> がちょうど1回だけ決めます。観測側が結果を
        /// この呼び出し側へ届けるか（呼び出し側が、ロードされたシーンとゲートの持ち主になります）、
        /// この呼び出し側が諦めるか（観測側が、シーンのアンロードとゲートの解放の持ち主になります）の
        /// どちらかです。決定は1回のアトミックな交換なので、キャンセルと同時に終わったロードが
        /// どちらの持ち主からも漏れることはありません。キャンセルが <see cref="UniTask.WhenAny"/> の
        /// 競争に勝っても、結果が届き済みの場合は、このメソッドが届いたシーンの持ち主になって
        /// （遷移はそのシーンで進みます）、ハンドルが宙に浮くことはありません。
        /// </summary>
        async UniTask<ILoadedScene> LoadWithCancellationRaceAsync(
            SceneReference scene,
            IInstaller paramInstaller,
            CancellationToken cancellationToken
        )
        {
            var loadTask = _loader.LoadAsync(scene, paramInstaller, _progressSink);

            if (!cancellationToken.CanBeCanceled)
            {
                return await loadTask;
            }

            var raceState = new LoadRaceState();
            var completionSource = new UniTaskCompletionSource<ILoadedScene>();
            ObserveLoadOnceAsync(loadTask, completionSource, raceState).Forget();

            var (cancelSignal, registration) = cancellationToken.ToUniTask();
            try
            {
                var (hasResultLeft, loaded) = await UniTask.WhenAny(
                    completionSource.Task,
                    cancelSignal
                );
                if (hasResultLeft)
                {
                    return loaded;
                }
            }
            finally
            {
                registration.Dispose();
            }

            // キャンセルが WhenAny の競争に勝ちました。ここで諦めると後片付け（とゲート）が
            // 観測側へ移るのは、観測側がまだ結果を届けていない場合だけです。届き済みの場合は、
            // ハンドルを宙に浮かせないよう、こちらが持ち主になります。
            if (!raceState.TryGiveUp())
            {
                return await completionSource.Task;
            }

            throw new OperationCanceledException(cancellationToken);
        }

        /// <summary>
        /// 呼び出し側が諦めるかもしれないロードについて、持ち主を決める唯一の場所です。
        /// <see cref="TryDeliver"/> と <see cref="TryGiveUp"/> のうち、アトミックな交換に
        /// 先に勝ったほうが決めて、負けたほうは勝ったほうの持ち主に合わせます。
        /// </summary>
        sealed class LoadRaceState
        {
            const int Pending = 0;
            const int Delivered = 1;
            const int GaveUp = 2;

            int _outcome = Pending;

            public bool TryDeliver() =>
                Interlocked.CompareExchange(ref _outcome, Delivered, Pending) == Pending;

            public bool TryGiveUp() =>
                Interlocked.CompareExchange(ref _outcome, GaveUp, Pending) == Pending;
        }

        /// <summary>
        /// <paramref name="loadTask"/> を await する唯一の場所です。呼び出し側が諦めていない
        /// 場合は、結果（または例外）を <paramref name="completionSource"/> 経由で届けて、
        /// ゲートの持ち主は呼び出し側のままです。呼び出し側がすでに諦めている場合
        /// （<see cref="LoadRaceState.TryGiveUp"/> が勝った場合）は、このタスクが代わりに
        /// 後片付けの持ち主になります。ロードできたシーンはアンロードし、ゲートはどちらに
        /// しても手放します（アンロード自体が失敗しても手放します。でないと Navigator が
        /// 永遠にロックされたままになってしまいます）。
        /// </summary>
        async UniTaskVoid ObserveLoadOnceAsync(
            UniTask<ILoadedScene> loadTask,
            UniTaskCompletionSource<ILoadedScene> completionSource,
            LoadRaceState raceState
        )
        {
            ILoadedScene loaded;
            try
            {
                loaded = await loadTask;
            }
            catch (Exception ex)
            {
                if (raceState.TryDeliver())
                {
                    completionSource.TrySetException(ex);
                }
                else
                {
                    _gate.Release();
                }
                return;
            }

            if (raceState.TryDeliver())
            {
                completionSource.TrySetResult(loaded);
            }
            else
            {
                try
                {
                    await UnloadQuietlyAsync(loaded);
                }
                finally
                {
                    _gate.Release();
                }
            }
        }

        LayerState GetLayerStateOrThrow(SceneLayer layer)
        {
            if (!_layers.TryGetValue(layer, out var state))
                throw new InvalidOperationException(
                    $"Layer '{layer}' is not registered. Call RegisterLayer first."
                );
            return state;
        }

        void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SceneNavigator));
        }

        void ThrowIfReentrantOperation()
        {
            if (_operationInProgress.Value)
            {
                throw new InvalidOperationException(
                    "A scene transition cannot be started from inside a scene lifecycle callback "
                        + "(EnterAsync, ExitAsync, or CaptureState). The current transition already holds "
                        + "the gate, so a nested transition would deadlock. Start the transition after the "
                        + "current one has completed instead."
                );
            }
        }

        /// <summary>
        /// 以後の操作をすべて禁止します（<see cref="ObjectDisposedException"/> になります）。
        /// 同期メソッドで await できないため、全レイヤーで今ロードされているシーンの
        /// アンロードはしません。<see cref="SceneNavigator"/> はアプリのルートの LifetimeScope に
        /// 1つ登録するもので、アプリ終了時には Unity が全シーンをまとめて片付ける前提なので、
        /// このメソッドはシーンの明示的な解放が要らない形にしています（レイヤーが増えると
        /// 複数のシーンが同時にロードされることもありますが、アプリ終了時に Unity が全部
        /// まとめて片付けるのは同じなので、この考え方は変わりません）。
        /// </summary>
        public void Dispose()
        {
            _disposed = true;
            _isTransitioningState.Dispose();
            _transitionProgressState.Dispose();
        }

        sealed class LayerState
        {
            public LayerPolicy Policy { get; }
            public List<SceneEntry> Stack { get; } = new();

            /// <summary>
            /// Pop（またはレイヤーを閉じる操作）でスタックから外れたエントリのうち、そのレイヤーの
            /// 方針でロードしたまま保持するものです。スタックの外で、ここで追跡を続けます。
            /// あとで同じシーンを Push すると、2つ目を読み込む代わりにこのエントリを使い回します。
            /// ResetTo や ClearHistory ではアンロードされます。
            /// </summary>
            public List<SceneEntry> Preserved { get; } = new();

            public LayerState(LayerPolicy policy)
            {
                Policy = policy;
            }
        }

        static void PreserveEntry(LayerState layerState, SceneEntry entry)
        {
            if (entry.LoadedHandle is not null)
            {
                layerState.Preserved.Add(entry);
            }
        }

        static SceneEntry TakePreserved(LayerState layerState, SceneReference scene)
        {
            for (var i = 0; i < layerState.Preserved.Count; i++)
            {
                var entry = layerState.Preserved[i];
                if (entry.LoadedHandle is not null && entry.Scene.ToString() == scene.ToString())
                {
                    layerState.Preserved.RemoveAt(i);
                    return entry;
                }
            }
            return null;
        }

        static async UniTask UnloadPreservedAsync(LayerState layerState)
        {
            // アンロードが成功したエントリから順に外していきます。失敗したエントリは
            // ハンドルを持ったまま保持側に残るので、次の ResetTo / ClearHistory で
            // 再試行できます。
            for (var i = layerState.Preserved.Count - 1; i >= 0; i--)
            {
                var preserved = layerState.Preserved[i];
                if (preserved.LoadedHandle is { } handle)
                {
                    await handle.UnloadAsync();
                    preserved.LoadedHandle = null;
                    preserved.LoadedEntrypoint = null;
                }
                layerState.Preserved.RemoveAt(i);
            }
        }

        sealed class LayerView : INavigatorLayerView
        {
            readonly LayerState _state;

            public LayerView(LayerState state) => _state = state;

            public int Depth => _state.Stack.Count;
            public bool CanGoBack => _state.Stack.Count > 1;

            public SceneReference Current => _state.Stack.Count > 0 ? _state.Stack[^1].Scene : null;

            public IReadOnlyList<SceneReference> Stack
            {
                get
                {
                    var scenes = new List<SceneReference>(_state.Stack.Count);
                    foreach (var entry in _state.Stack)
                    {
                        scenes.Add(entry.Scene);
                    }
                    return scenes;
                }
            }
        }
    }
}

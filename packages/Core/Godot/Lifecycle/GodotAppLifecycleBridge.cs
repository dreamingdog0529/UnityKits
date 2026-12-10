using System;
using Godot;

namespace UnityKits.Lifecycle
{
    /// <summary>Godot のアプリケーション通知を <see cref="AppLifecycle"/> へ中継するブリッジ</summary>
    public sealed class GodotAppLifecycleBridge : IDisposable
    {
        private const string BridgeNodeName = "UnityKits_AppLifecycleBridge";

        private AppLifecycleBridgeNode? _node;
        private bool _disposed;

        /// <summary>指定したホスト <see cref="Node"/> 配下に内部ブリッジノードを接続</summary>
        /// <remarks>
        /// ホストの一時的な再配置（Reparent）でも中継を維持し、ホスト破棄に伴う内部ノードの <c>NotificationPredelete</c> または <see cref="Dispose"/> で解除される。
        /// </remarks>
        public GodotAppLifecycleBridge(AppLifecycle lifecycle, Node host)
        {
            ArgumentNullException.ThrowIfNull(lifecycle);
            ArgumentNullException.ThrowIfNull(host);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(host) || host.IsQueuedForDeletion(), host);

            var node = new AppLifecycleBridgeNode { Name = BridgeNodeName };
            node.Initialize(lifecycle);

            try
            {
                // ヘッドレス環境では DisplayServer のフォーカス問い合わせが常に未フォーカスとなるため、初期同期は行わず通知駆動とする。
                host.AddChild(node);
                if (!ReferenceEquals(node.GetParent(), host))
                {
                    throw new InvalidOperationException(
                        "Failed to attach AppLifecycleBridgeNode to the specified host Node (host may be busy setting up children)."
                    );
                }
            }
            catch
            {
                node.Detach();
                if (GodotObject.IsInstanceValid(node))
                {
                    var parent = node.GetParent();
                    if (parent is not null)
                    {
                        parent.RemoveChild(node);
                    }

                    node.Free();
                }

                throw;
            }

            _node = node;
            _node.Predeleting += OnNodePredeleting;
        }

        /// <summary>通知の中継を停止し、内部ブリッジノードを破棄</summary>
        public void Dispose()
        {
            DisposeCore(fromPredelete: false);
        }

        private void OnNodePredeleting()
        {
            DisposeCore(fromPredelete: true);
        }

        private void DisposeCore(bool fromPredelete)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            var node = _node;
            _node = null;

            if (node is not null)
            {
                node.Predeleting -= OnNodePredeleting;
                node.Detach();
                if (!fromPredelete && GodotObject.IsInstanceValid(node))
                {
                    node.GetParent()?.RemoveChild(node);
                    node.QueueFree();
                }
            }
        }
    }
}

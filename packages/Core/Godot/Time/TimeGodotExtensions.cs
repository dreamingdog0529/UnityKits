using System;
using System.Collections.Generic;
using Godot;

namespace UnityKits.Time
{
    /// <summary><see cref="Time{TChannels}"/> を Godot の <see cref="Node"/> へ接続する拡張メソッド群</summary>
    public static class TimeGodotExtensions
    {
        private const string DriverNodeName = "UnityKits_TimeDriver";

        private static readonly HashSet<object> _attachedTimes = new(ReferenceEqualityComparer.Instance);

        /// <summary>指定したホスト <see cref="Node"/> 配下に <see cref="GodotTimeDriverNode"/> を追加し、毎フレーム自動更新</summary>
        /// <remarks>
        /// ホストの一時的な再配置（Reparent）でも駆動を維持し、ホスト破棄に伴う内部ドライバーの <c>NotificationPredelete</c> または返却ハンドルの <see cref="IDisposable.Dispose"/> で解除される。
        /// </remarks>
        public static IDisposable AttachToNode<TChannels>(
            this Time<TChannels> time,
            Node host,
            float maxDeltaTime = float.PositiveInfinity,
            int processPriority = GodotTimeDriverNode.DefaultProcessPriority,
            Node.ProcessModeEnum processMode = Node.ProcessModeEnum.Inherit
        )
            where TChannels : class, ITimeChannelSet, new()
        {
            ArgumentNullException.ThrowIfNull(time);
            ArgumentNullException.ThrowIfNull(host);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(host) || host.IsQueuedForDeletion(), host);
            GodotTimeDriverNode.ValidateMaxDeltaTime(maxDeltaTime, nameof(maxDeltaTime));

            lock (_attachedTimes)
            {
                if (!_attachedTimes.Add(time))
                {
                    throw new InvalidOperationException(
                        "The specified Time instance is already attached via AttachToNode."
                    );
                }
            }

            var driver = new GodotTimeDriverNode
            {
                Name = DriverNodeName,
                ProcessPriority = processPriority,
                ProcessMode = processMode,
            };

            IDisposable? attachment = null;
            try
            {
                attachment = driver.Attach(time, maxDeltaTime);
                host.AddChild(driver);
                if (!ReferenceEquals(driver.GetParent(), host))
                {
                    throw new InvalidOperationException(
                        "Failed to attach GodotTimeDriverNode to the specified host Node (host may be busy setting up children)."
                    );
                }
            }
            catch
            {
                attachment?.Dispose();
                ReleaseTrackedTime(time);
                if (GodotObject.IsInstanceValid(driver))
                {
                    var parent = driver.GetParent();
                    if (parent is not null)
                    {
                        parent.RemoveChild(driver);
                    }

                    driver.Free();
                }

                throw;
            }

            return new HostedTimeDriverHandle(time, driver, attachment);
        }

        private static void ReleaseTrackedTime(object time)
        {
            lock (_attachedTimes)
            {
                _attachedTimes.Remove(time);
            }
        }

        private sealed class HostedTimeDriverHandle : IDisposable
        {
            private object? _time;
            private GodotTimeDriverNode? _driver;
            private IDisposable? _attachment;
            private bool _disposed;

            public HostedTimeDriverHandle(object time, GodotTimeDriverNode driver, IDisposable attachment)
            {
                _time = time;
                _driver = driver;
                _attachment = attachment;
                _driver.Predeleting += OnDriverPredeleting;
            }

            public void Dispose()
            {
                DisposeCore(fromPredelete: false);
            }

            private void OnDriverPredeleting()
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

                var time = _time;
                var driver = _driver;
                var attachment = _attachment;
                _time = null;
                _driver = null;
                _attachment = null;

                if (time is not null)
                {
                    ReleaseTrackedTime(time);
                }

                if (driver is not null)
                {
                    driver.Predeleting -= OnDriverPredeleting;
                }

                attachment?.Dispose();

                if (!fromPredelete && driver is not null && GodotObject.IsInstanceValid(driver))
                {
                    driver.GetParent()?.RemoveChild(driver);
                    driver.QueueFree();
                }
            }
        }
    }
}

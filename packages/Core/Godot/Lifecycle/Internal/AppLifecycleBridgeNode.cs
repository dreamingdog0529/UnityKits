using System;
using Godot;

namespace UnityKits.Lifecycle
{
    /// <summary>Godot の <see cref="GodotObject._Notification(int)"/> を <see cref="AppLifecycle"/> へ中継する内部ノード</summary>
    internal sealed partial class AppLifecycleBridgeNode : Node
    {
        private AppLifecycle? _lifecycle;

        public AppLifecycleBridgeNode()
        {
            // シーンツリー一時停止中もフォーカス復帰や終了要求を受け取るため常時動作とする。
            ProcessMode = ProcessModeEnum.Always;
        }

        internal event Action? Predeleting;

        public void Initialize(AppLifecycle lifecycle)
        {
            _lifecycle = lifecycle;
        }

        public void Detach()
        {
            _lifecycle = null;
        }

        public override void _Notification(int what)
        {
            if (what == NotificationPredelete)
            {
                var handler = Predeleting;
                Predeleting = null;
                Detach();
                if (handler is not null)
                {
                    try
                    {
                        handler();
                    }
                    catch (Exception ex)
                    {
                        GD.PushError($"[UnityKits.Core.Godot] AppLifecycleBridgeNode predelete handler failed: {ex}");
                    }
                }

                return;
            }

            var lifecycle = _lifecycle;
            if (lifecycle is null)
            {
                return;
            }

            try
            {
                switch ((long)what)
                {
                    case MainLoop.NotificationApplicationFocusIn:
                        lifecycle.SetFocused(true);
                        break;
                    case MainLoop.NotificationApplicationFocusOut:
                        lifecycle.SetFocused(false);
                        break;
                    case MainLoop.NotificationApplicationPaused:
                        lifecycle.SetPaused(true);
                        break;
                    case MainLoop.NotificationApplicationResumed:
                        lifecycle.SetPaused(false);
                        break;
                    case MainLoop.NotificationOsMemoryWarning:
                        lifecycle.NotifyLowMemory();
                        break;
                    case NotificationWMCloseRequest:
                    case MainLoop.NotificationCrash:
                        lifecycle.NotifyQuitting();
                        break;
                }
            }
            catch (Exception ex)
            {
                GD.PushError($"[UnityKits.Core.Godot] AppLifecycle notification relay failed ({what}): {ex}");
            }
        }
    }
}

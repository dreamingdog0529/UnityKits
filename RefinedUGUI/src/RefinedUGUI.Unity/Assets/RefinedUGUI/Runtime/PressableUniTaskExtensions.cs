using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public static class PressableUniTaskExtensions
    {
        public static async UniTask WaitUntilPressAsync(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            await WaitUntilEventCoreAsync(pressable.Pressed, pressable, cancellationToken);
        }

        public static async UniTask WaitUntilReleaseAsync(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            await WaitUntilEventCoreAsync(pressable.Released, pressable, cancellationToken);
        }

        public static async UniTask WaitUntilClickAsync(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            await WaitUntilEventCoreAsync(pressable.Clicked, pressable, cancellationToken);
        }

        public static async UniTask WaitUntilEnterAsync(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            await WaitUntilEventCoreAsync(pressable.Entered, pressable, cancellationToken);
        }

        public static async UniTask WaitUntilExitAsync(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            await WaitUntilEventCoreAsync(pressable.Exited, pressable, cancellationToken);
        }

        public static async UniTask WaitUntilInteractableStateChangedAsync(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            await WaitUntilEventCoreAsync(pressable.IsInteractableInHierarchyState.Skip(1), pressable, cancellationToken);
        }

        public static async UniTask WaitUntilFocusChangedAsync(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            await WaitUntilEventCoreAsync(pressable.FocusChanged, pressable, cancellationToken);
        }

        public static async UniTask WaitUntilCancelledAsync(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            await WaitUntilEventCoreAsync(pressable.Cancelled, pressable, cancellationToken);
        }

        private static async UniTask WaitUntilEventCoreAsync<T>(Observable<T> observable, Pressable pressable, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(pressable.destroyCancellationToken, cancellationToken);
            await observable.FirstAsync(linkedCts.Token);
        }
    }
}

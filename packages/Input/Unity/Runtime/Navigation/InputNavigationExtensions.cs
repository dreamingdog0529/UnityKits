using System;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Navigation;

namespace UnityKits.Input.Navigation
{
    public static class InputNavigationExtensions
    {
        public static IDisposable BindBackNavigation(
            this InputButton backButton,
            ISceneNavigator sceneNavigator,
            Action<Exception>? onError = null,
            CancellationToken cancellationToken = default
        )
        {
            if (sceneNavigator is null)
                throw new ArgumentNullException(nameof(sceneNavigator));

            var router = new BackInputRouter();
            var sceneReg = router.RegisterSceneNavigator(sceneNavigator);
            var buttonSub = backButton.BindBackRouter(router, onError, cancellationToken);
            return new CompositeDisposable(buttonSub, sceneReg);
        }

        public static IDisposable BindBackNavigation(
            this InputButton backButton,
            IScreenNavigator screenNavigator,
            ISceneNavigator sceneNavigator,
            Action<Exception>? onError = null,
            CancellationToken cancellationToken = default
        )
        {
            if (screenNavigator is null)
                throw new ArgumentNullException(nameof(screenNavigator));
            if (sceneNavigator is null)
                throw new ArgumentNullException(nameof(sceneNavigator));

            var router = new BackInputRouter();
            var screenReg = router.RegisterScreenNavigator(screenNavigator);
            var sceneReg = router.RegisterSceneNavigator(sceneNavigator);
            var buttonSub = backButton.BindBackRouter(router, onError, cancellationToken);
            return new CompositeDisposable(buttonSub, screenReg, sceneReg);
        }

        public static IDisposable BindBackNavigation(
            this InputService inputService,
            string mapName,
            string actionName,
            ISceneNavigator sceneNavigator,
            Action<Exception>? onError = null,
            CancellationToken cancellationToken = default
        )
        {
            if (inputService is null)
                throw new ArgumentNullException(nameof(inputService));

            return inputService
                .GetButton(mapName, actionName)
                .BindBackNavigation(sceneNavigator, onError, cancellationToken);
        }

        public static IDisposable BindBackNavigation(
            this InputService inputService,
            string mapName,
            string actionName,
            IScreenNavigator screenNavigator,
            ISceneNavigator sceneNavigator,
            Action<Exception>? onError = null,
            CancellationToken cancellationToken = default
        )
        {
            if (inputService is null)
                throw new ArgumentNullException(nameof(inputService));

            return inputService
                .GetButton(mapName, actionName)
                .BindBackNavigation(screenNavigator, sceneNavigator, onError, cancellationToken);
        }

        public static IDisposable RegisterScreenNavigator(this BackInputRouter router, IScreenNavigator screenNavigator)
        {
            if (router is null)
                throw new ArgumentNullException(nameof(router));
            if (screenNavigator is null)
                throw new ArgumentNullException(nameof(screenNavigator));

            return router.RegisterScreen(ct =>
                screenNavigator.IsTransitioning ? new ValueTask<bool>(true) : screenNavigator.TryGoBackAsync(ct)
            );
        }

        public static IDisposable RegisterSceneNavigator(this BackInputRouter router, ISceneNavigator sceneNavigator)
        {
            if (router is null)
                throw new ArgumentNullException(nameof(router));
            if (sceneNavigator is null)
                throw new ArgumentNullException(nameof(sceneNavigator));

            return router.RegisterScene(ct =>
                sceneNavigator.IsTransitioning ? new ValueTask<bool>(true) : sceneNavigator.TryGoBackAsync(ct)
            );
        }

        private sealed class CompositeDisposable : IDisposable
        {
            private IDisposable? _a;
            private IDisposable? _b;
            private IDisposable? _c;

            public CompositeDisposable(IDisposable a, IDisposable b, IDisposable? c = null)
            {
                _a = a;
                _b = b;
                _c = c;
            }

            public void Dispose()
            {
                try
                {
                    Interlocked.Exchange(ref _a, null)?.Dispose();
                }
                finally
                {
                    try
                    {
                        Interlocked.Exchange(ref _b, null)?.Dispose();
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _c, null)?.Dispose();
                    }
                }
            }
        }
    }
}

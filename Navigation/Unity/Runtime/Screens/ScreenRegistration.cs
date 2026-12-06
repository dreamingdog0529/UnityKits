using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    public sealed class ScreenRegistration
    {
        private readonly Func<CancellationToken, UniTask<CreatedScreenInstance>> _factory;

        private ScreenRegistration(Type routeType, Func<CancellationToken, UniTask<CreatedScreenInstance>> factory)
        {
            RouteType = routeType;
            _factory = factory;
        }

        public Type RouteType { get; }

        public static ScreenRegistration FromScope(ScreenLifetimeScope template) => FromScope(template, parentScope: null);

        public static ScreenRegistration FromScope(ScreenLifetimeScope template, LifetimeScope? parentScope)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));

            var routeType = template.RouteType;
            if (routeType is null || !typeof(ScreenRoute).IsAssignableFrom(routeType))
            {
                throw new ArgumentException($"The route type '{routeType?.FullName ?? "null"}' must derive from {nameof(ScreenRoute)}.", nameof(template));
            }

            return new ScreenRegistration(routeType, _ =>
            {
                var clone = template.CreateClone(parentScope);
                try
                {
                    var (screen, presentation) = clone.ResolveScreenAndPresentation();
                    return UniTask.FromResult(new CreatedScreenInstance(screen, presentation, clone.DestroySelf));
                }
                catch
                {
                    clone.DestroySelf();
                    throw;
                }
            });
        }

        public static ScreenRegistration FromFactory<TRoute>(Func<CancellationToken, UniTask<Screen<TRoute>>> factory, Func<Screen<TRoute>, IScreenPresentation?>? presentationFactory = null, Action<Screen<TRoute>>? teardown = null)
            where TRoute : ScreenRoute
        {
            if (factory is null)
                throw new ArgumentNullException(nameof(factory));

            return new ScreenRegistration(typeof(TRoute), async cancellationToken =>
            {
                var screen = await factory(cancellationToken);
                if (screen is null)
                {
                    throw new InvalidOperationException($"The screen factory for route '{typeof(TRoute).Name}' returned null.");
                }

                IScreenPresentation? presentation;
                try
                {
                    presentation = presentationFactory is not null ? presentationFactory(screen) : null;
                }
                catch
                {
                    teardown?.Invoke(screen);
                    throw;
                }

                Action? teardownAction = teardown is not null ? () => teardown(screen) : null;
                return new CreatedScreenInstance(screen, presentation, teardownAction);
            });
        }

        internal UniTask<CreatedScreenInstance> CreateAsync(CancellationToken cancellationToken) => _factory(cancellationToken);
    }

    internal sealed class CreatedScreenInstance
    {
        private readonly Action? _teardown;
        private bool _tornDown;

        public CreatedScreenInstance(Screen screen, IScreenPresentation? presentation, Action? teardown)
        {
            Screen = screen ?? throw new ArgumentNullException(nameof(screen));
            Presentation = presentation;
            _teardown = teardown;
        }

        public Screen Screen { get; }

        public IScreenPresentation? Presentation { get; }

        public void Teardown()
        {
            if (_tornDown)
                return;

            _tornDown = true;
            _teardown?.Invoke();
        }
    }
}

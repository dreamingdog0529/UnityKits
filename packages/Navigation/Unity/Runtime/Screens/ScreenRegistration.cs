using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace UnityKits.Navigation
{
    public sealed class ScreenRegistration
    {
        private readonly Func<CancellationToken, ValueTask<CreatedScreenInstance>> _factory;

        internal ScreenRegistration(Type routeType, Func<CancellationToken, ValueTask<CreatedScreenInstance>> factory)
        {
            RouteType = routeType;
            _factory = factory;
        }

        public Type RouteType { get; }

        public static ScreenRegistration Create(
            Type routeType,
            Func<
                CancellationToken,
                ValueTask<(Screen Screen, IScreenPresentation? Presentation, Action? Teardown)>
            > factory
        )
        {
            if (routeType is null)
                throw new ArgumentNullException(nameof(routeType));
            if (!typeof(ScreenRoute).IsAssignableFrom(routeType))
            {
                throw new ArgumentException(
                    $"The route type '{routeType.FullName}' must derive from {nameof(ScreenRoute)}.",
                    nameof(routeType)
                );
            }

            if (factory is null)
                throw new ArgumentNullException(nameof(factory));

            return new ScreenRegistration(routeType, async cancellationToken =>
            {
                var (screen, presentation, teardown) = await factory(cancellationToken);
                if (screen is null)
                {
                    throw new InvalidOperationException(
                        $"The screen factory for route '{routeType.Name}' returned null."
                    );
                }

                return new CreatedScreenInstance(screen, presentation, teardown);
            });
        }

        public static ScreenRegistration FromFactory<TRoute>(
            Func<CancellationToken, ValueTask<Screen<TRoute>>> factory,
            Func<Screen<TRoute>, IScreenPresentation?>? presentationFactory = null,
            Action<Screen<TRoute>>? teardown = null
        )
            where TRoute : ScreenRoute
        {
            if (factory is null)
                throw new ArgumentNullException(nameof(factory));

            return new ScreenRegistration(typeof(TRoute), async cancellationToken =>
            {
                var screen = await factory(cancellationToken);
                if (screen is null)
                {
                    throw new InvalidOperationException(
                        $"The screen factory for route '{typeof(TRoute).Name}' returned null."
                    );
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

        public static ScreenRegistration FromFactory<TRoute>(
            Func<Screen<TRoute>> factory,
            Func<Screen<TRoute>, IScreenPresentation?>? presentationFactory = null,
            Action<Screen<TRoute>>? teardown = null
        )
            where TRoute : ScreenRoute
        {
            if (factory is null)
                throw new ArgumentNullException(nameof(factory));

            return FromFactory<TRoute>(_ => new ValueTask<Screen<TRoute>>(factory()), presentationFactory, teardown);
        }

        internal ValueTask<CreatedScreenInstance> CreateAsync(CancellationToken cancellationToken) =>
            _factory(cancellationToken);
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

    public sealed class ScreenNavigatorBuilder
    {
        private readonly List<ScreenRegistration> _registrations = new();
        private ILogger<ScreenNavigator>? _logger;

        internal ScreenNavigatorBuilder() { }

        public ScreenNavigatorBuilder Add(ScreenRegistration registration)
        {
            if (registration is null)
                throw new ArgumentNullException(nameof(registration));

            _registrations.Add(registration);
            return this;
        }

        public ScreenNavigatorBuilder AddRange(IEnumerable<ScreenRegistration> registrations)
        {
            if (registrations is null)
                throw new ArgumentNullException(nameof(registrations));

            foreach (var registration in registrations)
            {
                Add(registration);
            }

            return this;
        }

        public ScreenNavigatorBuilder Add<TRoute>(
            Func<Screen<TRoute>> factory,
            Func<Screen<TRoute>, IScreenPresentation?>? presentationFactory = null,
            Action<Screen<TRoute>>? teardown = null
        )
            where TRoute : ScreenRoute => Add(ScreenRegistration.FromFactory(factory, presentationFactory, teardown));

        public ScreenNavigatorBuilder Add<TRoute>(
            Func<CancellationToken, ValueTask<Screen<TRoute>>> factory,
            Func<Screen<TRoute>, IScreenPresentation?>? presentationFactory = null,
            Action<Screen<TRoute>>? teardown = null
        )
            where TRoute : ScreenRoute => Add(ScreenRegistration.FromFactory(factory, presentationFactory, teardown));

        public ScreenNavigatorBuilder WithLogger(ILogger<ScreenNavigator>? logger)
        {
            _logger = logger;
            return this;
        }

        public ScreenNavigator Build() => new(_registrations, _logger);
    }
}

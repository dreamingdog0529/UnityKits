using System;
using System.Collections.Generic;
using VContainer;

namespace UnityKits.Graphics
{
    public static class GraphicsVContainerExtensions
    {
        public static GraphicsRegistrationBuilder RegisterGraphics(this IContainerBuilder builder)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new GraphicsRegistrationOptions();

            builder.Register(resolver => options.Build(resolver), Lifetime.Singleton).AsSelf().As<IGraphicsService>();

            return new GraphicsRegistrationBuilder(options);
        }
    }

    public sealed class GraphicsRegistrationBuilder
    {
        private readonly GraphicsRegistrationOptions _options;

        internal GraphicsRegistrationBuilder(GraphicsRegistrationOptions options)
        {
            _options = options;
        }

        public GraphicsRegistrationBuilder WithPreferredFullScreenMode(DisplayFullScreenMode mode)
        {
            _options.SetPreferredFullScreenMode(mode);
            return this;
        }

        public GraphicsRegistrationBuilder WithApplier(IGraphicsApplier applier)
        {
            _options.SetApplier(applier);
            return this;
        }

        public GraphicsRegistrationBuilder WithApplier(Func<IObjectResolver, IGraphicsApplier> factory)
        {
            _options.SetApplierFactory(factory);
            return this;
        }

        public GraphicsRegistrationBuilder WithDisplaySource(IGraphicsDisplaySource displaySource)
        {
            _options.SetDisplaySource(displaySource);
            return this;
        }

        public GraphicsRegistrationBuilder WithDisplaySource(Func<IObjectResolver, IGraphicsDisplaySource> factory)
        {
            _options.SetDisplaySourceFactory(factory);
            return this;
        }

        public GraphicsRegistrationBuilder WithInitialSnapshot(
            GraphicsSettingsSnapshot snapshot,
            bool applyExpensiveChanges = true
        )
        {
            _options.SetInitialSnapshot(snapshot, applyExpensiveChanges);
            return this;
        }

        public GraphicsRegistrationBuilder Configure(Action<IGraphicsService> configure)
        {
            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class GraphicsRegistrationOptions
    {
        private DisplayFullScreenMode _preferredFullScreenMode = DisplayFullScreenMode.FullScreenWindow;
        private IGraphicsApplier? _applier;
        private Func<IObjectResolver, IGraphicsApplier>? _applierFactory;
        private IGraphicsDisplaySource? _displaySource;
        private Func<IObjectResolver, IGraphicsDisplaySource>? _displaySourceFactory;
        private GraphicsSettingsSnapshot? _initialSnapshot;
        private bool _applyExpensiveChanges = true;
        private List<Action<IGraphicsService>>? _configurers;

        public void SetPreferredFullScreenMode(DisplayFullScreenMode mode)
        {
            if (
                mode != DisplayFullScreenMode.ExclusiveFullScreen
                && mode != DisplayFullScreenMode.FullScreenWindow
                && mode != DisplayFullScreenMode.MaximizedWindow
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(mode),
                    mode,
                    "Preferred full-screen mode must be a non-windowed DisplayFullScreenMode."
                );
            }

            _preferredFullScreenMode = mode;
        }

        public void SetApplier(IGraphicsApplier applier)
        {
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
            _applierFactory = null;
        }

        public void SetApplierFactory(Func<IObjectResolver, IGraphicsApplier> factory)
        {
            _applierFactory = factory ?? throw new ArgumentNullException(nameof(factory));
            _applier = null;
        }

        public void SetDisplaySource(IGraphicsDisplaySource displaySource)
        {
            _displaySource = displaySource ?? throw new ArgumentNullException(nameof(displaySource));
            _displaySourceFactory = null;
        }

        public void SetDisplaySourceFactory(Func<IObjectResolver, IGraphicsDisplaySource> factory)
        {
            _displaySourceFactory = factory ?? throw new ArgumentNullException(nameof(factory));
            _displaySource = null;
        }

        public void SetInitialSnapshot(GraphicsSettingsSnapshot snapshot, bool applyExpensiveChanges)
        {
            if (snapshot.Resolution.Width <= 0 || snapshot.Resolution.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(snapshot),
                    snapshot,
                    "Snapshot resolution width and height must be positive."
                );
            }

            if (!Enum.IsDefined(typeof(DisplayFullScreenMode), snapshot.FullScreenMode))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(snapshot),
                    snapshot.FullScreenMode,
                    "Snapshot FullScreenMode must be a defined DisplayFullScreenMode value."
                );
            }

            _initialSnapshot = snapshot;
            _applyExpensiveChanges = applyExpensiveChanges;
        }

        public void AddConfigure(Action<IGraphicsService> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _configurers ??= new List<Action<IGraphicsService>>(2);
            _configurers.Add(configure);
        }

        public GraphicsService Build(IObjectResolver resolver)
        {
            if (resolver is null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            try
            {
                var applier = _applierFactory is not null
                    ? _applierFactory(resolver)
                    : _applier ?? new UnityGraphicsApplier();
                var displaySource = _displaySourceFactory is not null
                    ? _displaySourceFactory(resolver)
                    : _displaySource ?? new UnityGraphicsDisplaySource();

                var builder = GraphicsService
                    .Create(applier, displaySource)
                    .WithPreferredFullScreenMode(_preferredFullScreenMode);

                if (_initialSnapshot.HasValue)
                {
                    builder.WithInitialSnapshot(_initialSnapshot.Value, _applyExpensiveChanges);
                }

                if (_configurers is not null)
                {
                    for (var i = 0; i < _configurers.Count; i++)
                    {
                        builder.Configure(_configurers[i]);
                    }
                }

                return builder.Build();
            }
            finally
            {
                _applier = null;
                _applierFactory = null;
                _displaySource = null;
                _displaySourceFactory = null;
                _initialSnapshot = null;
                _configurers = null;
            }
        }
    }
}

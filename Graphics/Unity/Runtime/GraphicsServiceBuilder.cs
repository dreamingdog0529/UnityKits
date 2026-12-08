using System;
using System.Collections.Generic;

namespace UnityKits.Graphics
{
    public sealed class GraphicsServiceBuilder
    {
        private const int InitialConfigurerCapacity = 2;

        private readonly IGraphicsApplier _applier;
        private readonly IGraphicsDisplaySource _displaySource;

        private DisplayFullScreenMode _preferredFullScreenMode = DisplayFullScreenMode.FullScreenWindow;
        private GraphicsSettingsSnapshot? _initialSnapshot;
        private bool _applyExpensiveChanges = true;
        private List<Action<IGraphicsService>>? _configurers;

        public GraphicsServiceBuilder(IGraphicsApplier applier, IGraphicsDisplaySource displaySource)
        {
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
            _displaySource = displaySource ?? throw new ArgumentNullException(nameof(displaySource));
        }

        public GraphicsServiceBuilder WithPreferredFullScreenMode(DisplayFullScreenMode mode)
        {
            _preferredFullScreenMode = GraphicsService.ValidatePreferredFullScreenMode(mode, nameof(mode));
            return this;
        }

        public GraphicsServiceBuilder WithInitialSnapshot(
            GraphicsSettingsSnapshot snapshot,
            bool applyExpensiveChanges = true
        )
        {
            GraphicsService.ValidateResolution(snapshot.Resolution, nameof(snapshot));
            GraphicsService.ValidateFullScreenMode(snapshot.FullScreenMode, nameof(snapshot));

            _initialSnapshot = snapshot;
            _applyExpensiveChanges = applyExpensiveChanges;
            return this;
        }

        public GraphicsServiceBuilder Configure(Action<IGraphicsService> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _configurers ??= new List<Action<IGraphicsService>>(InitialConfigurerCapacity);
            _configurers.Add(configure);
            return this;
        }

        public GraphicsService Build()
        {
            var service = new GraphicsService(_applier, _displaySource, _preferredFullScreenMode);
            if (_initialSnapshot.HasValue || _configurers is not null)
            {
                service.BeginBatchCore();
                var succeeded = false;
                try
                {
                    if (_initialSnapshot.HasValue)
                    {
                        service.ApplySnapshot(_initialSnapshot.Value, _applyExpensiveChanges);
                    }

                    if (_configurers is not null)
                    {
                        for (var i = 0; i < _configurers.Count; i++)
                        {
                            _configurers[i](service);
                        }
                    }

                    succeeded = true;
                }
                finally
                {
                    if (succeeded)
                    {
                        service.EndBatch();
                    }
                    else
                    {
                        service.DiscardBatch();
                    }
                }
            }

            return service;
        }
    }
}

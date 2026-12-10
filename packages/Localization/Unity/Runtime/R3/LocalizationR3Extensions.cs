using System;
using System.Collections.Generic;
using System.Threading;
using R3;

namespace UnityKits.Localization.R3
{
    public static class LocalizationR3Extensions
    {
        public static Observable<LocaleCode> ObserveLocale(this ILocalizer localizer, bool replayCurrent = true)
        {
            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            return new LocalizerStateObservable<LocaleCode>(localizer, static (_, locale) => locale, replayCurrent);
        }

        public static Observable<string> ObserveText(this ILocalizer localizer, TextKey key, bool replayCurrent = true)
        {
            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            return new LocalizerStateObservable<string>(localizer, (loc, _) => loc.Get(key), replayCurrent);
        }

        public static Observable<string> ObserveText(
            this ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider,
            bool replayCurrent = true
        )
        {
            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            if (argsProvider is null)
            {
                throw new ArgumentNullException(nameof(argsProvider));
            }

            return new LocalizerStateObservable<string>(
                localizer,
                (loc, _) => loc.Format(key, argsProvider()),
                replayCurrent
            );
        }

        public static Observable<ResolvedFont> ObserveFont(this ILocalizer localizer, bool replayCurrent = true)
        {
            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            return new LocalizerStateObservable<ResolvedFont>(
                localizer,
                static (loc, locale) => loc.TryGetFont(locale, out var font) ? font : default,
                replayCurrent
            );
        }

        private sealed class LocalizerStateObservable<T> : Observable<T>
        {
            private readonly ILocalizer _localizer;
            private readonly Func<ILocalizer, LocaleCode, T> _selector;
            private readonly bool _replayCurrent;

            public LocalizerStateObservable(
                ILocalizer localizer,
                Func<ILocalizer, LocaleCode, T> selector,
                bool replayCurrent
            )
            {
                _localizer = localizer;
                _selector = selector;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<T> observer)
            {
                var subscription = new Subscription(_localizer, _selector, observer, _replayCurrent);
                if (_replayCurrent)
                {
                    try
                    {
                        subscription.ReplayAndDrain(_selector(_localizer, _localizer.CurrentLocale));
                    }
                    catch
                    {
                        subscription.Dispose();
                        throw;
                    }
                }

                if (observer.IsDisposed)
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }

                return subscription;
            }

            private sealed class Subscription : IDisposable
            {
                private readonly object _syncRoot = new();
                private ILocalizer? _localizer;
                private Func<ILocalizer, LocaleCode, T>? _selector;
                private Observer<T>? _observer;
                private Action<LocaleCode>? _handler;
                private Queue<T>? _replayBuffer;
                private bool _replaying;

                public Subscription(
                    ILocalizer localizer,
                    Func<ILocalizer, LocaleCode, T> selector,
                    Observer<T> observer,
                    bool replayCurrent
                )
                {
                    _localizer = localizer;
                    _selector = selector;
                    _observer = observer;
                    _replaying = replayCurrent;
                    _handler = OnLocaleChanged;
                    localizer.LocaleChanged += _handler;
                }

                public void ReplayAndDrain(T initialValue)
                {
                    var current = initialValue;
                    var hasCurrent = true;

                    while (hasCurrent)
                    {
                        Observer<T>? observer;
                        lock (_syncRoot)
                        {
                            observer = _observer;
                            if (observer is null || observer.IsDisposed)
                            {
                                _replaying = false;
                                _replayBuffer = null;
                                return;
                            }
                        }

                        observer.OnNext(current);

                        lock (_syncRoot)
                        {
                            if (_replayBuffer is not null && _replayBuffer.Count > 0)
                            {
                                current = _replayBuffer.Dequeue();
                                hasCurrent = true;
                            }
                            else
                            {
                                _replaying = false;
                                _replayBuffer = null;
                                hasCurrent = false;
                            }
                        }
                    }
                }

                public void Dispose()
                {
                    var handler = Interlocked.Exchange(ref _handler, null);
                    if (handler is null)
                    {
                        return;
                    }

                    lock (_syncRoot)
                    {
                        _observer = null;
                        _selector = null;
                        _replayBuffer = null;
                        _replaying = false;
                    }

                    var localizer = Interlocked.Exchange(ref _localizer, null);
                    if (localizer is not null)
                    {
                        localizer.LocaleChanged -= handler;
                    }
                }

                private void OnLocaleChanged(LocaleCode locale)
                {
                    Observer<T>? observer;
                    ILocalizer? localizer;
                    Func<ILocalizer, LocaleCode, T>? selector;

                    lock (_syncRoot)
                    {
                        observer = _observer;
                        localizer = _localizer;
                        selector = _selector;
                        if (observer is null || observer.IsDisposed || localizer is null || selector is null)
                        {
                            return;
                        }
                    }

                    var value = selector(localizer, locale);

                    lock (_syncRoot)
                    {
                        observer = _observer;
                        if (observer is null || observer.IsDisposed)
                        {
                            return;
                        }

                        if (_replaying)
                        {
                            _replayBuffer ??= new Queue<T>();
                            _replayBuffer.Enqueue(value);
                            return;
                        }
                    }

                    observer.OnNext(value);
                }
            }
        }
    }
}

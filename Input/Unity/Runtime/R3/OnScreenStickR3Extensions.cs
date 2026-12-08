using System;
using System.Threading;
using R3;
using UnityEngine;

namespace UnityKits.Input.OnScreenControls.R3
{
    public static class OnScreenStickR3Extensions
    {
        public static Observable<Vector2> ObserveValue(this OnScreenStickElement stick, bool replayCurrent = true)
        {
            if (stick is null)
            {
                throw new ArgumentNullException(nameof(stick));
            }

            return new StickValueObservable(stick, replayCurrent);
        }

        public static Observable<bool> ObserveIsPressed(this OnScreenStickElement stick, bool replayCurrent = true)
        {
            if (stick is null)
            {
                throw new ArgumentNullException(nameof(stick));
            }

            return new StickPressedObservable(stick, replayCurrent);
        }

        private sealed class StickValueObservable : Observable<Vector2>
        {
            private readonly OnScreenStickElement _stick;
            private readonly bool _replayCurrent;

            public StickValueObservable(OnScreenStickElement stick, bool replayCurrent)
            {
                _stick = stick;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<Vector2> observer)
            {
                return new ValueSubscription(_stick, observer, _replayCurrent);
            }

            private sealed class ValueSubscription : IDisposable
            {
                private OnScreenStickElement? _stick;
                private Action<Vector2>? _handler;
                private Observer<Vector2>? _observer;

                public ValueSubscription(OnScreenStickElement stick, Observer<Vector2> observer, bool replayCurrent)
                {
                    _stick = stick;
                    _observer = observer;
                    _handler = OnValueChanged;
                    stick.ValueChanged += _handler;

                    if (replayCurrent)
                    {
                        try
                        {
                            observer.OnNext(stick.Value);
                        }
                        catch
                        {
                            Dispose();
                            throw;
                        }
                    }
                }

                public void Dispose()
                {
                    var stick = Interlocked.Exchange(ref _stick, null);
                    var handler = Interlocked.Exchange(ref _handler, null);
                    Interlocked.Exchange(ref _observer, null);

                    if (stick is not null && handler is not null)
                    {
                        stick.ValueChanged -= handler;
                    }
                }

                private void OnValueChanged(Vector2 value)
                {
                    _observer?.OnNext(value);
                }
            }
        }

        private sealed class StickPressedObservable : Observable<bool>
        {
            private readonly OnScreenStickElement _stick;
            private readonly bool _replayCurrent;

            public StickPressedObservable(OnScreenStickElement stick, bool replayCurrent)
            {
                _stick = stick;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<bool> observer)
            {
                return new PressedSubscription(_stick, observer, _replayCurrent);
            }

            private sealed class PressedSubscription : IDisposable
            {
                private OnScreenStickElement? _stick;
                private Action<bool>? _handler;
                private Observer<bool>? _observer;

                public PressedSubscription(OnScreenStickElement stick, Observer<bool> observer, bool replayCurrent)
                {
                    _stick = stick;
                    _observer = observer;
                    _handler = OnPressedChanged;
                    stick.PressedChanged += _handler;

                    if (replayCurrent)
                    {
                        try
                        {
                            observer.OnNext(stick.IsPressed);
                        }
                        catch
                        {
                            Dispose();
                            throw;
                        }
                    }
                }

                public void Dispose()
                {
                    var stick = Interlocked.Exchange(ref _stick, null);
                    var handler = Interlocked.Exchange(ref _handler, null);
                    Interlocked.Exchange(ref _observer, null);

                    if (stick is not null && handler is not null)
                    {
                        stick.PressedChanged -= handler;
                    }
                }

                private void OnPressedChanged(bool pressed)
                {
                    _observer?.OnNext(pressed);
                }
            }
        }
    }
}

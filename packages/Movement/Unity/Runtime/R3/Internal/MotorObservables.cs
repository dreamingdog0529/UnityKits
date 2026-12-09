using System;
using System.Threading;
using R3;

namespace UnityKits.Movement.R3
{
    // コア側に Subject や ReactiveProperty を常駐させない。購読中のみイベントへ接続して未購読コストとリークを防ぐため。
    internal sealed class MotorIsGroundedObservable : Observable<bool>
    {
        private readonly CharacterMotor _motor;
        private readonly bool _replayCurrent;

        public MotorIsGroundedObservable(CharacterMotor motor, bool replayCurrent)
        {
            _motor = motor;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_motor.IsGrounded);
            }

            return new Subscription(_motor, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private CharacterMotor _motor;
            private Action<bool> _handler;

            public Subscription(CharacterMotor motor, Observer<bool> observer)
            {
                _motor = motor;
                _handler = observer.OnNext;
                motor.GroundedChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler == null)
                {
                    return;
                }

                var motor = Interlocked.Exchange(ref _motor, null);
                if (!ReferenceEquals(motor, null))
                {
                    motor.GroundedChanged -= handler;
                }
            }
        }
    }

    internal sealed class MotorIsCrouchingObservable : Observable<bool>
    {
        private readonly CharacterMotor _motor;
        private readonly bool _replayCurrent;

        public MotorIsCrouchingObservable(CharacterMotor motor, bool replayCurrent)
        {
            _motor = motor;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_motor.IsCrouching);
            }

            return new Subscription(_motor, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private CharacterMotor _motor;
            private Action<bool> _handler;

            public Subscription(CharacterMotor motor, Observer<bool> observer)
            {
                _motor = motor;
                _handler = observer.OnNext;
                motor.CrouchingChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler == null)
                {
                    return;
                }

                var motor = Interlocked.Exchange(ref _motor, null);
                if (!ReferenceEquals(motor, null))
                {
                    motor.CrouchingChanged -= handler;
                }
            }
        }
    }

    internal sealed class MotorRemainingJumpsObservable : Observable<int>
    {
        private readonly CharacterMotor _motor;
        private readonly bool _replayCurrent;

        public MotorRemainingJumpsObservable(CharacterMotor motor, bool replayCurrent)
        {
            _motor = motor;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<int> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_motor.RemainingJumps);
            }

            return new Subscription(_motor, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private CharacterMotor _motor;
            private Action<int> _handler;

            public Subscription(CharacterMotor motor, Observer<int> observer)
            {
                _motor = motor;
                _handler = observer.OnNext;
                motor.RemainingJumpsChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler == null)
                {
                    return;
                }

                var motor = Interlocked.Exchange(ref _motor, null);
                if (!ReferenceEquals(motor, null))
                {
                    motor.RemainingJumpsChanged -= handler;
                }
            }
        }
    }

    internal sealed class MotorLandedObservable : Observable<LandingInfo>
    {
        private readonly CharacterMotor _motor;

        public MotorLandedObservable(CharacterMotor motor)
        {
            _motor = motor;
        }

        protected override IDisposable SubscribeCore(Observer<LandingInfo> observer)
        {
            return new Subscription(_motor, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private CharacterMotor _motor;
            private Action<LandingInfo> _handler;

            public Subscription(CharacterMotor motor, Observer<LandingInfo> observer)
            {
                _motor = motor;
                _handler = observer.OnNext;
                motor.Landed += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler == null)
                {
                    return;
                }

                var motor = Interlocked.Exchange(ref _motor, null);
                if (!ReferenceEquals(motor, null))
                {
                    motor.Landed -= handler;
                }
            }
        }
    }

    internal sealed class MotorContactsObservable : Observable<MotorContact>
    {
        private readonly CharacterMotor _motor;

        public MotorContactsObservable(CharacterMotor motor)
        {
            _motor = motor;
        }

        protected override IDisposable SubscribeCore(Observer<MotorContact> observer)
        {
            return new Subscription(_motor, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private CharacterMotor _motor;
            private Action<MotorContact> _handler;

            public Subscription(CharacterMotor motor, Observer<MotorContact> observer)
            {
                _motor = motor;
                _handler = observer.OnNext;
                motor.ContactChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler == null)
                {
                    return;
                }

                var motor = Interlocked.Exchange(ref _motor, null);
                if (!ReferenceEquals(motor, null))
                {
                    motor.ContactChanged -= handler;
                }
            }
        }
    }
}

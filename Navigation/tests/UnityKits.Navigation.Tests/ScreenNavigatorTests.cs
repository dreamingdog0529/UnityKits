using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests
{
    [TestFixture]
    public sealed class ScreenNavigatorTests
    {
        private sealed class HomeRoute : ScreenRoute { }

        private sealed class DetailRoute : ScreenRoute
        {
            public DetailRoute(int id) => Id = id;

            public int Id { get; }
        }

        private sealed class SettingsRoute : ScreenRoute { }

        private sealed class ConfirmRoute : ScreenRoute<bool>
        {
            public ConfirmRoute(string message) => Message = message;

            public string Message { get; }
        }

        private sealed class RecordingPresentation : IScreenPresentation
        {
            public bool IsShown { get; private set; }

            public bool IsInputBlocked { get; private set; }

            public int ShowCount { get; private set; }

            public int HideCount { get; private set; }

            public ValueTask ShowAsync(CancellationToken cancellationToken = default)
            {
                IsShown = true;
                ShowCount++;
                return default;
            }

            public ValueTask HideAsync(CancellationToken cancellationToken = default)
            {
                IsShown = false;
                HideCount++;
                return default;
            }

            public void SetInputBlocked(bool isBlocked) => IsInputBlocked = isBlocked;
        }

        private sealed class HomeScreen : Screen<HomeRoute>
        {
            public bool EnteredFromHistory { get; private set; }

            public string? RestoredText { get; private set; }

            public string StateToSave { get; set; } = "saved-home";

            public int ExitCount { get; private set; }

            public override ValueTask OnEnterAsync(
                HomeRoute route,
                ScreenEnterContext context,
                CancellationToken cancellationToken
            )
            {
                EnteredFromHistory = context.IsHistoryReturn;
                if (context.TryGetRestoredState<string>(out var state))
                {
                    RestoredText = state;
                }

                return default;
            }

            public override ValueTask OnExitAsync(CancellationToken cancellationToken)
            {
                ExitCount++;
                return default;
            }

            protected internal override object? CaptureState() => StateToSave;
        }

        private sealed class DetailScreen : Screen<DetailRoute>
        {
            private readonly LowerScreenPolicy _policy;
            private readonly Func<BackHandling>? _onBack;

            public DetailScreen(
                LowerScreenPolicy policy = LowerScreenPolicy.KeepVisible,
                Func<BackHandling>? onBack = null
            )
            {
                _policy = policy;
                _onBack = onBack;
            }

            public override LowerScreenPolicy LowerScreenPolicy => _policy;

            public override ValueTask<BackHandling> OnBackAsync(CancellationToken cancellationToken) =>
                new(_onBack is not null ? _onBack() : BackHandling.Propagate);
        }

        private sealed class SettingsScreen : Screen<SettingsRoute>
        {
            public override LowerScreenPolicy LowerScreenPolicy => LowerScreenPolicy.Hide;
        }

        private sealed class ConfirmScreen : Screen<ConfirmRoute, bool>
        {
            public void Confirm(bool value) => Complete(value);

            public void Cancel() => Dismiss();
        }

        [Test]
        public async Task LowerScreenPolicies_KeepVisible_Hide_And_ReleaseRestoreState()
        {
            HomeScreen? latestHome = null;
            RecordingPresentation? latestHomePres = null;
            var homeCreateCount = 0;

            await using var nav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(
                    () =>
                    {
                        homeCreateCount++;
                        latestHome = new HomeScreen();
                        return latestHome;
                    },
                    _ => latestHomePres = new RecordingPresentation()
                )
                .Add<DetailRoute>(
                    () => new DetailScreen(LowerScreenPolicy.KeepVisible),
                    _ => new RecordingPresentation()
                )
                .Add<SettingsRoute>(() => new SettingsScreen(), _ => new RecordingPresentation())
                .Build();

            await nav.PushAsync(new HomeRoute());
            Assert.That(latestHomePres!.IsShown, Is.True);
            Assert.That(latestHomePres.IsInputBlocked, Is.False);

            // KeepVisible keeps home shown but blocks input
            await nav.PushAsync(new DetailRoute(1));
            Assert.That(latestHomePres.IsShown, Is.True);
            Assert.That(latestHomePres.IsInputBlocked, Is.True);

            await nav.PopAsync();
            Assert.That(latestHomePres.IsShown, Is.True);
            Assert.That(latestHomePres.IsInputBlocked, Is.False);

            // Hide hides home
            await nav.PushAsync(new SettingsRoute());
            Assert.That(latestHomePres.IsShown, Is.False);

            await nav.PopAsync();
            Assert.That(latestHomePres.IsShown, Is.True);
            Assert.That(homeCreateCount, Is.EqualTo(1));

            // Release teardowns and recreates with restored state
            await using var releaseNav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => latestHome = new HomeScreen(), _ => new RecordingPresentation())
                .Add<DetailRoute>(() => new DetailScreen(LowerScreenPolicy.Release), _ => new RecordingPresentation())
                .Build();

            await releaseNav.PushAsync(new HomeRoute());
            var firstHome = latestHome!;
            firstHome.StateToSave = "scroll=99";

            await releaseNav.PushAsync(new DetailRoute(2));
            Assert.That(firstHome.ExitCount, Is.EqualTo(1));

            await releaseNav.PopAsync();
            Assert.That(latestHome, Is.Not.SameAs(firstHome));
            Assert.That(latestHome!.EnteredFromHistory, Is.True);
            Assert.That(latestHome.RestoredText, Is.EqualTo("scroll=99"));
        }

        [Test]
        public async Task CallAsync_Complete_Dismiss_BackAndCancellation()
        {
            ConfirmScreen? activeConfirm = null;
            await using var nav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => new HomeScreen())
                .Add<ConfirmRoute>(() => activeConfirm = new ConfirmScreen())
                .Build();

            // Result routes cannot be pushed directly
            Assert.ThrowsAsync<ArgumentException>(async () => await nav.PushAsync(new ConfirmRoute("bad")));

            await nav.PushAsync(new HomeRoute());

            // Complete with value
            var callTask = nav.CallAsync(new ConfirmRoute("ok?")).AsTask();
            Assert.That(nav.Count, Is.EqualTo(2));
            activeConfirm!.Confirm(true);
            var result = await callTask;
            Assert.That(result.HasValue, Is.True);
            Assert.That(result.Value, Is.True);
            Assert.That(nav.Count, Is.EqualTo(1));

            // Dismiss via back input
            var dismissTask = nav.CallAsync(new ConfirmRoute("dismiss?")).AsTask();
            Assert.That(await nav.TryGoBackAsync(), Is.True);
            var dismissed = await dismissTask;
            Assert.That(dismissed.HasValue, Is.False);
            Assert.That(nav.Count, Is.EqualTo(1));

            // Caller cancellation
            using var cts = new CancellationTokenSource();
            var cancelTask = nav.CallAsync(new ConfirmRoute("cancel?"), cts.Token).AsTask();
            cts.Cancel();
            Assert.ThrowsAsync<TaskCanceledException>(async () => await cancelTask);
            Assert.That(nav.Count, Is.EqualTo(1));
        }

        [Test]
        public async Task PopToAsync_ClearAsync_AndEvents()
        {
            var stackCounts = new List<int>();
            var transitions = new List<ScreenTransitionEvent>();

            await using var nav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => new HomeScreen())
                .Add<DetailRoute>(() => new DetailScreen())
                .Add<SettingsRoute>(() => new SettingsScreen())
                .Build();

            nav.StackChanged += s => stackCounts.Add(s.Count);
            nav.TransitionCompleted += e => transitions.Add(e);

            await nav.PushAsync(new HomeRoute());
            await nav.PushAsync(new DetailRoute(1));
            await nav.PushAsync(new SettingsRoute());

            Assert.That(await nav.TryPopToAsync<ConfirmRoute>(), Is.False);
            await nav.PopToAsync<HomeRoute>();
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.InstanceOf<HomeRoute>());

            await nav.ClearAsync();
            Assert.That(nav.Count, Is.EqualTo(0));
            Assert.That(nav.Current, Is.Null);
            Assert.That(stackCounts[^1], Is.EqualTo(0));
            Assert.That(transitions.Count, Is.EqualTo(5));
        }

        private sealed class VoidCallRoute : ScreenRoute { }

        private sealed class VoidCallScreen : Screen<VoidCallRoute> { }

        private sealed class AutoCompleteConfirmScreen : Screen<ConfirmRoute, bool>
        {
            private readonly bool _completeInEnter;
            private readonly bool _dismissInBack;

            public AutoCompleteConfirmScreen(bool completeInEnter = false, bool dismissInBack = false)
            {
                _completeInEnter = completeInEnter;
                _dismissInBack = dismissInBack;
            }

            public override ValueTask OnEnterAsync(
                ConfirmRoute route,
                ScreenEnterContext context,
                CancellationToken cancellationToken
            )
            {
                if (_completeInEnter)
                {
                    Complete(true);
                }

                return default;
            }

            public override ValueTask<BackHandling> OnBackAsync(CancellationToken cancellationToken)
            {
                if (_dismissInBack)
                {
                    Dismiss();
                }

                return new ValueTask<BackHandling>(BackHandling.Propagate);
            }
        }

        [Test]
        public async Task ValidationAndEmptyStackGuards()
        {
            Assert.Throws<ArgumentNullException>(() => new ScreenNavigator(null!));
            Assert.Throws<ArgumentException>(() => new ScreenNavigator(new ScreenRegistration[] { null! }));
            Assert.Throws<InvalidOperationException>(() =>
                ScreenNavigator
                    .Create()
                    .Add<HomeRoute>(() => new HomeScreen())
                    .Add<HomeRoute>(() => new HomeScreen())
                    .Build()
            );

            await using var nav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => new HomeScreen())
                .Add<ConfirmRoute>(() => new ConfirmScreen())
                .Build();

            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.PushAsync(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.ReplaceAsync(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.ResetAsync(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.CallAsync((ScreenRoute)null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.CallAsync<bool>(null!));

            Assert.ThrowsAsync<ArgumentException>(async () => await nav.ReplaceAsync(new ConfirmRoute("bad")));
            Assert.ThrowsAsync<ArgumentException>(async () => await nav.ResetAsync(new ConfirmRoute("bad")));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PushAsync(new SettingsRoute()));

            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PopAsync());
            Assert.That(await nav.TryPopAsync(), Is.False);
            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PopToAsync<HomeRoute>());
            Assert.That(await nav.TryGoBackAsync(), Is.False);

            await nav.ClearAsync();
            await nav.TrimHistoryAsync();
            Assert.That(nav.Count, Is.EqualTo(0));
        }

        [Test]
        public async Task ReplaceResetTrimHistory_ManagesStackAndDismissesActiveCall()
        {
            await using var nav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => new HomeScreen())
                .Add<DetailRoute>(() => new DetailScreen())
                .Add<SettingsRoute>(() => new SettingsScreen())
                .Add<ConfirmRoute>(() => new ConfirmScreen())
                .Build();

            await nav.PushAsync(new HomeRoute());
            var callTask = nav.CallAsync(new ConfirmRoute("replace me")).AsTask();
            Assert.That(nav.Count, Is.EqualTo(2));

            await nav.ReplaceAsync(new DetailRoute(1));
            var replaceResult = await callTask;
            Assert.That(replaceResult.HasValue, Is.False);
            Assert.That(nav.Count, Is.EqualTo(2));
            Assert.That(nav.Current, Is.InstanceOf<DetailRoute>());

            await nav.PushAsync(new SettingsRoute());
            await nav.TrimHistoryAsync();
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.InstanceOf<SettingsRoute>());

            var callTask2 = nav.CallAsync(new ConfirmRoute("reset me")).AsTask();
            await nav.ResetAsync(new HomeRoute());
            var resetResult = await callTask2;
            Assert.That(resetResult.HasValue, Is.False);
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.InstanceOf<HomeRoute>());
        }

        [Test]
        public async Task CallAsync_VoidOverload_CompleteInEnter_AndDismissInBackDoesNotDoublePop()
        {
            await using var nav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => new HomeScreen())
                .Add<DetailRoute>(() => new DetailScreen())
                .Add<VoidCallRoute>(() => new VoidCallScreen())
                .Add<ConfirmRoute>(() => new AutoCompleteConfirmScreen(completeInEnter: true))
                .Build();

            await nav.PushAsync(new HomeRoute());

            var enterResult = await nav.CallAsync(new ConfirmRoute("instant"));
            Assert.That(enterResult.HasValue, Is.True);
            Assert.That(enterResult.Value, Is.True);
            Assert.That(nav.Count, Is.EqualTo(1));

            var voidCall = nav.CallAsync(new VoidCallRoute()).AsTask();
            Assert.That(nav.Count, Is.EqualTo(2));
            Assert.That(await nav.TryGoBackAsync(), Is.True);
            await voidCall;
            Assert.That(nav.Count, Is.EqualTo(1));

            // Dismiss inside OnBackAsync returning Propagate must not pop the screen underneath
            await using var backNav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => new HomeScreen())
                .Add<DetailRoute>(() => new DetailScreen())
                .Add<ConfirmRoute>(() => new AutoCompleteConfirmScreen(dismissInBack: true))
                .Build();

            await backNav.PushAsync(new HomeRoute());
            await backNav.PushAsync(new DetailRoute(1));
            var backCall = backNav.CallAsync(new ConfirmRoute("back-dismiss")).AsTask();
            Assert.That(backNav.Count, Is.EqualTo(3));

            Assert.That(await backNav.TryGoBackAsync(), Is.True);
            var backResult = await backCall;
            Assert.That(backResult.HasValue, Is.False);
            Assert.That(backNav.Count, Is.EqualTo(2));
            Assert.That(backNav.Current, Is.InstanceOf<DetailRoute>());
        }

        [Test]
        public async Task DisposeAsync_CompletesActiveCalls_NotifiesStack_AndThrowsAfterDispose()
        {
            var nav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => new HomeScreen())
                .Add<ConfirmRoute>(() => new ConfirmScreen())
                .Build();

            var stackCounts = new List<int>();
            nav.StackChanged += s => stackCounts.Add(s.Count);

            await nav.PushAsync(new HomeRoute());
            var callTask = nav.CallAsync(new ConfirmRoute("disposing")).AsTask();
            Assert.That(nav.Count, Is.EqualTo(2));

            await nav.DisposeAsync();
            await nav.DisposeAsync();

            var result = await callTask;
            Assert.That(result.HasValue, Is.False);
            Assert.That(nav.Count, Is.EqualTo(0));
            Assert.That(stackCounts[^1], Is.EqualTo(0));

            Assert.ThrowsAsync<ObjectDisposedException>(async () => await nav.PushAsync(new HomeRoute()));
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await nav.TryGoBackAsync());
        }

        [Test]
        public async Task EventException_DuringTransition_ResetsIsTransitioning()
        {
            await using var nav = ScreenNavigator.Create().Add<HomeRoute>(() => new HomeScreen()).Build();
            var throwOnce = true;
            nav.IsTransitioningChanged += isTransitioning =>
            {
                if (isTransitioning && throwOnce)
                {
                    throwOnce = false;
                    throw new InvalidOperationException("listener boom");
                }
            };

            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PushAsync(new HomeRoute()));
            Assert.That(nav.IsTransitioning, Is.False);

            await nav.PushAsync(new HomeRoute());
            Assert.That(nav.Count, Is.EqualTo(1));
        }

        [Test]
        public void ScreenResult_TransitionEvent_AndRegistrationGuards()
        {
            var some1 = ScreenResult.FromValue(42);
            var some2 = ScreenResult.FromValue(42);
            var none = ScreenResult.None<int>();

            Assert.That(some1.HasValue, Is.True);
            Assert.That(some1.Value, Is.EqualTo(42));
            Assert.That(some1.TryGetValue(out var v), Is.True);
            Assert.That(v, Is.EqualTo(42));
            Assert.That(some1.GetValueOrDefault(99), Is.EqualTo(42));
            Assert.That(some1 == some2, Is.True);
            Assert.That(some1.GetHashCode(), Is.EqualTo(some2.GetHashCode()));

            Assert.That(none.HasValue, Is.False);
            Assert.Throws<InvalidOperationException>(() => _ = none.Value);
            Assert.That(none.TryGetValue(out _), Is.False);
            Assert.That(none.GetValueOrDefault(99), Is.EqualTo(99));
            Assert.That(some1 != none, Is.True);

            var r1 = new HomeRoute();
            var r2 = new DetailRoute(1);
            var ev1 = new ScreenTransitionEvent(NavigationMode.Push, r1, r2, 2);
            var ev2 = new ScreenTransitionEvent(NavigationMode.Push, r1, r2, 2);
            Assert.That(ev1 == ev2, Is.True);
            Assert.That(ev1.GetHashCode(), Is.EqualTo(ev2.GetHashCode()));

            Assert.Throws<ArgumentNullException>(() => ScreenRegistration.Create(null!, _ => default));
            Assert.Throws<ArgumentException>(() => ScreenRegistration.Create(typeof(string), _ => default));
            Assert.Throws<ArgumentNullException>(() => ScreenRegistration.Create(typeof(HomeRoute), null!));

            var teardownCalled = false;
            var reg = ScreenRegistration.FromFactory<HomeRoute>(
                () => new HomeScreen(),
                _ => throw new InvalidOperationException("pres failed"),
                _ => teardownCalled = true
            );
            var nav2 = new ScreenNavigator(new[] { reg });
            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav2.PushAsync(new HomeRoute()));
            Assert.That(teardownCalled, Is.True);
            nav2.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}

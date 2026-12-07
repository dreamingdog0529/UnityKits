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
    }
}

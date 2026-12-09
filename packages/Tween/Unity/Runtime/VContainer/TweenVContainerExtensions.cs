using System;
using VContainer;

namespace UnityKits.Tween
{
    public static class TweenVContainerExtensions
    {
        public static RegistrationBuilder RegisterTweenRunner(
            this IContainerBuilder builder,
            Lifetime lifetime = Lifetime.Scoped
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            return builder.Register(
                _ =>
                {
                    var runner = new TweenRunner();
                    TweenPlayerLoopDriver.AttachRunner(runner);
                    return runner;
                },
                lifetime
            );
        }
    }
}

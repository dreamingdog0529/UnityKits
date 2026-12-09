using System;
using Microsoft.Extensions.Logging;
using VContainer;

namespace UnityKits.Movement.VContainer
{
    public static class MovementVContainerExtensions
    {
        public static RegistrationBuilder RegisterCharacterMotor(this IContainerBuilder builder, CharacterMotor motor)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (motor == null)
            {
                throw new ArgumentNullException(nameof(motor));
            }

            var registration = builder.RegisterInstance(motor);
            builder.RegisterBuildCallback(resolver => resolver.InjectCharacterMotor(motor));
            return registration;
        }

        public static void InjectCharacterMotor(this IObjectResolver resolver, CharacterMotor motor)
        {
            if (resolver == null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            if (motor == null)
            {
                throw new ArgumentNullException(nameof(motor));
            }

            var logger = ResolveLogger(resolver);
            motor.Construct(logger);
        }

        private static ILogger<CharacterMotor> ResolveLogger(IObjectResolver resolver)
        {
            if (
                resolver.TryResolve(typeof(ILogger<CharacterMotor>), out var resolved)
                && resolved is ILogger<CharacterMotor> typedLogger
            )
            {
                return typedLogger;
            }

            if (resolver.TryResolve(typeof(ILoggerFactory), out var factoryObj) && factoryObj is ILoggerFactory factory)
            {
                return factory.CreateLogger<CharacterMotor>();
            }

            return null;
        }
    }
}

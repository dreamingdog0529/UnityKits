using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging.Unity
{
    public static class UnityLoggingBuilderExtensions
    {
        public static ILoggingBuilder AddUnityRollingFile(
            this ILoggingBuilder builder,
            Action<RollingFileLoggerOptions>? configure = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            return builder.AddRollingFile(options =>
            {
                configure?.Invoke(options);
                if (string.IsNullOrWhiteSpace(options.LogDirectory))
                {
                    options.LogDirectory = UnityLoggingPaths.DefaultLogDirectory;
                }
            });
        }
    }
}

#nullable enable
using System.IO;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ZLogger;
using ZLogger.Unity;

namespace UnityKits.Logging
{
    public static class UnityKitsLoggerFactoryWithUnityDebug
    {
        public static ILoggerFactory CreateDefault() => CreateDefault(new LogLevelController(), new LogBuffer());

        public static ILoggerFactory CreateDefault(LogLevelController levelController, LogBuffer buffer) => UnityKitsLoggerFactory.Create(Path.Combine(Application.persistentDataPath, "Logs"), levelController, buffer, builder => builder.AddZLoggerUnityDebug());
    }
}

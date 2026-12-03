using System;
using System.IO;
using UnityEngine;
using UnityKits.SignalRouter.Hosting;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public static class UnityConnectionFilePath
    {
        public const string EnvironmentVariableName = "SIGNALROUTER_CONNECTION_FILE";

        public static string ResolveDefault()
        {
            var fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariableName);
            if (!string.IsNullOrEmpty(fromEnvironment))
            {
                return Path.GetFullPath(fromEnvironment);
            }

            if (Application.isEditor)
            {
                var projectRoot = Directory.GetParent(Application.dataPath).FullName;
                return Path.Combine(projectRoot, ".signalrouter", "connection.json");
            }

            return Path.Combine(Application.persistentDataPath, "signalrouter.json");
        }

        public static SignalRouterHostOptions CreateOptions()
        {
            return new SignalRouterHostOptions { ConnectionFilePath = ResolveDefault() };
        }
    }
}

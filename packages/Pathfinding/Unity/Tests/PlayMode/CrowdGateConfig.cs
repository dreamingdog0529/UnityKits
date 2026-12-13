using System;
using System.IO;
using UnityEngine;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    internal sealed class CrowdGateConfigSnapshot
    {
        public string ConfigPath { get; set; } = string.Empty;
        public int WarmupSteps { get; set; } = 60;
        public int SteadySteps { get; set; } = 300;
        public int TailSteps { get; set; } = 61;
        public int DrainFrames { get; set; } = 1;
        public int InjectionPayloadBytes { get; set; } = 64;
        public int ZeroAllocLoops { get; set; } = 5;
        public int SmallWorldSeed { get; set; } = 41;
        public int SmallGroundAgents { get; set; } = 32;
        public int SmallSurfaceAgents { get; set; } = 32;
        public int SmallAirAgents { get; set; } = 32;
        public int SmallGoalCount { get; set; } = 4;
    }

    internal static class CrowdGateConfigLoader
    {
        public static CrowdGateConfigSnapshot LoadFromRepoOrDefaults()
        {
            var snap = new CrowdGateConfigSnapshot();
            var repoRoot = FindRepoRoot();
            if (string.IsNullOrEmpty(repoRoot))
            {
                return snap;
            }

            var cfgPath = Path.Combine(repoRoot, "tools", "crowd-gates-config.json");
            if (!File.Exists(cfgPath))
            {
                return snap;
            }

            snap.ConfigPath = cfgPath;
            var text = File.ReadAllText(cfgPath);
            if (!text.Contains("\"schema_version\": \"lightweight-v1\"", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Unexpected crowd-gates-config.json schema at {cfgPath}");
            }

            return snap;
        }

        private static string FindRepoRoot()
        {
            var dir = Directory.GetCurrentDirectory();
            for (var i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "tools", "crowd-gates-config.json")))
                {
                    return dir;
                }

                var parent = Directory.GetParent(dir);
                dir = parent != null ? parent.FullName : string.Empty;
            }

            // Fallback relative to Application.dataPath (sandbox/Assets)
            var dataPath = Application.dataPath;
            if (!string.IsNullOrEmpty(dataPath))
            {
                var cur = Directory.GetParent(dataPath);
                for (var i = 0; i < 6 && cur != null; i++)
                {
                    if (File.Exists(Path.Combine(cur.FullName, "tools", "crowd-gates-config.json")))
                    {
                        return cur.FullName;
                    }

                    cur = cur.Parent;
                }
            }

            return string.Empty;
        }
    }
}

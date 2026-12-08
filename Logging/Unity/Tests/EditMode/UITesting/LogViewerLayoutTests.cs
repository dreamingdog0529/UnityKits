using System;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Logging.UI;
using UnityKits.UI.Testing;

namespace UnityKits.Logging.Tests
{
    public sealed class LogViewerLayoutTests
    {
        private static readonly DateTimeOffset FixedTimestamp = new(2026, 4, 1, 12, 34, 56, TimeSpan.FromHours(9));

        [Test]
        public void BuildInto_HasZeroLayoutViolationsAcrossStandardResolutions()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(
                new LogEntry(
                    FixedTimestamp.AddSeconds(-30),
                    LogLevel.Information,
                    "App.Startup",
                    "アプリケーションを起動しました"
                )
            );
            buffer.Add(
                new LogEntry(
                    FixedTimestamp.AddSeconds(-20),
                    LogLevel.Warning,
                    "Example.Network",
                    "サーバー応答が遅延しています: 842ms"
                )
            );
            buffer.Add(
                new LogEntry(
                    FixedTimestamp.AddSeconds(-10),
                    LogLevel.Error,
                    "Example.Network",
                    "接続がタイムアウトしました。長いメッセージが折り返されて見切れないか確認します。",
                    new InvalidOperationException("sample exception")
                )
            );

            foreach (Vector2Int resolution in UiLayoutTestHarness.StandardResolutions)
            {
                using var harness = new UiLayoutTestHarness(resolution);
                using var tree = LogViewerVisualTree.BuildInto(
                    harness.Root,
                    model,
                    static () => { },
                    UiLayoutTestHarness.TryGetOsFontDefinition()
                );
                tree.SetVisible(true);

                var violations = harness.Scan();
                Assert.That(
                    violations,
                    Is.Empty,
                    UiLayoutScanner.FormatReport("LogViewer", resolution.x, resolution.y, violations)
                );
            }
        }
    }
}

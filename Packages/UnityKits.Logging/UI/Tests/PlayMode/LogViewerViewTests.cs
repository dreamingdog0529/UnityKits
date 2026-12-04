using System;
using System.Collections;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityKits.Logging;
using UnityKits.Logging.UI;

namespace UnityKits.Logging.UI.Tests
{
    public sealed class LogViewerViewTests
    {
        [UnityTest]
        public IEnumerator Show_DisplaysOnlyEntriesMatchingFilters()
        {
            using var buffer = new LogBuffer();
            using var filter = new LogLevelFilter(LogLevel.Information);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Debug, "Example.Audio", "デバッグ詳細"));
            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Information, "Example.Audio", "表示される情報"));

            var gameObject = new GameObject("LogViewerViewTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                Assert.That(view.IsVisible, Is.True);
                Assert.That(view.DisplayedText, Does.Contain("表示される情報"));
                Assert.That(view.DisplayedText, Does.Not.Contain("デバッグ詳細"));

                view.Toggle();
                Assert.That(view.IsVisible, Is.False);
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Show_FormatsExceptionIntoDisplayedText()
        {
            using var buffer = new LogBuffer();
            using var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Error, "Example.Audio", "再生に失敗", new InvalidOperationException("boom")));

            var gameObject = new GameObject("LogViewerViewExceptionTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                Assert.That(view.DisplayedText, Does.Contain("再生に失敗"));
                Assert.That(view.DisplayedText, Does.Contain("InvalidOperationException"));
                Assert.That(view.DisplayedText, Does.Contain("boom"));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator LevelCycleButton_ExcludesNoneAndRecoversFromNoneToTrace()
        {
            using var buffer = new LogBuffer();
            using var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var gameObject = new GameObject("LogViewerViewCycleTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                var levelButtonTransform = gameObject.transform.Find("Panel/Header/Button_レベル");
                Assert.That(levelButtonTransform, Is.Not.Null);
                var levelButton = levelButtonTransform.GetComponent<Button>();
                Assert.That(levelButton, Is.Not.Null);

                var expectedSequence = new[] { LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical, LogLevel.Trace };
                foreach (var expected in expectedSequence)
                {
                    levelButton.onClick.Invoke();
                    Assert.That(filter.MinimumLevel, Is.EqualTo(expected));
                }

                filter.MinimumLevel = LogLevel.None;
                levelButton.onClick.Invoke();
                Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Trace));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }
    }
}

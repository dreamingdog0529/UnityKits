#nullable enable
using System;
using System.Collections;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Logging;
using UnityKits.Logging.UI;

namespace UnityKits.Logging.UI.Tests
{
    /// <summary>ログビューアの実表示（絞り込み反映）のテスト</summary>
    public sealed class LogViewerViewTests
    {
        [UnityTest]
        public IEnumerator Show_DisplaysOnlyEntriesMatchingFilters()
        {
            using var buffer = new LogBuffer();
            using var controller = new LogLevelController(LogLevel.Information);
            var model = new LogViewerModel(buffer, controller);

            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Debug, "Example.Audio", "デバッグ詳細", null));
            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Information, "Example.Audio", "表示される情報", null));

            var gameObject = new GameObject("LogViewerViewTests", typeof(LogViewerView));
            var view = gameObject.GetComponent<LogViewerView>();
            view.Initialize(model);
            view.Show();
            yield return null;

            Assert.That(view.IsVisible, Is.True);
            Assert.That(view.DisplayedText, Does.Contain("表示される情報"));
            Assert.That(view.DisplayedText, Does.Not.Contain("デバッグ詳細"));

            view.Toggle();
            Assert.That(view.IsVisible, Is.False);

            model.Dispose();
            UnityEngine.Object.Destroy(gameObject);
        }
    }
}

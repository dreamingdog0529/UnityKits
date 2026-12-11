using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Sandbox.DemoCommon.Tests.EditMode
{
    public sealed class DemoGuiLayoutTests
    {
        [TestCase(1080, 2400, 360f, 320f, true)]
        [TestCase(2400, 1080, 360f, 320f, true)]
        [TestCase(720, 1280, 320f, 468f, false)]
        [TestCase(1280, 720, 320f, 468f, false)]
        [TestCase(1920, 1080, 320f, 468f, false)]
        [TestCase(800, 480, 320f, 468f, false)]
        [TestCase(360, 640, 320f, 468f, false)]
        public void ComputePanelLayout_FitsWithinSafeAreaAcrossResolutions(
            int screenWidth,
            int screenHeight,
            float panelWidth,
            float panelHeight,
            bool centered
        )
        {
            var safeArea = new Rect(0f, 48f, screenWidth, screenHeight - 96f);
            var layout = DemoGuiLayout.ComputePanelLayout(
                screenWidth,
                screenHeight,
                safeArea,
                panelWidth,
                panelHeight,
                margin: 12f,
                centered: centered
            );

            Assert.That(layout.Scale, Is.GreaterThan(0f));

            var scaledMinX = layout.PanelRect.xMin * layout.Scale;
            var scaledMaxX = layout.PanelRect.xMax * layout.Scale;
            var scaledMinY = layout.PanelRect.yMin * layout.Scale;
            var scaledMaxY = layout.PanelRect.yMax * layout.Scale;

            var safeTop = screenHeight - (safeArea.y + safeArea.height);
            var safeBottom = screenHeight - safeArea.y;

            Assert.That(scaledMinX, Is.GreaterThanOrEqualTo(safeArea.xMin - 0.5f));
            Assert.That(scaledMaxX, Is.LessThanOrEqualTo(safeArea.xMax + 0.5f));
            Assert.That(scaledMinY, Is.GreaterThanOrEqualTo(safeTop - 0.5f));
            Assert.That(scaledMaxY, Is.LessThanOrEqualTo(safeBottom + 0.5f));
        }

        [Test]
        public void ComputePanelLayout_RespectsLandscapeHorizontalNotchInset()
        {
            const int width = 2400;
            const int height = 1080;
            var safeArea = new Rect(120f, 0f, width - 240f, height);

            var layout = DemoGuiLayout.ComputePanelLayout(
                width,
                height,
                safeArea,
                panelWidth: 320f,
                panelHeight: 468f,
                margin: 12f,
                centered: false
            );

            Assert.That(layout.PanelRect.xMin * layout.Scale, Is.GreaterThanOrEqualTo(120f - 0.5f));
            Assert.That(layout.PanelRect.xMax * layout.Scale, Is.LessThanOrEqualTo(width - 120f + 0.5f));
        }

        [Test]
        public void ComputePanelLayout_FallsBackWhenSafeAreaIsEmpty()
        {
            var layout = DemoGuiLayout.ComputePanelLayout(
                1080,
                2400,
                new Rect(0f, 0f, 0f, 0f),
                panelWidth: 320f,
                panelHeight: 468f,
                margin: 12f,
                centered: false
            );

            Assert.That(layout.Scale, Is.GreaterThan(0f));
            Assert.That(layout.PanelRect.xMax * layout.Scale, Is.LessThanOrEqualTo(1080f + 0.5f));
            Assert.That(layout.PanelRect.yMax * layout.Scale, Is.LessThanOrEqualTo(2400f + 0.5f));
        }

        [Test]
        public void IsScreenPointInsidePanel_MatchesScaledCoordinates()
        {
            const int width = 1080;
            const int height = 2400;
            var safeArea = new Rect(0f, 100f, width, height - 200f);
            var layout = DemoGuiLayout.ComputePanelLayout(
                width,
                height,
                safeArea,
                panelWidth: 320f,
                panelHeight: 468f,
                margin: 12f,
                centered: false
            );

            var insideInputPos = new Vector2(
                (layout.PanelRect.xMin + 20f) * layout.Scale,
                height - (layout.PanelRect.yMin + 20f) * layout.Scale
            );
            var outsideInputPos = new Vector2(width - 20f, 150f);

            Assert.That(DemoGuiLayout.IsScreenPointInsidePanel(insideInputPos, height, layout, 4f), Is.True);
            Assert.That(DemoGuiLayout.IsScreenPointInsidePanel(outsideInputPos, height, layout, 4f), Is.False);
        }

        [Test]
        public void DemoSceneCatalog_ContainsMenuAndThreeDemos()
        {
            Assert.That(DemoSceneCatalog.Demos.Count, Is.EqualTo(3));
            Assert.That(DemoSceneCatalog.BuildScenePaths.Count, Is.EqualTo(4));
            Assert.That(DemoSceneCatalog.BuildScenePaths[0], Is.EqualTo(DemoSceneCatalog.MenuScenePath));

            foreach (var scenePath in DemoSceneCatalog.BuildScenePaths)
            {
                var fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", scenePath));
                Assert.That(File.Exists(fullPath), Is.True, $"Scene file not found: {scenePath}");
            }
        }
    }
}

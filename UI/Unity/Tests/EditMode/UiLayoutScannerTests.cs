using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.UI.Testing;

namespace UnityKits.UI.Tests
{
    public sealed class UiLayoutScannerTests
    {
        private const string FixtureStyleSheetPath =
            "Packages/com.dreamingdog0529.ui/Tests/EditMode/UiLayoutScannerTestFixtures.uss";

        private static StyleSheet LoadFixtureStyleSheet()
        {
            StyleSheet? sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(FixtureStyleSheetPath);
            Assert.That(sheet, Is.Not.Null, $"Fixture stylesheet not found at {FixtureStyleSheetPath}");
            return sheet!;
        }

        [Test]
        public void CleanLayout_ProducesZeroViolations()
        {
            using var harness = new UiLayoutTestHarness(new Vector2Int(1920, 1080));
            harness.Root.style.flexDirection = FlexDirection.Column;
            harness.Root.style.paddingLeft = 24;
            harness.Root.style.paddingRight = 24;
            harness.Root.style.paddingTop = 24;
            harness.Root.style.paddingBottom = 24;

            var header = new Label("正常なタイトル") { name = "Header" };
            header.style.fontSize = 24;
            header.style.marginBottom = 12;
            harness.Root.Add(header);

            var body = new Label("通常の説明テキストです。幅に余裕があり、重なりもはみ出しもありません。")
            {
                name = "Body",
            };
            body.style.fontSize = 16;
            body.style.whiteSpace = WhiteSpace.Normal;
            harness.Root.Add(body);

            harness.ApplyDefaultFontToSubtree();
            var violations = harness.Scan();

            Assert.That(violations, Is.Empty, UiLayoutScanner.FormatReport("CleanLayout", 1920, 1080, violations));
        }

        [Test]
        public void TextFitScanner_DetectsOverflowingText_AndRespectsIgnoreVariable()
        {
            using var harness = new UiLayoutTestHarness(new Vector2Int(1920, 1080));
            harness.Root.styleSheets.Add(LoadFixtureStyleSheet());

            var cramped = new Label("非常に長いテキストが狭い固定幅の箱からはみ出すケースの検証")
            {
                name = "CrampedLabel",
            };
            cramped.style.width = 40;
            cramped.style.height = 24;
            cramped.style.fontSize = 18;
            cramped.style.whiteSpace = WhiteSpace.NoWrap;
            harness.Root.Add(cramped);

            harness.ApplyDefaultFontToSubtree();
            var violations = harness.Scan();

            Assert.That(
                violations.Any(v =>
                    v.ScannerName == TextFitScanner.ScannerName && v.ElementPath.Contains("CrampedLabel")
                ),
                Is.True,
                "はみ出したテキストが TextFitScanner で検出されるべき"
            );

            cramped.AddToClassList("scan-test-ignore-text");
            var afterIgnore = harness.Scan();
            Assert.That(
                afterIgnore.Any(v =>
                    v.ScannerName == TextFitScanner.ScannerName && v.ElementPath.Contains("CrampedLabel")
                ),
                Is.False,
                "--uk-scan-ignore: text で除外されるべき"
            );
        }

        [Test]
        public void ClipFitScanner_DetectsClippedChild_AndRespectsBleedAndScrollAxes()
        {
            using var harness = new UiLayoutTestHarness(new Vector2Int(1920, 1080));
            harness.Root.styleSheets.Add(LoadFixtureStyleSheet());

            var container = new VisualElement { name = "ClipBox" };
            container.style.width = 200;
            container.style.height = 100;
            container.style.overflow = Overflow.Hidden;
            harness.Root.Add(container);

            var child = new VisualElement { name = "OversizedChild" };
            child.style.width = 220;
            child.style.height = 60;
            child.style.flexShrink = 0;
            container.Add(child);

            var violations = harness.Scan();
            Assert.That(
                violations.Any(v =>
                    v.ScannerName == ClipFitScanner.ScannerName && v.ElementPath.Contains("OversizedChild")
                ),
                Is.True,
                "overflow: hidden から 20px はみ出した子要素が ClipFitScanner で検出されるべき"
            );

            child.AddToClassList("scan-test-bleed-24");
            var afterBleed = harness.Scan();
            Assert.That(
                afterBleed.Any(v =>
                    v.ScannerName == ClipFitScanner.ScannerName && v.ElementPath.Contains("OversizedChild")
                ),
                Is.False,
                "--uk-scan-bleed: 24px の範囲内なら違反にならないべき"
            );

            // 縦スクロール宣言されたコンテナでは縦方向のはみ出しのみ許容される
            child.RemoveFromClassList("scan-test-bleed-24");
            child.style.width = 180;
            child.style.height = 240;
            var verticalClip = harness.Scan();
            Assert.That(
                verticalClip.Any(v =>
                    v.ScannerName == ClipFitScanner.ScannerName && v.ElementPath.Contains("OversizedChild")
                ),
                Is.True
            );

            container.AddToClassList("scan-test-scroll-vertical");
            var afterScrollAxes = harness.Scan();
            Assert.That(
                afterScrollAxes.Any(v =>
                    v.ScannerName == ClipFitScanner.ScannerName && v.ElementPath.Contains("OversizedChild")
                ),
                Is.False,
                "--uk-scan-scroll-axes: vertical で縦方向クリップは許容されるべき"
            );
        }

        [Test]
        public void LayoutFitScanner_DetectsOutOfViewportElement_AndCollapsedLeaf()
        {
            using var harness = new UiLayoutTestHarness(new Vector2Int(1280, 720));

            var offscreen = new VisualElement { name = "OffscreenBox" };
            offscreen.style.position = Position.Absolute;
            offscreen.style.left = 2000;
            offscreen.style.top = 10;
            offscreen.style.width = 100;
            offscreen.style.height = 50;
            harness.Root.Add(offscreen);

            var collapsedButton = new Button { name = "CollapsedButton", text = "潰れたボタン" };
            collapsedButton.style.width = 0;
            collapsedButton.style.height = 30;
            harness.Root.Add(collapsedButton);

            harness.ApplyDefaultFontToSubtree();
            var violations = harness.Scan();

            Assert.That(
                violations.Any(v =>
                    v.ScannerName == LayoutFitScanner.ScannerName && v.ElementPath.Contains("OffscreenBox")
                ),
                Is.True,
                "画面外要素が LayoutFitScanner で検出されるべき"
            );
            Assert.That(
                violations.Any(v =>
                    v.ScannerName == LayoutFitScanner.ScannerName && v.ElementPath.Contains("CollapsedButton")
                ),
                Is.True,
                "幅 0 に潰れたボタンが LayoutFitScanner で検出されるべき"
            );
        }

        [Test]
        public void OverlapScanner_DetectsOverlappingSiblings_AndRespectsIgnoreVariable()
        {
            using var harness = new UiLayoutTestHarness(new Vector2Int(1920, 1080));
            harness.Root.styleSheets.Add(LoadFixtureStyleSheet());

            var container = new VisualElement { name = "OverlapContainer" };
            container.style.width = 400;
            container.style.height = 200;
            harness.Root.Add(container);

            var first = new VisualElement { name = "BoxA" };
            first.style.position = Position.Absolute;
            first.style.left = 10;
            first.style.top = 10;
            first.style.width = 120;
            first.style.height = 80;
            container.Add(first);

            var second = new VisualElement { name = "BoxB" };
            second.style.position = Position.Absolute;
            second.style.left = 60;
            second.style.top = 30;
            second.style.width = 120;
            second.style.height = 80;
            container.Add(second);

            var violations = harness.Scan();
            Assert.That(
                violations.Any(v =>
                    v.ScannerName == OverlapScanner.ScannerName
                    && (v.ElementPath.Contains("BoxA") || v.ElementPath.Contains("BoxB"))
                ),
                Is.True,
                "重なった兄弟要素が OverlapScanner で検出されるべき"
            );

            second.AddToClassList("scan-test-ignore-overlap");
            var afterIgnore = harness.Scan();
            Assert.That(
                afterIgnore.Any(v => v.ScannerName == OverlapScanner.ScannerName),
                Is.False,
                "--uk-scan-ignore: overlap で除外されるべき"
            );
        }
    }
}

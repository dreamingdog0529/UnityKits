using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Editor.Tests
{
    public sealed class PlayerDataViewerWindowTests
    {
        private string _root;
        private PlayerDataViewerController _controller;
        private VisualElement _rootElement;
        private ViewerPanel _panel;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "PlayerDataEditorTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _controller = new PlayerDataViewerController();
            _rootElement = new VisualElement();
            _panel = ViewerUI.BuildInto(_rootElement, _controller, _root);
        }

        [TearDown]
        public void TearDown()
        {
            _panel.Dispose();
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private TreeView Tree => _rootElement.Q<TreeView>(ViewerUI.TreeViewName);

        private void SelectSampleSession() => _panel.SelectSessionByTypeForTests(typeof(SampleEditorSession));

        private static void Flatten(IEnumerable<TreeViewItemData<SaveTreeNode>> items, List<SaveTreeNode> into)
        {
            foreach (TreeViewItemData<SaveTreeNode> item in items)
            {
                into.Add(item.data);
                Flatten(item.children, into);
            }
        }

        private List<string> VisibleNames()
        {
            List<SaveTreeNode> nodes = new List<SaveTreeNode>();
            Flatten(_panel.VisibleTreeItemsForTests, nodes);
            return nodes.Select(static n => n.DisplayName).ToList();
        }

        private static void WriteExtraSave(string directory)
        {
            ConcurrentDictionary<string, SampleItem> items = new ConcurrentDictionary<string, SampleItem>();
            items["potion"] = new SampleItem { ItemId = "potion", Count = 1 };
            new DirectorySaveBackend(directory, NullLogger<DirectorySaveBackend>.Instance)
                .WriteAsync(
                    new SaveBundle(
                        SaveSession.CurrentFormatVersion,
                        new Dictionary<string, byte[]>
                        {
                            ["SampleProfile"] = MemoryPackSerializer.Serialize(
                                new SampleProfile { Name = "extra", Level = 1 }
                            ),
                            ["items-v1"] = MemoryPackSerializer.Serialize(items),
                        }
                    )
                )
                .AsTask()
                .GetAwaiter()
                .GetResult();
        }

        [Test]
        public void Window_OpenAndClose_DoesNotThrow()
        {
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try
            {
                Assert.DoesNotThrow(static () =>
                {
                    PlayerDataViewerWindow window = EditorWindow.GetWindow<PlayerDataViewerWindow>();
                    window.Close();
                });
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test]
        public void BuildInto_CreatesTwoPaneSkeletonElements()
        {
            Assert.That(_rootElement.Q<ToolbarMenu>(ViewerUI.RootMenuName), Is.Not.Null);
            Assert.That(_rootElement.Q<ToolbarButton>(ViewerUI.RefreshButtonName), Is.Not.Null);
            Assert.That(_rootElement.Q<DropdownField>(ViewerUI.SessionDropdownName), Is.Not.Null);
            Assert.That(_rootElement.Q<ToolbarSearchField>(ViewerUI.SearchFieldName), Is.Not.Null);
            Assert.That(_rootElement.Q<VisualElement>(ViewerUI.SplitViewName), Is.Not.Null);
            Assert.That(Tree, Is.Not.Null);
            Assert.That(_rootElement.Q<VisualElement>(ViewerUI.DetailPaneName), Is.Not.Null);
            Assert.That(_controller.SessionTypes, Has.No.Member(typeof(SampleEditorSession)));
        }

        [Test]
        public void SessionDropdown_ExcludesTestFixtureSessions()
        {
            DropdownField dropdown = _rootElement.Q<DropdownField>(ViewerUI.SessionDropdownName);

            Assert.That(dropdown, Is.Not.Null);
            Assert.That(
                dropdown.choices,
                Has.No.Member("SampleEditorSession"),
                "test fixture sessions must not appear in the session dropdown"
            );
            Assert.That(_controller.SessionTypes, Has.No.Member(typeof(SampleEditorSession)));
        }

        private static void FlattenNodes(IEnumerable<TreeViewItemData<SaveTreeNode>> items, List<SaveTreeNode> into)
        {
            foreach (TreeViewItemData<SaveTreeNode> item in items)
            {
                into.Add(item.data);
                FlattenNodes(item.children, into);
            }
        }

        private SaveTreeNode FindDocument(string displayNamePrefix)
        {
            List<SaveTreeNode> nodes = new List<SaveTreeNode>();
            FlattenNodes(_panel.VisibleTreeItemsForTests, nodes);
            foreach (SaveTreeNode node in nodes)
            {
                if (
                    node.Kind == SaveTreeNodeKind.Document
                    && node.DisplayName.StartsWith(displayNamePrefix, StringComparison.Ordinal)
                )
                    return node;
            }

            Assert.Fail($"No document node starting with '{displayNamePrefix}' in the tree.");
            throw new InvalidOperationException("unreachable");
        }

        [Test]
        public void Refresh_AfterRescan_PreservesUnappliedEditsAndOrphansOnDelete()
        {
            string saveRoot = SampleSaveMenu.Create(_root);
            SelectSampleSession();
            _panel.SetRootForTests(saveRoot);
            SaveTreeNode node = FindDocument("SampleProfile");
            _panel.SelectTreeNodeForTests(node);
            _panel.SetViewModeForTests(json: true);

            TextField jsonField = _rootElement.Q<TextField>(ViewerUI.JsonTextFieldName);
            Button applyButton = _rootElement.Q<Button>(ViewerUI.ApplyButtonName);
            Button revertButton = _rootElement.Q<Button>(ViewerUI.RevertButtonName);
            _panel.SetJsonTextForTests(jsonField.value.Replace("hero", "unapplied-edit"));
            Assert.That(applyButton.enabledSelf, Is.True);

            _panel.RefreshForTests();

            VisualElement detailContent = _rootElement.Q<VisualElement>(ViewerUI.DetailContentName);
            Assert.That(
                detailContent.style.display.value,
                Is.EqualTo(DisplayStyle.Flex),
                "the document still exists, so its detail stays shown"
            );
            TextField preservedField = _rootElement.Q<TextField>(ViewerUI.JsonTextFieldName);
            Assert.That(
                preservedField.value,
                Does.Contain("unapplied-edit"),
                "manual refresh must preserve unapplied edits"
            );
            Assert.That(applyButton.enabledSelf, Is.True);
            Assert.That(_panel.IsOrphanedForTests, Is.False);

            Directory.Delete(node.Location.Directory, recursive: true);
            _panel.RefreshForTests();

            Assert.That(
                detailContent.style.display.value,
                Is.EqualTo(DisplayStyle.Flex),
                "disappeared document with unapplied edits stays visible as an orphaned read-only draft"
            );
            Assert.That(_panel.IsOrphanedForTests, Is.True);
            Assert.That(preservedField.value, Does.Contain("unapplied-edit"));
            Assert.That(preservedField.isReadOnly, Is.True);
            Assert.That(applyButton.enabledSelf, Is.False);
            Assert.That(revertButton.enabledSelf, Is.True);

            _panel.ApplyForTests();
            Assert.That(
                _rootElement.Q<HelpBox>(ViewerUI.ErrorBoxName).style.display.value,
                Is.EqualTo(DisplayStyle.Flex)
            );
            Assert.That(preservedField.value, Does.Contain("unapplied-edit"));

            _panel.RevertForTests();
            Assert.That(
                detailContent.style.display.value,
                Is.EqualTo(DisplayStyle.None),
                "explicit discard clears the orphaned draft"
            );
            Assert.That(_panel.IsOrphanedForTests, Is.False);
        }

        [Test]
        public void OfflineInvalidEdit_PreservedAcrossSearchSelectionClearAndUnrelatedLiveRegistration()
        {
            string saveRoot = SampleSaveMenu.Create(_root);
            SelectSampleSession();
            _panel.SetRootForTests(saveRoot);
            SaveTreeNode node = FindDocument("SampleProfile");
            _panel.SelectTreeNodeForTests(node);
            _panel.SetViewModeForTests(json: false);

            _panel.FieldsViewForTests.SetTextForTests("Level", "not-a-number");
            Assert.That(_panel.FieldsViewForTests.HasInvalid, Is.True);

            string liveDir = Path.Combine(_root, "unrelated-live");
            Directory.CreateDirectory(liveDir);
            SampleEditorSession liveSession = new SampleEditorSession(
                new DirectorySaveBackend(liveDir, NullLogger<DirectorySaveBackend>.Instance)
            );
            try
            {
                using (UnityKits.SaveData.Unity.LiveSessionRegistry.Register("unrelated", liveSession))
                {
                    Assert.That(_panel.FieldsViewForTests, Is.Not.Null);
                    Assert.That(_panel.FieldsViewForTests.HasInvalid, Is.True);
                }

                // 解除後もオフラインの無効入力が残ること
                Assert.That(_panel.FieldsViewForTests, Is.Not.Null);
                Assert.That(_panel.FieldsViewForTests.HasInvalid, Is.True);

                // 検索と選択取消でも残ること
                _panel.SetSearchFilterForTests("zzz-no-match");
                _panel.SelectTreeNodeForTests(null);
                Assert.That(_panel.FieldsViewForTests, Is.Not.Null);
                Assert.That(_panel.FieldsViewForTests.HasInvalid, Is.True);

                // 明示的な Revert でのみ破棄されること
                _panel.RevertForTests();
                Assert.That(_panel.FieldsViewForTests.HasInvalid, Is.False);
            }
            finally
            {
                liveSession.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        [Test]
        public void BuildInto_EmptyRoot_TreeShowsOnlySavedFilesGroup()
        {
            Assert.That(VisibleNames(), Is.EqualTo(new[] { ViewerDisplayNames.SavedFilesLabel }));

            List<int> rootIds = Tree.GetRootIds().ToList();
            Assert.That(rootIds, Has.Count.EqualTo(1));
            Assert.That(
                Tree.GetItemDataForId<SaveTreeNode>(rootIds[0]).DisplayName,
                Is.EqualTo(ViewerDisplayNames.SavedFilesLabel)
            );
        }

        [Test]
        public void SetRoot_FixtureSaves_TreeShowsSaveAndDocumentNodes()
        {
            string saveRoot = SampleSaveMenu.Create(_root);
            SelectSampleSession();

            _panel.SetRootForTests(saveRoot);

            ToolbarMenu rootMenu = _rootElement.Q<ToolbarMenu>(ViewerUI.RootMenuName);
            Assert.That(rootMenu.text, Is.EqualTo(saveRoot), "a custom root shows its path");
            Assert.That(rootMenu.tooltip, Is.EqualTo(saveRoot));
            List<string> names = VisibleNames();
            Assert.That(names, Has.Member(ViewerDisplayNames.SavedFilesLabel));
            Assert.That(names, Has.Member(SaveTreeModel.RootSaveLabel));
            Assert.That(names, Has.Member("slot_1"));
            Assert.That(names, Has.Some.StartsWith("SampleProfile"));
            Assert.That(names, Has.Some.StartsWith("Items"));
            Assert.That(names, Has.Some.StartsWith("mystery"));
        }

        [Test]
        public void SetRoot_PersistentDataPath_MenuShowsDefaultLabelWithPathTooltip()
        {
            _panel.SetRootForTests(UnityEngine.Application.persistentDataPath);

            ToolbarMenu rootMenu = _rootElement.Q<ToolbarMenu>(ViewerUI.RootMenuName);
            Assert.That(rootMenu.text, Is.EqualTo(ViewerDisplayNames.DefaultRootLabel));
            Assert.That(rootMenu.tooltip, Is.EqualTo(UnityEngine.Application.persistentDataPath));
        }

        [Test]
        public void Refresh_AfterNewSaveWritten_AddsItsNode()
        {
            string saveRoot = SampleSaveMenu.Create(_root);
            SelectSampleSession();
            _panel.SetRootForTests(saveRoot);
            Assert.That(VisibleNames(), Has.No.Member("extra"));

            WriteExtraSave(Path.Combine(saveRoot, "extra"));
            _panel.RefreshForTests();

            Assert.That(VisibleNames(), Has.Member("extra"));
        }

        [Test]
        public void SearchFilter_NarrowsDocumentLeaves_AndKeepsTheirAncestors()
        {
            string saveRoot = SampleSaveMenu.Create(_root);
            SelectSampleSession();
            _panel.SetRootForTests(saveRoot);

            _panel.SetSearchFilterForTests("SampleProfile");

            List<string> names = VisibleNames();
            Assert.That(names, Has.Some.StartsWith("SampleProfile"));
            Assert.That(names, Has.Member(ViewerDisplayNames.SavedFilesLabel), "ancestors of matches stay visible");
            Assert.That(names, Has.Member(SaveTreeModel.RootSaveLabel));
            Assert.That(names, Has.Member("slot_1"));
            Assert.That(names, Has.None.StartsWith("Items"));
            Assert.That(names, Has.None.StartsWith("mystery"));

            _panel.SetSearchFilterForTests("zzz-no-such-document");
            Assert.That(VisibleNames(), Is.Empty);

            _panel.SetSearchFilterForTests(string.Empty);
            Assert.That(VisibleNames(), Has.Some.StartsWith("Items"));
        }

        [Test]
        public void OldStagedFlowElements_DoNotExist()
        {
            string[] oldNames =
            {
                "guide-box",
                "advanced-foldout",
                "source-dropdown",
                "scan-button",
                "save-dropdown",
                "documents-list",
                "disk-section",
                "live-section",
                "root-path-label",
                "browse-button",
            };

            foreach (string oldName in oldNames)
                Assert.That(
                    _rootElement.Q<VisualElement>(oldName),
                    Is.Null,
                    $"'{oldName}' must not exist in the new UI"
                );
        }
    }
}

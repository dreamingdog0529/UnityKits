#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Unity;

namespace UnityKits.SaveData.Editor.Tests
{
    public sealed class PlayerDataViewerLiveModeTests
    {
        private string _root = null!;
        private SampleEditorSession _session = null!;
        private VisualElement _rootElement = null!;
        private ViewerPanel _panel = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "PlayerDataEditorTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            LiveSessionRegistry.ClearForTests();
            _session = new SampleEditorSession(
                new DirectorySaveBackend(_root, NullLogger<DirectorySaveBackend>.Instance)
            );
            _rootElement = new VisualElement();
            _panel = ViewerUI.BuildInto(_rootElement, new PlayerDataViewerController(), _root);
        }

        [TearDown]
        public void TearDown()
        {
            _panel.Dispose();
            LiveSessionRegistry.ClearForTests();
            _session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private VisualElement DetailContent => _rootElement.Q<VisualElement>(ViewerUI.DetailContentName);
        private Label Header => _rootElement.Q<Label>(ViewerUI.DetailHeaderName);
        private Label StateLabel => _rootElement.Q<Label>(ViewerUI.DetailStateLabelName);
        private Label PathLabel => _rootElement.Q<Label>(ViewerUI.DetailPathLabelName);
        private ToolbarToggle FieldsToggle => _rootElement.Q<ToolbarToggle>(ViewerUI.FieldsToggleName);
        private TextField JsonField => _rootElement.Q<TextField>(ViewerUI.JsonTextFieldName);
        private Button ApplyButton => _rootElement.Q<Button>(ViewerUI.ApplyButtonName);
        private HelpBox ErrorBox => _rootElement.Q<HelpBox>(ViewerUI.ErrorBoxName);

        private static bool IsShown(VisualElement element) => element.style.display.value == DisplayStyle.Flex;

        private static void Flatten(IEnumerable<TreeViewItemData<SaveTreeNode>> items, List<SaveTreeNode> into)
        {
            foreach (TreeViewItemData<SaveTreeNode> item in items)
            {
                into.Add(item.data);
                Flatten(item.children, into);
            }
        }

        private List<SaveTreeNode> AllNodes()
        {
            List<SaveTreeNode> nodes = new List<SaveTreeNode>();
            Flatten(_panel.VisibleTreeItemsForTests, nodes);
            return nodes;
        }

        private SaveTreeNode? TryFindNode(SaveTreeNodeKind kind, string displayName)
        {
            foreach (SaveTreeNode node in AllNodes())
            {
                if (node.Kind == kind && node.DisplayName == displayName)
                    return node;
            }

            return null;
        }

        private SaveTreeNode FindNode(SaveTreeNodeKind kind, string displayName)
        {
            SaveTreeNode? node = TryFindNode(kind, displayName);
            Assert.That(node, Is.Not.Null, $"No {kind} node named '{displayName}' in the tree.");
            return node!;
        }

        private SaveTreeNode SelectLiveDocument(string propertyName)
        {
            SaveTreeNode node = FindNode(SaveTreeNodeKind.LiveDocument, propertyName);
            _panel.SelectTreeNodeForTests(node);
            return node;
        }

        [Test]
        public void Register_ShowsPlayingNowGroup_WithSessionAndDocumentLeaves()
        {
            Assert.That(TryFindNode(SaveTreeNodeKind.Group, SaveTreeModel.PlayingNowLabel), Is.Null);

            using (LiveSessionRegistry.Register("game", _session))
            {
                FindNode(SaveTreeNodeKind.Group, SaveTreeModel.PlayingNowLabel);
                FindNode(SaveTreeNodeKind.LiveSession, "game");
                FindNode(SaveTreeNodeKind.LiveDocument, "SampleProfile");
                FindNode(SaveTreeNodeKind.LiveDocument, "Stats");
                FindNode(SaveTreeNodeKind.LiveDocument, "Items");
            }
        }

        [Test]
        public void Register_DuplicateNames_GetIndexSuffixes()
        {
            using (LiveSessionRegistry.Register("game", _session))
            using (LiveSessionRegistry.Register("game", _session))
            {
                FindNode(SaveTreeNodeKind.LiveSession, "game (1)");
                FindNode(SaveTreeNodeKind.LiveSession, "game (2)");
            }
        }

        [Test]
        public void Unregister_RemovesGroup_AndClearsDetailWithoutThrowing()
        {
            IDisposable token = LiveSessionRegistry.Register("game", _session);
            SelectLiveDocument("Stats");
            Assert.That(IsShown(DetailContent), Is.True);

            token.Dispose();

            Assert.That(TryFindNode(SaveTreeNodeKind.Group, SaveTreeModel.PlayingNowLabel), Is.Null);
            Assert.That(IsShown(DetailContent), Is.False);
            Assert.That(ApplyButton.enabledSelf, Is.False);
        }

        [Test]
        public void SelectLiveDocument_ShowsHeaderStateAndValues()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Stats.Replace(new SampleStats { Hp = 12 });
                SelectLiveDocument("Stats");
                _panel.SetViewModeForTests(json: true);

                Assert.That(IsShown(DetailContent), Is.True);
                Assert.That(Header.text, Is.EqualTo("Stats (game)"));
                Assert.That(StateLabel.text, Is.EqualTo(ViewerDisplayNames.StateLabel(DocumentState.Editable)));
                Assert.That(PathLabel.text, Is.EqualTo(SaveTreeModel.PlayingNowLabel));
                Assert.That(JsonField.value, Does.Contain("\"Hp\": 12"));
                Assert.That(JsonField.isReadOnly, Is.False);
                Assert.That(ApplyButton.enabledSelf, Is.False, "untouched document is not applyable");
            }
        }

        [Test]
        public void JsonEdit_Apply_UpdatesRunningSession_AndPaneShowsLiveState()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                SelectLiveDocument("Stats");
                _panel.SetViewModeForTests(json: true);

                _panel.SetJsonTextForTests(JsonField.value.Replace("\"Hp\": 0", "\"Hp\": 42"));
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.False, ErrorBox.text);
                Assert.That(_session.Stats.Value.Hp, Is.EqualTo(42));
                Assert.That(JsonField.value, Does.Contain("\"Hp\": 42"));
            }
        }

        [Test]
        public void FieldsEdit_Apply_UpdatesRunningSession()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                SelectLiveDocument("Stats");
                _panel.SetViewModeForTests(json: false);
                Assert.That(_panel.FieldsViewForTests, Is.Not.Null);

                _panel.FieldsViewForTests!.SetTextForTests("Hp", "55");
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.False, ErrorBox.text);
                Assert.That(_session.Stats.Value.Hp, Is.EqualTo(55));
            }
        }

        [Test]
        public void Revert_RereadsTheLiveSnapshot()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                SelectLiveDocument("Stats");
                _panel.SetViewModeForTests(json: true);
                _panel.SetJsonTextForTests("{ \"Hp\": 999 }");

                _session.Stats.Replace(new SampleStats { Hp = 5 });
                _panel.RevertForTests();

                Assert.That(JsonField.value, Does.Contain("\"Hp\": 5"));
                Assert.That(JsonField.value, Does.Not.Contain("999"));
                Assert.That(_session.Stats.Value.Hp, Is.EqualTo(5));
            }
        }

        [Test]
        public void LiveCollection_FieldsView_ShowsOneSubFormPerEntry()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: false);

                Assert.That(FieldsToggle.enabledSelf, Is.True);
                CollectionFieldsEditor collection = _panel.CollectionFieldsForTests!;
                Assert.That(collection, Is.Not.Null, "live collections get one field sub-form per entry");
                Assert.That(collection!.EntryKeysForTests, Has.Member("potion"));
            }
        }

        [Test]
        public void LiveCollection_FieldsEdit_Apply_UpdatesRunningSession()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: false);

                _panel.CollectionFieldsForTests!.EntryViewForTests("potion").SetTextForTests("Count", "9");
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.False, ErrorBox.text);
                Assert.That(_session.Items.Snapshot["potion"].Count, Is.EqualTo(9));
            }
        }

        [Test]
        public void LiveCollection_FieldsAddEntry_Apply_UpsertsIntoRunningSession()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: false);

                _panel.CollectionFieldsForTests!.AddEntryForTests();
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.False, ErrorBox.text);
                Assert.That(_session.Items.ContainsKey("newEntry"), Is.True);
                Assert.That(_session.Items.ContainsKey("potion"), Is.True, "existing entries must be preserved");
            }
        }

        [Test]
        public void LiveCollection_FieldsRemoveEntry_Apply_RemovesFromRunningSession()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                _session.Items.Upsert(new SampleItem { ItemId = "elixir", Count = 1 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: false);

                _panel.CollectionFieldsForTests!.RemoveEntryForTests("elixir");
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.False, ErrorBox.text);
                Assert.That(_session.Items.ContainsKey("elixir"), Is.False);
                Assert.That(_session.Items.Count, Is.EqualTo(1));
            }
        }

        [Test]
        public void LiveCollection_JsonEdit_Apply_UpsertsAndUpdatesEntries()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: true);
                Assert.That(JsonField.value, Does.Contain("potion"));

                _panel.SetJsonTextForTests(
                    "{ \"potion\": { \"ItemId\": \"potion\", \"Count\": 9 },"
                        + " \"elixir\": { \"ItemId\": \"elixir\", \"Count\": 1 } }"
                );
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.False, ErrorBox.text);
                Assert.That(_session.Items.Snapshot["potion"].Count, Is.EqualTo(9));
                Assert.That(_session.Items.Snapshot["elixir"].Count, Is.EqualTo(1));
                Assert.That(JsonField.value, Does.Contain("elixir"));
            }
        }

        [Test]
        public void LiveCollection_VersionConflict_ShowsCurrentAndDraftWithoutDiscardingEdits()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "herb", Count = 3 });
                _session.Items.Upsert(new SampleItem { ItemId = "milk", Count = 1 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: true);
                const string draft =
                    "{\"herb\":{\"ItemId\":\"herb\",\"Count\":5},"
                    + "\"ink\":{\"ItemId\":\"ink\",\"Count\":2},"
                    + "\"milk\":{\"ItemId\":\"milk\",\"Count\":1}}";
                _panel.SetJsonTextForTests(draft);
                _session.Items.Upsert(new SampleItem { ItemId = "herb", Count = 4 });
                _session.Items.Upsert(new SampleItem { ItemId = "milk", Count = 3 });
                _session.Items.Upsert(new SampleItem { ItemId = "tea,<b>hot</b>", Count = 6 });

                _panel.ApplyForTests();

                VisualElement section = _panel.ConflictSectionForTests;
                Assert.That(IsShown(section), Is.True, ErrorBox.text);
                Assert.That(JsonField.value, Is.EqualTo(draft));
                Assert.That(_session.Items.ContainsKey("tea,<b>hot</b>"), Is.True);
                DocumentConflictInfo conflict = _panel.ActiveConflictForTests!;
                Assert.That(
                    section.Q<Label>(ViewerUI.ConflictSummaryName).text,
                    Is.EqualTo(
                        $"Save conflict   /   Items (game)     ·     Draft based on version {conflict.ExpectedVersion}     ·     Current {conflict.CurrentVersion}"
                    )
                );
                VisualElement rows = section.Q(ViewerUI.ConflictEntriesName).contentContainer;
                Assert.That(rows.childCount, Is.EqualTo(5));
                List<Label> Cells(int row) => rows[row].Query<Label>().ToList();

                Assert.That(
                    Cells(0).ConvertAll(cell => cell.text),
                    Is.EqualTo(new[] { "Item  (4)", "Current", "Draft" })
                );
                List<Label> modified = Cells(1);
                Assert.That(modified[1].text, Is.EqualTo("Modified"));
                Assert.That(modified[2].text, Does.Contain("\"Count\":4"));
                Assert.That(modified[3].text, Does.Contain("\"Count\":5"));
                List<Label> added = Cells(2);
                Assert.That(added[1].text, Is.EqualTo("Added in draft"));
                Assert.That(added[2].text, Is.EqualTo("Absent"));
                Assert.That(Cells(3)[1].text, Is.EqualTo("External change"));
                List<Label> deletion = Cells(4);
                Label key = deletion[0];
                Label kind = deletion[1];
                Label current = deletion[2];
                Label removed = deletion[3];
                Assert.That(key.text, Is.EqualTo("tea,<b>hot</b>"));
                Assert.That(key.enableRichText, Is.False);
                Assert.That(kind.text, Is.EqualTo("Deletion candidate"));
                Assert.That(current.text, Is.EqualTo("{\"ItemId\":\"tea,<b>hot</b>\", \"Count\":6}"));
                Assert.That(current.enableRichText, Is.False);
                Assert.That(removed.text, Is.EqualTo("Removed"));
                Assert.That(removed.style.color.value, Is.EqualTo(kind.style.color.value));
                Assert.That(removed.style.color.value, Is.Not.EqualTo(section.style.borderLeftColor.value));
                Assert.That(
                    section.Q<Button>(ViewerUI.ConflictReloadButtonName).text,
                    Is.EqualTo("Reload latest (discard draft)")
                );

                _panel.RevertForTests();

                Assert.That(IsShown(section), Is.False);
                Assert.That(rows.childCount, Is.Zero);
                Assert.That(JsonField.value, Does.Contain("tea,<b>hot</b>"));
            }
        }

        [Test]
        public void LiveCollection_JsonEdit_Apply_RemovesEntriesMissingFromJson()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                _session.Items.Upsert(new SampleItem { ItemId = "elixir", Count = 1 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: true);

                _panel.SetJsonTextForTests("{ \"potion\": { \"ItemId\": \"potion\", \"Count\": 3 } }");
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.False, ErrorBox.text);
                Assert.That(_session.Items.ContainsKey("elixir"), Is.False);
                Assert.That(_session.Items.Count, Is.EqualTo(1));
            }
        }

        [Test]
        public void LiveCollection_JsonKeyDisagreeingWithPayloadKey_ErrorsAndApplyFails()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: true);

                _panel.SetJsonTextForTests("{ \"potion\": { \"ItemId\": \"elixir\", \"Count\": 1 } }");
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.True);
                Assert.That(_session.Items.Count, Is.EqualTo(0));
            }
        }

        [Test]
        public void LiveCollection_SecondEntryKeyMismatch_FailsAtomicallyWithoutPartialMutation()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: true);

                _panel.SetJsonTextForTests(
                    "{ \"potion\": { \"ItemId\": \"potion\", \"Count\": 99 },"
                        + " \"sword\": { \"ItemId\": \"axe\", \"Count\": 1 } }"
                );
                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.True);
                Assert.That(_session.Items.Count, Is.EqualTo(1));
                Assert.That(
                    _session.Items.Snapshot["potion"].Count,
                    Is.EqualTo(3),
                    "first valid entry must not be mutated when a later entry fails"
                );
                Assert.That(_session.Items.ContainsKey("sword"), Is.False);
                Assert.That(_session.Items.ContainsKey("axe"), Is.False);
            }
        }

        [Test]
        public void DuplicateKeyAndInvalidField_BlocksTabSwitchAndApplyWithoutMutation()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                _session.Items.Upsert(new SampleItem { ItemId = "sword", Count = 1 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: false);

                CollectionFieldsEditor collection = _panel.CollectionFieldsForTests!;
                collection.EntryViewForTests("sword").SetTextForTests("ItemId", "potion");
                Assert.That(collection.HasDuplicateKeysForTests, Is.True);
                Assert.That(ApplyButton.enabledSelf, Is.False);

                // Fields -> JSON 切替はブロックされ、重複警告と入力が保持されること
                _panel.SetViewModeForTests(json: true);
                Assert.That(_panel.IsJsonViewActiveForTests, Is.False);
                Assert.That(IsShown(ErrorBox), Is.True);
                Assert.That(ApplyButton.enabledSelf, Is.False);
                Assert.That(_panel.CollectionFieldsForTests!.HasDuplicateKeysForTests, Is.True);

                // 直接 Apply しても書込 0
                _panel.ApplyForTests();
                Assert.That(_session.Items.Count, Is.EqualTo(2));
                Assert.That(_session.Items.ContainsKey("sword"), Is.True);
            }
        }

        [Test]
        public void JsonDuplicateKeys_BlocksTabSwitchAndApplyWithoutMutation()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: true);

                string duplicateJson =
                    "{ \"potion\": { \"ItemId\": \"potion\", \"Count\": 5 },"
                    + " \"potion\": { \"ItemId\": \"potion\", \"Count\": 9 } }";
                _panel.SetJsonTextForTests(duplicateJson);

                _panel.SetViewModeForTests(json: false);
                Assert.That(_panel.IsJsonViewActiveForTests, Is.True);
                Assert.That(IsShown(ErrorBox), Is.True);
                Assert.That(JsonField.value, Is.EqualTo(duplicateJson));

                _panel.ApplyForTests();
                Assert.That(IsShown(ErrorBox), Is.True);
                Assert.That(_session.Items.Snapshot["potion"].Count, Is.EqualTo(3));
                Assert.That(JsonField.value, Is.EqualTo(duplicateJson));
            }
        }

        [Test]
        public void DuplicateAndCollidingSessionNames_TrackSelectionByRegistrationId()
        {
            string dirA = Path.Combine(_root, "sA");
            string dirB = Path.Combine(_root, "sB");
            string dirC = Path.Combine(_root, "sC");
            string dirRaw = Path.Combine(_root, "sRaw");
            Directory.CreateDirectory(dirA);
            Directory.CreateDirectory(dirB);
            Directory.CreateDirectory(dirC);
            Directory.CreateDirectory(dirRaw);

            SampleEditorSession sessionA = new SampleEditorSession(
                new DirectorySaveBackend(dirA, NullLogger<DirectorySaveBackend>.Instance)
            );
            SampleEditorSession sessionB = new SampleEditorSession(
                new DirectorySaveBackend(dirB, NullLogger<DirectorySaveBackend>.Instance)
            );
            SampleEditorSession sessionC = new SampleEditorSession(
                new DirectorySaveBackend(dirC, NullLogger<DirectorySaveBackend>.Instance)
            );
            SampleEditorSession sessionRaw = new SampleEditorSession(
                new DirectorySaveBackend(dirRaw, NullLogger<DirectorySaveBackend>.Instance)
            );
            try
            {
                sessionA.Stats.Replace(new SampleStats { Hp = 10 });
                sessionB.Stats.Replace(new SampleStats { Hp = 20 });
                sessionC.Stats.Replace(new SampleStats { Hp = 30 });
                sessionRaw.Stats.Replace(new SampleStats { Hp = 40 });

                IDisposable tokenA = LiveSessionRegistry.Register("Demo", sessionA);
                IDisposable tokenB = LiveSessionRegistry.Register("Demo", sessionB);
                IDisposable tokenC = LiveSessionRegistry.Register("Demo", sessionC);
                IDisposable tokenRaw = LiveSessionRegistry.Register("Demo (1)", sessionRaw);

                try
                {
                    List<SaveTreeNode> statsNodes = new List<SaveTreeNode>();
                    foreach (SaveTreeNode n in AllNodes())
                    {
                        if (n.Kind == SaveTreeNodeKind.LiveDocument && n.PropertyName == "Stats")
                            statsNodes.Add(n);
                    }

                    Assert.That(statsNodes.Count, Is.EqualTo(4));

                    // B を選択した状態で A を解除しても B が選択維持され、B にのみ適用されること
                    SaveTreeNode nodeB = statsNodes[1];
                    _panel.SelectTreeNodeForTests(nodeB);
                    _panel.SetViewModeForTests(json: true);
                    Assert.That(JsonField.value, Does.Contain("\"Hp\": 20"));

                    tokenA.Dispose();
                    Assert.That(_panel.SelectedNodeForTests, Is.Not.Null);
                    Assert.That(_panel.SelectedNodeForTests!.RegistrationId, Is.EqualTo(nodeB.RegistrationId));

                    _panel.SetJsonTextForTests("{ \"Hp\": 222 }");
                    _panel.ApplyForTests();
                    Assert.That(sessionB.Stats.Value.Hp, Is.EqualTo(222));
                    Assert.That(sessionA.Stats.Value.Hp, Is.EqualTo(10));
                    Assert.That(sessionC.Stats.Value.Hp, Is.EqualTo(30));
                    Assert.That(sessionRaw.Stats.Value.Hp, Is.EqualTo(40));

                    // B を解除すると未選択に戻ること
                    tokenB.Dispose();
                    Assert.That(_panel.SelectedNodeForTests, Is.Null);
                    Assert.That(IsShown(DetailContent), Is.False);

                    // 生の "Demo (1)" を編集しても sessionRaw のみが更新されること
                    SaveTreeNode nodeRaw = statsNodes[3];
                    SaveTreeNode? refreshedRaw = null;
                    foreach (SaveTreeNode n in AllNodes())
                    {
                        if (
                            n.Kind == SaveTreeNodeKind.LiveDocument
                            && n.PropertyName == "Stats"
                            && n.RegistrationId == nodeRaw.RegistrationId
                        )
                        {
                            refreshedRaw = n;
                            break;
                        }
                    }

                    Assert.That(refreshedRaw, Is.Not.Null);
                    _panel.SelectTreeNodeForTests(refreshedRaw);
                    _panel.SetViewModeForTests(json: true);
                    Assert.That(JsonField.value, Does.Contain("\"Hp\": 40"));
                    _panel.SetJsonTextForTests("{ \"Hp\": 444 }");
                    _panel.ApplyForTests();
                    Assert.That(sessionRaw.Stats.Value.Hp, Is.EqualTo(444));
                    Assert.That(sessionC.Stats.Value.Hp, Is.EqualTo(30));
                }
                finally
                {
                    tokenA.Dispose();
                    tokenB.Dispose();
                    tokenC.Dispose();
                    tokenRaw.Dispose();
                }
            }
            finally
            {
                sessionA.DisposeAsync().AsTask().GetAwaiter().GetResult();
                sessionB.DisposeAsync().AsTask().GetAwaiter().GetResult();
                sessionC.DisposeAsync().AsTask().GetAwaiter().GetResult();
                sessionRaw.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        [Test]
        public void ConcurrentLiveDocumentMutation_RejectsStaleApplyAndPreservesDraft()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.SampleProfile.Replace(new SampleProfile { Name = "hero", Level = 1 });
                SelectLiveDocument("SampleProfile");
                _panel.SetViewModeForTests(json: false);

                _panel.FieldsViewForTests!.SetTextForTests("Name", "draft-name");

                // 編集中にランタイム側が Level を更新
                _session.SampleProfile.Update(p => new SampleProfile { Name = p.Name, Level = 99 });

                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.True);
                Assert.That(_session.SampleProfile.Value.Name, Is.EqualTo("hero"));
                Assert.That(_session.SampleProfile.Value.Level, Is.EqualTo(99));
                Assert.That(_panel.FieldsViewForTests!.ToJson(), Does.Contain("draft-name"));
            }
        }

        [Test]
        public void ConcurrentLiveCollectionMutation_RejectsStaleApplyAndPreservesDraft()
        {
            using (LiveSessionRegistry.Register("game", _session))
            {
                _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
                SelectLiveDocument("Items");
                _panel.SetViewModeForTests(json: false);

                _panel.CollectionFieldsForTests!.EntryViewForTests("potion").SetTextForTests("Count", "8");

                // 編集中にランタイム側が別アイテムを追加
                _session.Items.Upsert(new SampleItem { ItemId = "elixir", Count = 2 });

                _panel.ApplyForTests();

                Assert.That(IsShown(ErrorBox), Is.True);
                Assert.That(_session.Items.Count, Is.EqualTo(2));
                Assert.That(_session.Items.Snapshot["potion"].Count, Is.EqualTo(3));
                Assert.That(_session.Items.Snapshot["elixir"].Count, Is.EqualTo(2));
                Assert.That(_panel.CollectionFieldsForTests!.ToJson(), Does.Contain("\"Count\": 8"));
            }
        }

        [Test]
        public void LiveMode_SyntheticMaskPassphrase_NeverExposedAcrossInitialRenderRedrawAndErrorLogs()
        {
            const string syntheticSecret = "SYNTHETIC-MASK-SECRET-999";
            string encryptedLiveDir = Path.Combine(_root, "encrypted-live");
            Directory.CreateDirectory(encryptedLiveDir);

            using EncryptedSaveBackend encryptedBackend = new EncryptedSaveBackend(
                new DirectorySaveBackend(encryptedLiveDir, NullLogger<DirectorySaveBackend>.Instance),
                syntheticSecret
            );
            SampleEditorSession encryptedSession = new SampleEditorSession(encryptedBackend);

            List<string> capturedLogs = new List<string>();
            UnityEngine.Application.LogCallback logHandler = (condition, stackTrace, _) =>
            {
                capturedLogs.Add(condition ?? string.Empty);
                if (!string.IsNullOrEmpty(stackTrace))
                    capturedLogs.Add(stackTrace);
            };
            UnityEngine.Application.logMessageReceived += logHandler;
            try
            {
                using (LiveSessionRegistry.Register("encrypted-live", encryptedSession))
                {
                    encryptedSession.SampleProfile.Replace(new SampleProfile { Name = "HeroVisible", Level = 3 });
                    SelectLiveDocument("SampleProfile");

                    Assert.That(JsonField.value ?? string.Empty, Does.Not.Contain(syntheticSecret));
                    Assert.That(ErrorBox.text ?? string.Empty, Does.Not.Contain(syntheticSecret));

                    // Switch tabs, refresh, and trigger a JSON validation error; synthetic passphrase must never leak.
                    _panel.SetViewModeForTests(json: true);
                    _panel.SetViewModeForTests(json: false);
                    _panel.RefreshForTests();
                    _panel.SetViewModeForTests(json: true);
                    _panel.SetJsonTextForTests("{ invalid json }");
                    _panel.ApplyForTests();

                    Assert.That(IsShown(ErrorBox), Is.True);
                    Assert.That(JsonField.value ?? string.Empty, Does.Not.Contain(syntheticSecret));
                    Assert.That(ErrorBox.text ?? string.Empty, Does.Not.Contain(syntheticSecret));
                    foreach (string log in capturedLogs)
                        Assert.That(log, Does.Not.Contain(syntheticSecret));
                }
            }
            finally
            {
                UnityEngine.Application.logMessageReceived -= logHandler;
                encryptedSession.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
    }
}

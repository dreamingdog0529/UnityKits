using System;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;
using R3;
using UnityEngine;
using UnityKits.Sandbox.DemoCommon;
using UnityKits.SaveData;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Schema;
using UnityKits.SaveData.Unity;

namespace UnityKits.Sandbox.SaveDataDemo
{
    public enum DemoRank
    {
        Novice = 0,
        Veteran = 1,
        Legend = 2,
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class DemoProfile
    {
        private const int DefaultProfileLevel = 1;
        private const float DefaultProfileSpeed = 3.5f;

        [MemoryPackOrder(0)]
        public string Name { get; set; } = "Hero";

        [MemoryPackOrder(1)]
        public int Level { get; set; } = DefaultProfileLevel;

        [MemoryPackOrder(2)]
        public float Speed { get; set; } = DefaultProfileSpeed;

        [MemoryPackOrder(3)]
        public bool Invincible { get; set; }

        [MemoryPackOrder(4)]
        public DemoRank Rank { get; set; } = DemoRank.Novice;

        // updater は CAS 下で再実行されうるため、インプレース変更ではなくコピーを返す。
        public DemoProfile WithLevel(int level) =>
            new DemoProfile
            {
                Name = Name,
                Level = level,
                Speed = Speed,
                Invincible = Invincible,
                Rank = Rank,
            };
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class DemoItem
    {
        [PlayerDataKey]
        [MemoryPackOrder(0)]
        public string ItemId { get; set; } = string.Empty;

        [MemoryPackOrder(1)]
        public int Count { get; set; }
    }

    [PlayerDataSession]
    [PlayerDataSingle(typeof(DemoProfile))]
    [PlayerDataCollection(typeof(DemoItem), "Items")]
    public sealed partial class DemoSession { }

    public sealed class LiveEditDemo : MonoBehaviour
    {
        private const float GuiPanelMargin = 12f;
        private const float GuiPanelWidth = 340f;
        private const float GuiPanelHeight = 290f;
        private const float AutoMutateIntervalSeconds = 2f;
        private const float GuiSectionSpace = 8f;
        private const int LevelIncrement = 1;
        private const int DefaultItemCount = 1;

        DemoSession _session;
        IDisposable _viewerToken;
        IDisposable _profileSubscription;
        IDisposable _itemsSubscription;
        bool _autoMutate;
        bool _isDestroyed;
        float _nextAutoMutateAt;
        int _itemSerial;

        async void Start()
        {
            var session = await DemoSession.OpenAsync(
                UnitySaveBackend.Create("PlayerDataDemo", NullLogger<DirectorySaveBackend>.Instance)
            );
            if (_isDestroyed)
            {
                await session.DisposeAsync();
                return;
            }

            _session = session;
            _profileSubscription = _session.DemoProfile.ObserveChanged().Subscribe(OnProfileChanged);
            _itemsSubscription = _session.Items.ObserveChanged().Subscribe(OnItemsChanged);

            _viewerToken = LiveSessionRegistry.Register("Demo", _session);
            UnityEngine.Debug.Log("[LiveEditDemo] session opened and registered");
        }

        void OnProfileChanged(DocChange<DemoProfile> change)
        {
            UnityEngine.Debug.Log(
                $"[LiveEditDemo] Profile Changed Level={change.Current.Level} Name={change.Current.Name}"
            );
        }

        void OnItemsChanged(BagChange<string, DemoItem> change)
        {
            UnityEngine.Debug.Log($"[LiveEditDemo] Items Changed kind={change.Kind} key={change.Key}");
        }

        void Update()
        {
            if (_autoMutate && UnityEngine.Time.time >= _nextAutoMutateAt)
            {
                _nextAutoMutateAt = UnityEngine.Time.time + AutoMutateIntervalSeconds;
                _session?.DemoProfile.Update(p => p.WithLevel(p.Level + LevelIncrement));
            }
        }

        void OnGUI()
        {
            var previousMatrix = DemoGuiLayout.BeginScaledGui(
                GuiPanelWidth,
                GuiPanelHeight,
                GuiPanelMargin,
                out var layout
            );

            GUILayout.BeginArea(layout.PanelRect, "SaveData Live Edit Demo", GUI.skin.window);
            if (_session == null)
            {
                GUILayout.Label("opening session...");
                GUILayout.FlexibleSpace();
                DemoGuiLayout.DrawBackToMenuButton();
                GUILayout.EndArea();
                DemoGuiLayout.EndScaledGui(previousMatrix);
                return;
            }

            var profile = _session.DemoProfile.Value;
            GUILayout.Label($"Name: {profile.Name}  Level: {profile.Level}  Speed: {profile.Speed}");
            GUILayout.Label($"Invincible: {profile.Invincible}  Rank: {profile.Rank}");
            GUILayout.Label($"Items: {_session.Items.Snapshot.Count}  IsDirty: {_session.IsDirty}");

            if (GUILayout.Button("Level +1 (game-side write)"))
            {
                _session.DemoProfile.Update(p => p.WithLevel(p.Level + LevelIncrement));
            }

            if (GUILayout.Button("Add Item (game-side write)"))
            {
                _itemSerial++;
                _session.Items.Upsert(new DemoItem { ItemId = $"item-{_itemSerial}", Count = DefaultItemCount });
            }

            _autoMutate = GUILayout.Toggle(_autoMutate, " Auto Level+1 every 2s");

            if (GUILayout.Button("CommitAsync"))
            {
                _ = _session.CommitAsync();
            }

            GUILayout.Space(GuiSectionSpace);
            DemoGuiLayout.DrawBackToMenuButton();

            GUILayout.EndArea();
            DemoGuiLayout.EndScaledGui(previousMatrix);
        }

        async void OnDestroy()
        {
            _isDestroyed = true;
            _viewerToken?.Dispose();
            if (_session != null)
            {
                var session = _session;
                _session = null;
                _profileSubscription?.Dispose();
                _itemsSubscription?.Dispose();
                await session.DisposeAsync();
            }
        }
    }
}

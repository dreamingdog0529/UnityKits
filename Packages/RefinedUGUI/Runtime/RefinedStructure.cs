using System.Collections.Generic;
using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI
{
    public class RefinedStructure : MonoBehaviour
    {
        private readonly List<Component> _members = new();

        private readonly List<Pressable> _focusCandidates = new();

        private readonly Subject<Unit> _structureChanged = new();

        private bool _isRebuilding;

        private bool _rebuildPending;

        private bool _removalRebuildPending;

        private bool _destroyed;

        public IReadOnlyList<Component> Members => _members;

        public Observable<Unit> StructureChanged => _structureChanged;

        internal IReadOnlyList<Pressable> FocusCandidates => _focusCandidates;

        protected void Awake()
        {
            Rebuild();
        }

        protected void OnDestroy()
        {
            _destroyed = true;
            _structureChanged.Dispose();
        }

        public void Rebuild()
        {
            if (_destroyed)
                return;

            if (_isRebuilding)
            {
                _rebuildPending = true;
                return;
            }

            _isRebuilding = true;
            try
            {
                var scope = RefinedScope.FindNearest(transform);
                if (scope != null)
                    scope.InjectSubtree();

                var scanned = ScanMembers();
                RebuildFocusCandidates(scanned);
                var changed = !MembersEqual(scanned);
                if (changed)
                {
                    _members.Clear();
                    _members.AddRange(scanned);
                }

                RefreshGroups();

                if (changed)
                {
                    _structureChanged.OnNext(Unit.Default);
                }
            }
            finally
            {
                _isRebuilding = false;
            }
        }

        internal void NotifyMembershipChanged(bool isRemoval)
        {
            if (_destroyed)
                return;

            if (isRemoval)
            {
                _removalRebuildPending = true;
                return;
            }

            _rebuildPending = true;
            FlushPendingRebuilds();
        }

        internal static void NotifyNearest(Transform transform, bool isRemoval)
        {
            var structure = FindNearest(transform);
            if (structure != null)
                structure.NotifyMembershipChanged(isRemoval);
        }

        internal static RefinedStructure FindNearest(Transform transform)
        {
            var current = transform;
            while (current != null)
            {
                if (current.TryGetComponent(out RefinedStructure structure))
                    return structure;

                current = current.parent;
            }

            return null;
        }

        private void FlushPendingRebuilds()
        {
            if (_isRebuilding)
                return;

            while (_rebuildPending && !_destroyed)
            {
                _rebuildPending = false;
                Rebuild();
            }
        }

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void LateUpdate()
        {
            if (_removalRebuildPending)
            {
                _removalRebuildPending = false;
                _rebuildPending = true;
            }

            FlushPendingRebuilds();
        }
#pragma warning restore UNT0021

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void OnTransformChildrenChanged()
        {
            NotifyMembershipChanged(false);
        }
#pragma warning restore UNT0021

        private List<Component> ScanMembers()
        {
            var members = new List<Component>();
            ScanMembers(transform, true, members);
            return members;
        }

        private void ScanMembers(Transform node, bool isStructureRoot, List<Component> members)
        {
            if (!isStructureRoot && (node.TryGetComponent(out RefinedStructure _) || node.TryGetComponent(out RefinedScope _)))
                return;

            CollectMembers(node.gameObject, members);

            for (var i = 0; i < node.childCount; i++)
            {
                ScanMembers(node.GetChild(i), false, members);
            }
        }

        private static void CollectMembers(GameObject gameObject, List<Component> members)
        {
            foreach (var interactable in gameObject.GetComponents<Interactable>())
            {
                members.Add(interactable);
            }

            foreach (var group in gameObject.GetComponents<RefinedGroup>())
            {
                members.Add(group);
            }

            foreach (var toggleGroup in gameObject.GetComponents<RefinedToggleGroup>())
            {
                members.Add(toggleGroup);
            }
        }

        private bool MembersEqual(List<Component> scanned)
        {
            if (scanned.Count != _members.Count)
                return false;

            for (var i = 0; i < scanned.Count; i++)
            {
                if (!ReferenceEquals(scanned[i], _members[i]))
                    return false;
            }

            return true;
        }

        private void RebuildFocusCandidates(List<Component> scanned)
        {
            _focusCandidates.Clear();

            foreach (var member in scanned)
            {
                if (member is Pressable pressable && pressable.isActiveAndEnabled)
                {
                    _focusCandidates.Add(pressable);
                }
            }
        }

        private void RefreshGroups()
        {
            foreach (var member in _members)
            {
                if (member is RefinedGroup group)
                {
                    group.RefreshMembership();
                }
            }
        }
    }
}

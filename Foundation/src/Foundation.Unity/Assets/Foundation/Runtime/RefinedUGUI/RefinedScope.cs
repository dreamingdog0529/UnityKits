using System.Collections.Generic;
using R3;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace RefinedUGUI
{
    public class RefinedScope : LifetimeScope
    {
        private readonly List<Component> _members = new();

        private readonly List<Pressable> _focusCandidates = new();

        private readonly HashSet<MonoBehaviour> _injectedComponents = new();

        private readonly Subject<Unit> _structureChanged = new();

        private bool _isRebuilding;

        private bool _rebuildPending;

        private bool _removalRebuildPending;

        private bool _destroyed;

        public IReadOnlyList<Component> Members => _members;

        public Observable<Unit> StructureChanged => _structureChanged;

        internal IReadOnlyList<Pressable> FocusCandidates => _focusCandidates;

        protected sealed override void Configure(IContainerBuilder builder)
        {
            builder.Register<RefinedScope>(_ => this, Lifetime.Scoped);
            ConfigureScope(builder);
        }

        protected virtual void ConfigureScope(IContainerBuilder builder) { }

        protected override LifetimeScope FindParent()
        {
            var ancestor = transform.parent;
            while (ancestor != null)
            {
                if (ancestor.TryGetComponent(out LifetimeScope scope))
                    return scope;

                ancestor = ancestor.parent;
            }

            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                foreach (var scope in root.GetComponentsInChildren<LifetimeScope>(true))
                {
                    if (scope != this && scope is not RefinedScope)
                        return scope;
                }
            }

            return null;
        }

        protected override void Awake()
        {
            base.Awake();
            Rebuild();
        }

        protected override void OnDestroy()
        {
            _destroyed = true;
            _structureChanged.Dispose();
            base.OnDestroy();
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
                InjectNewObjects();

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

        internal static RefinedScope FindNearest(Transform transform)
        {
            var current = transform;
            while (current != null)
            {
                if (current.TryGetComponent(out RefinedScope scope))
                    return scope;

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

        private void InjectNewObjects()
        {
            if (Container == null)
                return;

            _injectedComponents.RemoveWhere(static injected => injected == null);
            InjectNewObjects(transform, true);
        }

        private void InjectNewObjects(Transform node, bool isScopeRoot)
        {
            if (!isScopeRoot && node.TryGetComponent(out RefinedScope _))
                return;

            foreach (var behaviour in node.gameObject.GetComponents<MonoBehaviour>())
            {
                if (behaviour != null && _injectedComponents.Add(behaviour))
                {
                    Container.Inject(behaviour);
                }
            }

            for (var i = 0; i < node.childCount; i++)
            {
                InjectNewObjects(node.GetChild(i), false);
            }
        }

        private List<Component> ScanMembers()
        {
            var members = new List<Component>();
            ScanMembers(transform, true, members);
            return members;
        }

        private void ScanMembers(Transform node, bool isScopeRoot, List<Component> members)
        {
            if (!isScopeRoot && node.TryGetComponent(out RefinedScope _))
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

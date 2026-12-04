using System;
using System.Collections.Generic;

namespace UnityKits.Movement
{
    internal sealed class MotorAbilitySet
    {
        private readonly List<MovementAbility> _abilities = new List<MovementAbility>();

        private MovementAbility[] _snapshot = Array.Empty<MovementAbility>();
        private bool _snapshotDirty = true;
        private int _version;

        public IReadOnlyList<MovementAbility> Abilities => _abilities;

        public int Count => _abilities.Count;

        public bool Add(MovementAbility ability)
        {
            if (ability.Motor != null || _abilities.Contains(ability))
            {
                return false;
            }

            _abilities.Add(ability);
            _snapshotDirty = true;
            _version++;
            return true;
        }

        public bool Remove(MovementAbility ability)
        {
            if (ability == null || !_abilities.Remove(ability))
            {
                return false;
            }

            _snapshotDirty = true;
            _version++;
            return true;
        }

        public bool Contains(MovementAbility ability)
        {
            return _abilities.Contains(ability);
        }

        public T Get<T>()
            where T : MovementAbility
        {
            var abilities = Snapshot();
            for (var i = 0; i < abilities.Length; i++)
            {
                if (abilities[i] is T match)
                {
                    return match;
                }
            }

            return null;
        }

        // 返した配列は呼び出し側が保持する。登録が変わると次の呼び出しで新しい配列へ作り替えるため、保持中の配列は変わらない
        public MovementAbility[] Snapshot()
        {
            if (_snapshotDirty)
            {
                _snapshot = _abilities.Count == 0 ? Array.Empty<MovementAbility>() : _abilities.ToArray();
                _snapshotDirty = false;
            }

            return _snapshot;
        }

        public MovementAbility ResolveVelocityOwner()
        {
            if (_abilities.Count == 0)
            {
                return null;
            }

            var abilities = Snapshot();
            MovementAbility owner = null;
            var ownerPriority = int.MinValue;
            for (var i = 0; i < abilities.Length; i++)
            {
                var ability = abilities[i];
                if (!ability.IsEnabled)
                {
                    continue;
                }

                var priority = ability.VelocityPriority;
                if (!priority.HasValue)
                {
                    continue;
                }

                if (owner == null || priority.Value > ownerPriority)
                {
                    owner = ability;
                    ownerPriority = priority.Value;
                }
            }

            return owner;
        }

        public void InvokeBeforeStep(in AbilityContext context)
        {
            if (_abilities.Count == 0)
            {
                return;
            }

            var version = _version;
            var snapshot = Snapshot();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var ability = snapshot[i];
                if (ability.IsEnabled && (version == _version || Contains(ability)))
                {
                    ability.OnBeforeStep(in context);
                }
            }
        }

        public void InvokeAfterStep(in AbilityContext context)
        {
            if (_abilities.Count == 0)
            {
                return;
            }

            var version = _version;
            var snapshot = Snapshot();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var ability = snapshot[i];
                if (ability.IsEnabled && (version == _version || Contains(ability)))
                {
                    ability.OnAfterStep(in context);
                }
            }
        }

        // テレポートの知らせは有効かどうかに関わらず全アビリティへ届ける。無効の間に残った予約を再有効化したときに発火させないため
        public void InvokeTeleported()
        {
            if (_abilities.Count == 0)
            {
                return;
            }

            var version = _version;
            var snapshot = Snapshot();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var ability = snapshot[i];
                if (version == _version || Contains(ability))
                {
                    ability.OnTeleported();
                }
            }
        }

        public void NotifyGroundedChanged(bool isGrounded)
        {
            if (_abilities.Count == 0)
            {
                return;
            }

            var version = _version;
            var snapshot = Snapshot();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var ability = snapshot[i];
                if (ability.IsEnabled && (version == _version || Contains(ability)))
                {
                    ability.OnGroundedChanged(isGrounded);
                }
            }
        }
    }
}

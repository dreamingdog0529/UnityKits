using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MotorAbilitySet
    {
        private readonly List<MovementAbility> _abilities = new List<MovementAbility>();

        public IReadOnlyList<MovementAbility> Abilities => _abilities;

        public int Count => _abilities.Count;

        public bool Add(MovementAbility ability)
        {
            if (ability.Motor != null || _abilities.Contains(ability))
            {
                return false;
            }

            _abilities.Add(ability);
            return true;
        }

        public bool Remove(MovementAbility ability)
        {
            return ability != null && _abilities.Remove(ability);
        }

        public bool Contains(MovementAbility ability)
        {
            return _abilities.Contains(ability);
        }

        public T Get<T>()
            where T : MovementAbility
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                if (_abilities[i] is T match)
                {
                    return match;
                }
            }

            return null;
        }

        public MovementAbility[] Snapshot()
        {
            return _abilities.ToArray();
        }

        public MovementAbility ResolveVelocityOwner()
        {
            MovementAbility owner = null;
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (!ability.IsEnabled || !ability.VelocityOwnership.ClaimsOwnership)
                {
                    continue;
                }

                if (owner == null || ability.VelocityOwnership.Outranks(owner.VelocityOwnership))
                {
                    owner = ability;
                }
            }

            return owner;
        }

        public void InvokeStepStart(in AbilityFrame frame)
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (ability.IsEnabled)
                {
                    ability.OnStepStart(in frame);
                }
            }
        }

        public void AccumulateDisplacement(in AbilityFrame frame, ref Vector3 displacement)
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (ability.IsEnabled)
                {
                    ability.AccumulateDisplacement(in frame, ref displacement);
                }
            }
        }

        public void InvokeStepEnd(in AbilityFrame frame)
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (ability.IsEnabled)
                {
                    ability.OnStepEnd(in frame);
                }
            }
        }

        // テレポートの知らせは有効かどうかに関わらず全アビリティへ届ける。無効の間に残った予約を再有効化したときに発火させないため
        public void InvokeTeleported()
        {
            var snapshot = Snapshot();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var ability = snapshot[i];
                if (Contains(ability))
                {
                    ability.OnTeleported();
                }
            }
        }

        public void InvokeImpulseDeparture()
        {
            var snapshot = Snapshot();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var ability = snapshot[i];
                if (Contains(ability) && ability.IsEnabled)
                {
                    ability.OnImpulseDeparture();
                }
            }
        }

        public void NotifyGroundedChanged(bool grounded)
        {
            for (var i = 0; i < _abilities.Count; i++)
            {
                var ability = _abilities[i];
                if (ability.IsEnabled)
                {
                    ability.OnGroundedChanged(grounded);
                }
            }
        }
    }
}

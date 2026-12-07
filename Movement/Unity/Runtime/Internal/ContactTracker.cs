using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class ContactTracker
    {
        private const int InitialCapacity = 8;

        private List<Entry> _previous = new List<Entry>(InitialCapacity);
        private List<Entry> _current = new List<Entry>(InitialCapacity);

        public void Clear()
        {
            _previous.Clear();
            _current.Clear();
        }

        public void Update(List<MovementHit> hits, Action<MotorContact> onContactChanged)
        {
            _current.Clear();

            for (var i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                var surface = hit.Surface;
                if (surface == null)
                {
                    continue;
                }

                var target = surface.GameObject;
                if (target == null || Contains(_current, target))
                {
                    continue;
                }

                _current.Add(new Entry(target, hit.Point, hit.Normal));
            }

            if (onContactChanged != null)
            {
                for (var i = 0; i < _current.Count; i++)
                {
                    var entry = _current[i];
                    var phase = Contains(_previous, entry.GameObject) ? ContactPhase.Stay : ContactPhase.Enter;
                    onContactChanged(new MotorContact(phase, entry.GameObject, entry.Point, entry.Normal));
                }

                for (var i = 0; i < _previous.Count; i++)
                {
                    var entry = _previous[i];
                    if (!Contains(_current, entry.GameObject))
                    {
                        onContactChanged(
                            new MotorContact(ContactPhase.Exit, entry.GameObject, entry.Point, entry.Normal)
                        );
                    }
                }
            }

            var swap = _previous;
            _previous = _current;
            _current = swap;
        }

        private static bool Contains(List<Entry> entries, GameObject target)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (ReferenceEquals(entries[i].GameObject, target))
                {
                    return true;
                }
            }

            return false;
        }

        private readonly struct Entry
        {
            public Entry(GameObject gameObject, Vector3 point, Vector3 normal)
            {
                GameObject = gameObject;
                Point = point;
                Normal = normal;
            }

            public GameObject GameObject { get; }

            public Vector3 Point { get; }

            public Vector3 Normal { get; }
        }
    }
}

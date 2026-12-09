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
        private readonly List<MotorContact> _notifications = new List<MotorContact>(InitialCapacity);
        private bool _isNotifying;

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

            if (onContactChanged == null)
            {
                SwapBuffers();
                return;
            }

            var useSharedBuffer = !_isNotifying;
            var notifications = useSharedBuffer ? _notifications : new List<MotorContact>(InitialCapacity);
            if (useSharedBuffer)
            {
                notifications.Clear();
            }

            for (var i = 0; i < _current.Count; i++)
            {
                var entry = _current[i];
                var phase = Contains(_previous, entry.GameObject) ? ContactPhase.Stay : ContactPhase.Enter;
                notifications.Add(new MotorContact(phase, entry.GameObject, entry.Point, entry.Normal));
            }

            for (var i = 0; i < _previous.Count; i++)
            {
                var entry = _previous[i];
                if (entry.GameObject == null)
                {
                    notifications.Add(new MotorContact(ContactPhase.Exit, null, entry.Point, entry.Normal));
                    continue;
                }

                if (!Contains(_current, entry.GameObject))
                {
                    notifications.Add(new MotorContact(ContactPhase.Exit, entry.GameObject, entry.Point, entry.Normal));
                }
            }

            SwapBuffers();

            if (notifications.Count == 0)
            {
                return;
            }

            if (useSharedBuffer)
            {
                _isNotifying = true;
            }

            try
            {
                for (var i = 0; i < notifications.Count; i++)
                {
                    onContactChanged(notifications[i]);
                }
            }
            finally
            {
                if (useSharedBuffer)
                {
                    notifications.Clear();
                    _isNotifying = false;
                }
            }
        }

        private void SwapBuffers()
        {
            var swap = _previous;
            _previous = _current;
            _current = swap;
            _current.Clear();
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

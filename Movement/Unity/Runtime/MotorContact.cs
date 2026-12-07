using System;
using UnityEngine;

namespace UnityKits.Movement
{
    public enum ContactPhase
    {
        Enter = 0,
        Stay = 1,
        Exit = 2,
    }

    public readonly struct MotorContact : IEquatable<MotorContact>
    {
        public MotorContact(ContactPhase phase, GameObject gameObject, Vector3 point, Vector3 normal)
        {
            Phase = phase;
            GameObject = gameObject;
            Point = point;
            Normal = normal;
        }

        public ContactPhase Phase { get; }

        public GameObject GameObject { get; }

        public Vector3 Point { get; }

        public Vector3 Normal { get; }

        public bool Equals(MotorContact other)
        {
            return Phase == other.Phase
                && GameObject == other.GameObject
                && Point.Equals(other.Point)
                && Normal.Equals(other.Normal);
        }

        public override bool Equals(object obj)
        {
            return obj is MotorContact other && Equals(other);
        }

        public override int GetHashCode()
        {
            var objectHash = GameObject != null ? GameObject.GetHashCode() : 0;
            return HashCode.Combine(Phase, objectHash, Point, Normal);
        }

        public static bool operator ==(MotorContact left, MotorContact right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(MotorContact left, MotorContact right)
        {
            return !left.Equals(right);
        }
    }
}

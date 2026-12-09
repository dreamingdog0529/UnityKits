namespace UnityKits.Pooling
{
    internal sealed class PoolSlot<T>
        where T : class
    {
        internal const uint InitialGeneration = 1;

        internal PoolSlot(ObjectPool<T> owner, T item)
            : this(owner, item, InitialGeneration) { }

        internal PoolSlot(ObjectPool<T> owner, T item, uint generation)
        {
            Owner = owner;
            Item = item;
            Generation = generation;
        }

        internal ObjectPool<T> Owner { get; }

        internal T Item { get; set; }

        internal uint Generation { get; private set; }

        internal void AdvanceGeneration()
        {
            unchecked
            {
                Generation++;
            }

            if (Generation == 0)
            {
                Generation = InitialGeneration;
            }
        }
    }
}

namespace UnityKits.Foundation.Pooling
{
    public interface IPooledObjectPolicy<T>
        where T : class
    {
        T Create();

        bool Return(T obj);
    }

    public abstract class PooledObjectPolicy<T> : IPooledObjectPolicy<T>
        where T : class
    {
        public abstract T Create();

        public abstract bool Return(T obj);
    }
}

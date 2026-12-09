namespace UnityKits.Pooling
{
    public interface IPooledObjectPolicy<T>
        where T : class
    {
        T Create();

        void OnRent(T item);

        void OnReturn(T item);

        void OnDestroy(T item);
    }
}

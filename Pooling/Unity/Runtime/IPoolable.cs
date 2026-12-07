namespace UnityKits.Pooling
{
    public interface IPoolable
    {
        void OnRent();

        void OnReturn();
    }
}

#pragma warning disable CS1591
namespace UnityKits.Pooling
{
    public interface IPoolable
    {
        void OnRent();

        void OnReturn();
    }
}

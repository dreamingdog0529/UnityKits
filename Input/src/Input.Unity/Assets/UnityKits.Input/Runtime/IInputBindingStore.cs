#nullable enable

namespace UnityKits.Input
{
    public interface IInputBindingStore
    {
        string? Load();

        void Save(string json);

        void Clear();
    }
}

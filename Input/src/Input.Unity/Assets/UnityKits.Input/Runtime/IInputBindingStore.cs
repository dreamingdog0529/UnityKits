#nullable enable

namespace UnityKits.Input
{
    /// <summary>
    /// バインディング上書き（JSON）の保存先。
    /// テストで差し替えられるよう抽象化している。
    /// </summary>
    public interface IInputBindingStore
    {
        /// <summary>保存済みの JSON を返す。なければ null</summary>
        string? Load();

        /// <summary>JSON を保存する</summary>
        void Save(string json);

        /// <summary>保存済みの JSON を消す</summary>
        void Clear();
    }
}

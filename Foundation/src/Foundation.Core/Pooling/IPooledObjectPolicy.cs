using System.Diagnostics.CodeAnalysis;

namespace Foundation.Pooling
{
    /// <summary>
    /// プールするオブジェクトの生成と、返却時の後始末を担う方針。
    /// Microsoft.Extensions.ObjectPool の IPooledObjectPolicy と同じ形。
    /// </summary>
    /// <typeparam name="T">プールするオブジェクトの型。</typeparam>
    public interface IPooledObjectPolicy<T>
        where T : class
    {
        /// <summary>プールが空のときに新しいオブジェクトを作る。</summary>
        T Create();

        /// <summary>
        /// 返却されたオブジェクトを再利用できる状態に戻す。
        /// false を返すと、そのオブジェクトはプールに残らず捨てられる。
        /// </summary>
        [SuppressMessage(
            "Naming",
            "CA1716",
            Justification = "Microsoft.Extensions.ObjectPool の IPooledObjectPolicy と同じ API 形状を保つため。"
        )]
        bool Return(T obj);
    }

    /// <summary>
    /// <see cref="IPooledObjectPolicy{T}"/> の継承用ベース。
    /// Microsoft.Extensions.ObjectPool の PooledObjectPolicy と同じ形。
    /// </summary>
    /// <typeparam name="T">プールするオブジェクトの型。</typeparam>
    public abstract class PooledObjectPolicy<T> : IPooledObjectPolicy<T>
        where T : class
    {
        public abstract T Create();

        [SuppressMessage(
            "Naming",
            "CA1716",
            Justification = "Microsoft.Extensions.ObjectPool の PooledObjectPolicy と同じ API 形状を保つため。"
        )]
        public abstract bool Return(T obj);
    }
}

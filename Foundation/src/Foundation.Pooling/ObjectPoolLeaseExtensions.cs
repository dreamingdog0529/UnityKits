using Microsoft.Extensions.ObjectPool;

namespace UnityKits.Foundation.Pooling
{
    public static class ObjectPoolLeaseExtensions
    {
        public static PooledObjectLease<T> Lease<T>(this ObjectPool<T> pool)
            where T : class
        {
            Throw.IfArgumentNull(pool);

            return new PooledObjectLease<T>(pool, pool.Get());
        }
    }
}

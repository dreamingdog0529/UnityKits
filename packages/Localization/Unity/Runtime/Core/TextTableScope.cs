using System;
using System.Threading;

namespace UnityKits.Localization
{
    public sealed class TextTableScope : IDisposable
    {
        private LocalizationService? _service;
        private readonly string _tableId;
        private readonly int _generation;
        private int _disposed;

        internal TextTableScope(LocalizationService service, string tableId, int generation)
        {
            _service = service;
            _tableId = tableId;
            _generation = generation;
        }

        public string TableId => _tableId;

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            var service = Interlocked.Exchange(ref _service, null);
            service?.ReleaseScope(_tableId, _generation);
        }
    }
}

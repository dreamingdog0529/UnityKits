namespace UnityKits.Input
{
    internal sealed class MapState
    {
        internal InputService Service { get; }

        internal uint ActivatedAtStep { get; set; }

        internal MapState(InputService service)
        {
            Service = service;
        }
    }
}

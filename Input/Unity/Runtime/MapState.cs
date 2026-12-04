namespace UnityKits.Input
{
    internal sealed class MapState
    {
        internal readonly InputService Service;
        internal uint ActivatedAtStep;

        internal MapState(InputService service)
        {
            Service = service;
        }
    }
}

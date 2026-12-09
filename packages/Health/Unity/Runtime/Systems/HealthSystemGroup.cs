using Unity.Entities;

namespace UnityKits.Health
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial class HealthSystemGroup : ComponentSystemGroup { }
}

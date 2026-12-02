using UnityEngine;

namespace RefinedUGUI
{
    internal static class RefinedScopeMembership
    {
        public static void SignalChanged(Component member)
        {
            var scope = RefinedScope.FindNearest(member.transform);
            if (scope != null)
            {
                scope.NotifyMembershipChanged(false);
            }
        }

        public static void SignalRemoved(Component member)
        {
            var scope = RefinedScope.FindNearest(member.transform);
            if (scope != null)
            {
                scope.NotifyMembershipChanged(true);
            }
        }
    }
}

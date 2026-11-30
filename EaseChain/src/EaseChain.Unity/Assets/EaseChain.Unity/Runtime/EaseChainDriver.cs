using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace EaseChain.Unity
{
    public static class EaseChainDriver
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            TweenEngine.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
            if (root.subSystemList == null)
            {
                return;
            }
            for (int i = 0; i < root.subSystemList.Length; i++)
            {
                if (root.subSystemList[i].type != typeof(Update))
                {
                    continue;
                }
                var children = new List<PlayerLoopSystem>();
                if (root.subSystemList[i].subSystemList != null)
                {
                    foreach (PlayerLoopSystem child in root.subSystemList[i].subSystemList)
                    {
                        if (child.type != typeof(EaseChainDriver))
                        {
                            children.Add(child);
                        }
                    }
                }
                children.Add(new PlayerLoopSystem
                {
                    type = typeof(EaseChainDriver),
                    updateDelegate = Tick,
                });
                root.subSystemList[i].subSystemList = children.ToArray();
                PlayerLoop.SetPlayerLoop(root);
                return;
            }
        }

        private static void Tick()
        {
            TweenEngine.Update(Time.deltaTime);
            TweenEngine.UpdateUnscaled(Time.unscaledDeltaTime);
        }
    }
}

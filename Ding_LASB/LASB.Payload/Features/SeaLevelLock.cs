using System;
using System.Reflection;

namespace LASB.Payload.Features
{
    /// <summary>
    /// 锁定海平面：在 SeaManager.IncreaseDepth 执行前把正数上涨量清零，
    /// 保留换季步数重置、小目标刷新等后续流程，同时不影响卡牌降低海平面。
    /// </summary>
    public static class SeaLevelLock
    {
        private const string PatchId = "LASB.SeaLevelLock";

        private static readonly HarmonyPatcher Patcher = new HarmonyPatcher(PatchId);
        private static volatile bool _active;

        public static void Start()
        {
            Patcher.Install(InstallPatch);
            _active = true;
        }

        public static void Stop()
        {
            _active = false;
        }

        private static void OnIncreaseDepthPrefix(ref float __0)
        {
            if (_active && __0 > 0f)
            {
                __0 = 0f;
            }
        }

        private static void InstallPatch()
        {
            Type seaManager = ReflectionTools.FindType("SeaManager");
            MethodInfo increaseDepth = ReflectionTools.FindMethod(
                seaManager,
                "IncreaseDepth",
                typeof(float),
                typeof(bool),
                typeof(bool));

            Patcher.Prefix(increaseDepth, typeof(SeaLevelLock), nameof(OnIncreaseDepthPrefix));
        }
    }
}

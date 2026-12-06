using System;
using System.Collections.Generic;
using System.Reflection;
using Ding_LASB.Shared;

namespace LASB.Payload
{
    /// <summary>
    /// 主线程调度泵。管道线程不能直接调用大部分 Unity API，
    /// 通过给每帧常驻执行的 UnitySynchronizationContext.Exec 挂 Postfix，把待执行动作放到主线程消费。
    /// </summary>
    internal static class MainThreadPump
    {
        private const string PatchId = "LASB.MainThreadPump";

        private static readonly HarmonyPatcher Patcher = new HarmonyPatcher(PatchId);
        private static readonly Queue<Action> Actions = new Queue<Action>();
        private static readonly object Lock = new object();

        public static void Post(Action action)
        {
            if (action == null)
            {
                return;
            }

            lock (Lock)
            {
                Actions.Enqueue(action);
            }

            Patcher.Install(InstallPatch);
        }

        private static void OnExecPostfix()
        {
            Action action = null;
            lock (Lock)
            {
                if (Actions.Count > 0)
                {
                    action = Actions.Dequeue();
                }
            }

            if (action == null)
            {
                return;
            }

            try
            {
                action();
            }
            catch (Exception error)
            {
                Logs.Write("主线程任务失败", error);
            }
        }

        private static void InstallPatch()
        {
            Type contextType = ReflectionTools.FindType("UnityEngine.UnitySynchronizationContext");
            MethodInfo exec = ReflectionTools.FindMethod(contextType, "Exec");
            Patcher.Postfix(exec, typeof(MainThreadPump), nameof(OnExecPostfix));
        }
    }
}

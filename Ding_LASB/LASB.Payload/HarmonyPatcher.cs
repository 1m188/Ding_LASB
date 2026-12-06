using System;
using System.Reflection;
using Ding_LASB.Shared;
using HarmonyLib;

namespace LASB.Payload
{
    /// <summary>
    /// Harmony 2 补丁安装器。每个功能持有一个实例，负责 Harmony 实例管理和一次性安装。
    /// </summary>
    internal sealed class HarmonyPatcher
    {
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly object _lock = new object();
        private readonly string _id;

        private Harmony _harmony;
        private bool _installed;

        public HarmonyPatcher(string id)
        {
            _id = id;
        }

        public void Install(Action install)
        {
            if (_installed)
            {
                return;
            }

            lock (_lock)
            {
                if (_installed)
                {
                    return;
                }

                try
                {
                    install();
                }
                catch
                {
                    UnpatchAll();
                    throw;
                }

                _installed = true;
                Logs.Write("Harmony patch 已安装: " + _id);
            }
        }

        public void Prefix(MethodBase target, Type patchType, string methodName)
        {
            MethodInfo method = FindPatchMethod(patchType, methodName);
            Patch(target, method, null);
        }

        public void Postfix(MethodBase target, Type patchType, string methodName)
        {
            MethodInfo method = FindPatchMethod(patchType, methodName);
            Patch(target, null, method);
        }

        public void Patch(MethodBase target, MethodInfo prefix, MethodInfo postfix)
        {
            if (_harmony == null)
            {
                _harmony = new Harmony(_id);
            }

            _harmony.Patch(
                target,
                prefix == null ? null : new HarmonyMethod(prefix),
                postfix == null ? null : new HarmonyMethod(postfix));
        }

        private void UnpatchAll()
        {
            if (_harmony == null)
            {
                return;
            }

            try
            {
                _harmony.UnpatchAll(_id);
            }
            catch (Exception error)
            {
                Logs.Write("撤销 Harmony patch 失败: " + _id, error);
            }
        }

        private static MethodInfo FindPatchMethod(Type patchType, string methodName)
        {
            return patchType.GetMethod(methodName, AnyStatic)
                ?? throw new InvalidOperationException("找不到补丁方法: " + patchType.Name + "." + methodName);
        }
    }
}

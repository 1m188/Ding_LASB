using System;
using System.Reflection;

namespace LASB.Payload.Features
{
    /// <summary>
    /// 自动完成小目标：在两种小目标实现（高度类、相邻地块类）的非预览判定结束后，
    /// 直接标记为已完成，走游戏原生结算、奖励与成就检测流程。
    /// </summary>
    public static class MiniObjectiveAutoComplete
    {
        private const string PatchId = "LASB.MiniObjectiveAutoComplete";
        private const BindingFlags AnyField = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly HarmonyPatcher Patcher = new HarmonyPatcher(PatchId);
        private static readonly object[] TrueArgs = { true };
        private static readonly object[] FalseArgs = { false };

        private static volatile bool _active;

        private static MethodInfo _neighboursSetDone;
        private static MethodInfo _neighboursSetFailed;
        private static MethodInfo _lvlAboveSeaSetDone;
        private static MethodInfo _lvlAboveSeaSetFailed;

        private static FieldInfo _gameManagerInstance;
        private static MethodInfo _getMiniObjectivesManager;
        private static FieldInfo _objectivesField;
        private static MethodInfo _managerManage;

        public static void Start()
        {
            Patcher.Install(InstallPatch);
            _active = true;
            MainThreadPump.Post(TriggerNow);
        }

        public static void Stop()
        {
            _active = false;
        }

        private static void OnNeighboursManagePostfix(object __instance, object __0, bool __1)
        {
            if (!_active || __0 == null || __1)
            {
                return;
            }

            _neighboursSetFailed.Invoke(__instance, FalseArgs);
            _neighboursSetDone.Invoke(__instance, TrueArgs);
        }

        private static void OnLvlAboveSeaManagePostfix(object __instance, object __0, bool __1)
        {
            if (!_active || __0 == null || __1)
            {
                return;
            }

            _lvlAboveSeaSetFailed.Invoke(__instance, FalseArgs);
            _lvlAboveSeaSetDone.Invoke(__instance, TrueArgs);
        }

        private static void TriggerNow()
        {
            if (!_active)
            {
                return;
            }

            object gameManager = _gameManagerInstance.GetValue(null);
            if (gameManager == null)
            {
                return;
            }

            object manager = _getMiniObjectivesManager.Invoke(gameManager, null);
            if (manager == null || _objectivesField.GetValue(manager) == null)
            {
                return;
            }

            _managerManage.Invoke(manager, FalseArgs);
        }

        private static void InstallPatch()
        {
            Type tileType = ReflectionTools.FindType("Assets.Scripts.Tile");

            Type neighboursType = ReflectionTools.FindType("Assets.Scripts.MiniObjectives.ObjectiveImplementations.NeighboursObjective");
            MethodInfo neighboursManage = ReflectionTools.FindMethod(neighboursType, "Manage", tileType, typeof(bool));
            _neighboursSetDone = ReflectionTools.FindMethod(neighboursType, "set_isDone", typeof(bool));
            _neighboursSetFailed = ReflectionTools.FindMethod(neighboursType, "set_isFailed", typeof(bool));

            Type lvlAboveSeaType = ReflectionTools.FindType("Assets.Scripts.MiniObjectives.ObjectiveImplementations.TileLvlAboveSeaObjective");
            MethodInfo lvlAboveSeaManage = ReflectionTools.FindMethod(lvlAboveSeaType, "Manage", tileType, typeof(bool));
            _lvlAboveSeaSetDone = ReflectionTools.FindMethod(lvlAboveSeaType, "set_isDone", typeof(bool));
            _lvlAboveSeaSetFailed = ReflectionTools.FindMethod(lvlAboveSeaType, "set_isFailed", typeof(bool));

            Type gameManagerType = ReflectionTools.FindType("Assets.Scripts.GameManager");
            _gameManagerInstance = gameManagerType.GetField("instance", AnyField)
                ?? throw new InvalidOperationException("找不到静态字段: Assets.Scripts.GameManager.instance");
            _getMiniObjectivesManager = ReflectionTools.FindMethod(gameManagerType, "get_miniObjectivesManager");

            Type managerType = ReflectionTools.FindType("Assets.Scripts.MiniObjectives.MiniObjectivesManager");
            _objectivesField = managerType.GetField("objectives", AnyField)
                ?? throw new InvalidOperationException("找不到实例字段: Assets.Scripts.MiniObjectives.MiniObjectivesManager.objectives");
            _managerManage = ReflectionTools.FindMethod(managerType, "Manage", typeof(bool));

            Patcher.Postfix(neighboursManage, typeof(MiniObjectiveAutoComplete), nameof(OnNeighboursManagePostfix));
            Patcher.Postfix(lvlAboveSeaManage, typeof(MiniObjectiveAutoComplete), nameof(OnLvlAboveSeaManagePostfix));
        }
    }
}

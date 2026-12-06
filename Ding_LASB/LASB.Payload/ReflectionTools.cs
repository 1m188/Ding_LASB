using System;
using System.Reflection;

namespace LASB.Payload
{
    /// <summary>
    /// 游戏程序集的反射查找工具。
    /// </summary>
    internal static class ReflectionTools
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly string[] Assemblies =
        {
            "Assembly-CSharp",
            "Assembly-CSharp-firstpass",
            "UnityEngine.CoreModule",
        };

        public static Type FindType(string name)
        {
            return FindType(name, true);
        }

        public static Type FindType(string name, bool throwIfMissing)
        {
            foreach (string assemblyName in Assemblies)
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != assemblyName)
                    {
                        continue;
                    }

                    Type type = assembly.GetType(name);
                    if (type != null)
                    {
                        return type;
                    }

                    break;
                }
            }

            if (throwIfMissing)
            {
                throw new InvalidOperationException("找不到游戏类型: " + name);
            }

            return null;
        }

        public static MethodInfo FindMethod(Type type, string name, params Type[] parameters)
        {
            return type.GetMethod(name, AnyInstance, null, parameters, null)
                ?? throw new InvalidOperationException("找不到实例方法: " + type.FullName + "." + name);
        }

        public static MethodInfo FindStaticMethod(Type type, string name, params Type[] parameters)
        {
            return type.GetMethod(name, AnyStatic, null, parameters, null)
                ?? throw new InvalidOperationException("找不到静态方法: " + type.FullName + "." + name);
        }
    }
}

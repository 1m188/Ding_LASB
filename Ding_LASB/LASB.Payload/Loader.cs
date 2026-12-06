using System;
using System.IO;
using System.Reflection;
using Ding_LASB.Shared;

namespace LASB.Payload
{
    public static class Loader
    {
        private const string HarmonyResource = "0Harmony.dll";

        public static int Initialize()
        {
            try
            {
                LoadHarmony();
                RegisterShutdownHooks();
                CommandServer.Start();
                return 0;
            }
            catch (Exception error)
            {
                Logs.Write("负载初始化失败", error);
                throw;
            }
        }

        private static void RegisterShutdownHooks()
        {
            AppDomain.CurrentDomain.ProcessExit += (_, __) => CommandServer.Shutdown();
            AppDomain.CurrentDomain.DomainUnload += (_, __) => CommandServer.Shutdown();

            Type application = ReflectionTools.FindType("UnityEngine.Application", false);
            EventInfo quitting = application?.GetEvent("quitting", BindingFlags.Public | BindingFlags.Static);
            if (quitting != null)
            {
                Delegate handler = Delegate.CreateDelegate(
                    quitting.EventHandlerType,
                    typeof(CommandServer),
                    nameof(CommandServer.Shutdown));
                quitting.AddEventHandler(null, handler);
            }
        }

        private static void LoadHarmony()
        {
            byte[] data = ReadResource(HarmonyResource);
            string directory = Path.Combine(Path.GetTempPath(), "LASB");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, HarmonyResource);

            if (!File.Exists(path) || new FileInfo(path).Length != data.Length)
            {
                File.WriteAllBytes(path, data);
            }

            try
            {
                Assembly.LoadFrom(path);
            }
            catch (Exception error)
            {
                Logs.Write("加载 0Harmony.dll 失败，重写后重试", error);
                File.WriteAllBytes(path, data);
                Assembly.LoadFrom(path);
            }
        }

        private static byte[] ReadResource(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("缺少内嵌资源: " + name);
                }

                byte[] data = new byte[(int)stream.Length];
                int offset = 0;

                while (offset < data.Length)
                {
                    int read = stream.Read(data, offset, data.Length - offset);
                    if (read == 0)
                    {
                        throw new EndOfStreamException("读取内嵌资源失败: " + name);
                    }

                    offset += read;
                }

                return data;
            }
        }
    }
}

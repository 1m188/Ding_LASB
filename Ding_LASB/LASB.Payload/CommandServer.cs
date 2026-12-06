using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Ding_LASB.Shared;

namespace LASB.Payload
{
    internal static class CommandServer
    {
        // Features 命名空间下的 public static 类都是一个功能，约定提供 Start/Stop，且 Stop 必须幂等。
        private const string FeaturesNamespace = "LASB.Payload.Features";
        private const BindingFlags StaticPublic = BindingFlags.Public | BindingFlags.Static;

        private const uint PipeAccessDuplex = 0x00000003;
        private const uint PipeTypeByte = 0x00000000;
        private const uint PipeReadmodeByte = 0x00000000;
        private const uint PipeWait = 0x00000000;
        private const int ErrorPipeConnected = 535;
        private const int BufferSize = 4096;

        private static readonly string PipeName = "lasb_" + Process.GetCurrentProcess().Id;

        public static void Run()
        {
            Logs.Write("负载已启动");
            SafeStopAll();

            while (true)
            {
                try
                {
                    Serve();
                }
                catch (Exception error)
                {
                    Logs.Write("命令服务异常", error);
                    Thread.Sleep(500);
                }
            }
        }

        private static void Serve()
        {
            IntPtr handle = Native.CreateNamedPipe(
                @"\\.\pipe\" + PipeName,
                PipeAccessDuplex,
                PipeTypeByte | PipeReadmodeByte | PipeWait,
                1,
                BufferSize,
                BufferSize,
                0,
                IntPtr.Zero);

            if (handle == new IntPtr(-1))
            {
                Logs.Write("CreateNamedPipe 失败: " + Marshal.GetLastWin32Error());
                Thread.Sleep(500);
                return;
            }

            bool connected = false;

            try
            {
                if (!Native.ConnectNamedPipe(handle, IntPtr.Zero) && Marshal.GetLastWin32Error() != ErrorPipeConnected)
                {
                    Logs.Write("ConnectNamedPipe 失败: " + Marshal.GetLastWin32Error());
                    return;
                }

                connected = true;
                Logs.Write("修改器已连接");
                // 刚建立连接时统一关闭所有功能，确保与修改器初始开关状态一致。
                SafeStopAll();
                Receive(handle);
            }
            finally
            {
                if (connected)
                {
                    Logs.Write("修改器已断开");
                }

                // 管道断开后立刻关闭所有功能，保证游戏恢复原状且下一次连接看到干净状态。
                SafeStopAll();
                Native.DisconnectNamedPipe(handle);
                Native.CloseHandle(handle);
            }
        }

        private static void Receive(IntPtr handle)
        {
            byte[] buffer = new byte[BufferSize];
            List<byte> pending = new List<byte>();

            while (true)
            {
                if (!Native.ReadFile(handle, buffer, (uint)buffer.Length, out uint read, IntPtr.Zero) || read == 0)
                {
                    return;
                }

                for (uint i = 0; i < read; i++)
                {
                    if (buffer[i] == (byte)'\n')
                    {
                        string command = Encoding.UTF8.GetString(pending.ToArray()).Trim();
                        pending.Clear();
                        Execute(command);
                    }
                    else if (buffer[i] != (byte)'\r')
                    {
                        pending.Add(buffer[i]);
                    }
                }
            }
        }

        private static void SafeStopAll()
        {
            try
            {
                StopAll();
            }
            catch (Exception error)
            {
                Logs.Write("StopAll 失败", error);
            }
        }

        private static void StopAll()
        {
            foreach (Type type in FeatureTypes())
            {
                MethodInfo stop = type.GetMethod("Stop", StaticPublic);
                if (stop == null)
                {
                    continue;
                }

                try
                {
                    stop.Invoke(null, null);
                }
                catch (Exception error)
                {
                    Logs.Write(type.Name + ".Stop 失败", error);
                }
            }
        }

        private static void Execute(string command)
        {
            if (command.Length == 0)
            {
                return;
            }

            Logs.Write("收到命令: " + command);

            int dot = command.IndexOf('.');
            if (dot <= 0 || dot == command.Length - 1)
            {
                Logs.Write("命令格式应为 功能名.方法名: " + command);
                return;
            }

            string featureName = command.Substring(0, dot);
            string methodName = command.Substring(dot + 1);

            Type feature = FindFeature(featureName);
            if (feature == null)
            {
                Logs.Write("找不到功能: " + featureName);
                return;
            }

            MethodInfo method = feature.GetMethod(methodName, StaticPublic);
            if (method == null)
            {
                Logs.Write("功能 " + featureName + " 没有静态方法: " + methodName);
                return;
            }

            try
            {
                method.Invoke(null, null);
            }
            catch (TargetInvocationException error)
            {
                Logs.Write(command + " 失败", error.InnerException);
            }
        }

        private static Type FindFeature(string name)
        {
            foreach (Type type in FeatureTypes())
            {
                if (type.Name == name)
                {
                    return type;
                }
            }

            return null;
        }

        private static IEnumerable<Type> FeatureTypes()
        {
            foreach (Type type in Assembly.GetExecutingAssembly().GetTypes())
            {
                // 只认静态功能类，排除编译器生成的状态机/闭包类型。
                if (type.Namespace == FeaturesNamespace && type.IsAbstract && type.IsSealed)
                {
                    yield return type;
                }
            }
        }

        private static class Native
        {
            [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            internal static extern IntPtr CreateNamedPipe(string name, uint openMode, uint pipeMode, uint maxInstances, uint outSize, uint inSize, uint timeout, IntPtr security);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ConnectNamedPipe(IntPtr handle, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool DisconnectNamedPipe(IntPtr handle);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ReadFile(IntPtr handle, byte[] buffer, uint toRead, out uint read, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CloseHandle(IntPtr handle);
        }
    }
}

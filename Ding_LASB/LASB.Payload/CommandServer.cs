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
        private const uint FileFlagOverlapped = 0x40000000;
        private const uint PipeTypeByte = 0x00000000;
        private const uint PipeReadmodeByte = 0x00000000;
        private const uint PipeWait = 0x00000000;
        private const int ErrorPipeConnected = 535;
        private const int ErrorIoPending = 997;
        private const uint WaitObject0 = 0x00000000;
        private const uint WaitInfinite = 0xFFFFFFFF;
        private const int BufferSize = 4096;

        private static readonly string PipeName = "lasb_" + Process.GetCurrentProcess().Id;
        private static readonly IntPtr StopEvent = Native.CreateEvent(IntPtr.Zero, true, false, null);

        private static Thread _serverThread;
        private static int _stopping;

        public static void Start()
        {
            Thread server = new Thread(Run)
            {
                IsBackground = true,
                Name = "LASB.CommandServer"
            };
            _serverThread = server;
            server.Start();
        }

        public static void Shutdown()
        {
            if (Interlocked.Exchange(ref _stopping, 1) != 0)
            {
                return;
            }

            if (StopEvent != IntPtr.Zero)
            {
                Native.SetEvent(StopEvent);
            }

            Thread server = _serverThread;
            if (server != null && Thread.CurrentThread != server)
            {
                server.Join(500);
            }
        }

        private static bool IsStopping => Volatile.Read(ref _stopping) != 0;

        private static void Run()
        {
            Logs.Write("负载已启动");
            SafeStopAll();

            while (!IsStopping)
            {
                try
                {
                    Serve();
                }
                catch (Exception error)
                {
                    Logs.Write("命令服务异常", error);
                    WaitOrStop(500);
                }
            }

            Logs.Write("负载已停止");
        }

        private static void Serve()
        {
            IntPtr handle = Native.CreateNamedPipe(
                @"\\.\pipe\" + PipeName,
                PipeAccessDuplex | FileFlagOverlapped,
                PipeTypeByte | PipeReadmodeByte | PipeWait,
                1,
                BufferSize,
                BufferSize,
                0,
                IntPtr.Zero);

            if (handle == new IntPtr(-1))
            {
                Logs.Write("CreateNamedPipe 失败: " + Marshal.GetLastWin32Error());
                WaitOrStop(500);
                return;
            }

            IntPtr ioEvent = Native.CreateEvent(IntPtr.Zero, true, false, null);
            if (ioEvent == IntPtr.Zero)
            {
                Logs.Write("CreateEvent 失败: " + Marshal.GetLastWin32Error());
                Native.CloseHandle(handle);
                WaitOrStop(500);
                return;
            }

            IntPtr overlappedPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.Overlapped)));
            bool connected = false;

            try
            {
                if (!Connect(handle, overlappedPtr, ioEvent))
                {
                    return;
                }

                connected = true;
                Logs.Write("修改器已连接");
                // 刚建立连接时统一关闭所有功能，确保与修改器初始开关状态一致。
                SafeStopAll();
                Receive(handle, overlappedPtr, ioEvent);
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
                Marshal.FreeHGlobal(overlappedPtr);
                Native.CloseHandle(ioEvent);
            }
        }

        private static bool Connect(IntPtr handle, IntPtr overlappedPtr, IntPtr ioEvent)
        {
            ResetOverlapped(overlappedPtr, ioEvent);

            if (Native.ConnectNamedPipe(handle, overlappedPtr))
            {
                return true;
            }

            int error = Marshal.GetLastWin32Error();
            if (error == ErrorPipeConnected)
            {
                return true;
            }

            if (error != ErrorIoPending)
            {
                Logs.Write("ConnectNamedPipe 失败: " + error);
                return false;
            }

            if (!WaitOverlapped(handle, overlappedPtr, ioEvent, out _))
            {
                return false;
            }

            return true;
        }

        private static void Receive(IntPtr handle, IntPtr overlappedPtr, IntPtr ioEvent)
        {
            IntPtr readBuffer = Marshal.AllocHGlobal(BufferSize);
            byte[] managed = new byte[BufferSize];
            List<byte> pending = new List<byte>();

            try
            {
                while (!IsStopping)
                {
                    if (!ReadChunk(handle, readBuffer, overlappedPtr, ioEvent, out uint read) || read == 0)
                    {
                        return;
                    }

                    Marshal.Copy(readBuffer, managed, 0, (int)read);
                    for (uint i = 0; i < read; i++)
                    {
                        if (managed[i] == (byte)'\n')
                        {
                            string command = Encoding.UTF8.GetString(pending.ToArray()).Trim();
                            pending.Clear();
                            Execute(command);
                        }
                        else if (managed[i] != (byte)'\r')
                        {
                            pending.Add(managed[i]);
                        }
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(readBuffer);
            }
        }

        private static bool ReadChunk(IntPtr handle, IntPtr readBuffer, IntPtr overlappedPtr, IntPtr ioEvent, out uint read)
        {
            ResetOverlapped(overlappedPtr, ioEvent);

            if (Native.ReadFile(handle, readBuffer, BufferSize, out read, overlappedPtr))
            {
                return true;
            }

            int error = Marshal.GetLastWin32Error();
            if (error != ErrorIoPending)
            {
                read = 0;
                return false;
            }

            return WaitOverlapped(handle, overlappedPtr, ioEvent, out read);
        }

        private static bool WaitOverlapped(IntPtr handle, IntPtr overlappedPtr, IntPtr ioEvent, out uint transferred)
        {
            IntPtr[] events = { StopEvent, ioEvent };
            uint wait = Native.WaitForMultipleObjects(2, events, false, WaitInfinite);

            if (wait == WaitObject0 + 1)
            {
                return Native.GetOverlappedResult(handle, overlappedPtr, out transferred, false);
            }

            // 收到退出信号或等待异常时取消挂起的异步 I/O，并等内核释放缓冲区与 OVERLAPPED。
            Native.CancelIoEx(handle, overlappedPtr);
            Native.GetOverlappedResult(handle, overlappedPtr, out _, true);
            transferred = 0;
            return false;
        }

        private static void ResetOverlapped(IntPtr overlappedPtr, IntPtr ioEvent)
        {
            Native.ResetEvent(ioEvent);
            Native.Overlapped overlapped = new Native.Overlapped { EventHandle = ioEvent };
            Marshal.StructureToPtr(overlapped, overlappedPtr, false);
        }

        private static void WaitOrStop(uint milliseconds)
        {
            if (StopEvent != IntPtr.Zero)
            {
                Native.WaitForSingleObject(StopEvent, milliseconds);
            }
            else
            {
                Thread.Sleep((int)milliseconds);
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
            [StructLayout(LayoutKind.Sequential)]
            internal struct Overlapped
            {
                public IntPtr Internal;
                public IntPtr InternalHigh;
                public uint Offset;
                public uint OffsetHigh;
                public IntPtr EventHandle;
            }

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
            internal static extern bool ReadFile(IntPtr handle, IntPtr buffer, uint toRead, out uint read, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetOverlappedResult(IntPtr handle, IntPtr overlapped, out uint transferred, [MarshalAs(UnmanagedType.Bool)] bool wait);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CancelIoEx(IntPtr handle, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            internal static extern IntPtr CreateEvent(IntPtr attributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset, [MarshalAs(UnmanagedType.Bool)] bool initialState, string name);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetEvent(IntPtr handle);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ResetEvent(IntPtr handle);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, [MarshalAs(UnmanagedType.Bool)] bool waitAll, uint milliseconds);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CloseHandle(IntPtr handle);
        }
    }
}

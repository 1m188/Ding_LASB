using System;
using System.Runtime.InteropServices;
using System.Text;

namespace LASB.Trainer
{
    internal enum PipeConnectResult
    {
        Connected,
        NotFound,
        Busy,
        AccessDenied,
        Error
    }

    internal static class PipeClient
    {
        private const uint GenericRead = 0x80000000;
        private const uint GenericWrite = 0x40000000;
        private const uint OpenExisting = 3;
        private const int ErrorFileNotFound = 2;
        private const int ErrorAccessDenied = 5;
        private const int ErrorPipeBusy = 231;

        private static readonly byte[] PeekBuffer = new byte[1];
        private static IntPtr _pipe = new(-1);

        public static bool IsConnected => _pipe != new IntPtr(-1);

        public static int LastError { get; private set; }

        public static PipeConnectResult TryConnect(int processId)
        {
            if (IsConnected)
            {
                return PipeConnectResult.Connected;
            }

            string path = @"\\.\pipe\lasb_" + processId;
            IntPtr handle = Native.CreateFile(
                path,
                GenericRead | GenericWrite,
                0,
                IntPtr.Zero,
                OpenExisting,
                0,
                IntPtr.Zero);

            if (handle != new IntPtr(-1))
            {
                _pipe = handle;
                LastError = 0;
                return PipeConnectResult.Connected;
            }

            LastError = Marshal.GetLastWin32Error();
            return LastError switch
            {
                ErrorFileNotFound => PipeConnectResult.NotFound,
                ErrorPipeBusy => PipeConnectResult.Busy,
                ErrorAccessDenied => PipeConnectResult.AccessDenied,
                _ => PipeConnectResult.Error,
            };
        }

        public static void Send(string command)
        {
            if (!IsConnected)
            {
                throw new InvalidOperationException("管道未连接。");
            }

            byte[] bytes = Encoding.UTF8.GetBytes(command + "\n");
            int offset = 0;

            while (offset < bytes.Length)
            {
                byte[] slice = new byte[bytes.Length - offset];
                Buffer.BlockCopy(bytes, offset, slice, 0, slice.Length);

                if (!Native.WriteFile(_pipe, slice, (uint)slice.Length, out uint written, IntPtr.Zero))
                {
                    int error = Marshal.GetLastWin32Error();
                    Dispose();
                    throw new InvalidOperationException("写入命令失败: " + error);
                }

                offset += (int)written;
            }
        }

        /// <summary>Peek 不消费数据，只用来发现负载端是否已经关闭管道。</summary>
        public static bool CheckAlive()
        {
            if (!IsConnected)
            {
                return false;
            }

            if (Native.PeekNamedPipe(_pipe, PeekBuffer, 1, out _, out _, out _))
            {
                return true;
            }

            Dispose();
            return false;
        }

        public static void Dispose()
        {
            if (IsConnected)
            {
                Native.CloseHandle(_pipe);
                _pipe = new IntPtr(-1);
            }
        }

        private static class Native
        {
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool WriteFile(IntPtr handle, byte[] data, uint length, out uint written, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool PeekNamedPipe(IntPtr handle, byte[] buffer, uint bufferSize, out uint bytesRead, out uint bytesAvailable, out uint bytesLeftThisMessage);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CloseHandle(IntPtr handle);
        }
    }
}

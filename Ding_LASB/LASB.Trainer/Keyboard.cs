using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace LASB.Trainer
{
    /// <summary>
    /// 全局热键。控制台失去焦点后仍然有效，类似风灵月影的小键盘热键。
    /// </summary>
    internal static class Keyboard
    {
        private const int WmHotkey = 0x0312;
        private const uint PmRemove = 0x0001;

        public const uint ModAlt = 0x0001;
        public const uint ModControl = 0x0002;
        public const uint ModNoRepeat = 0x4000;

        private static readonly List<int> Registered = [];
        private static readonly List<int> Pressed = [];

        public static int NumpadKey(int digit)
        {
            return 0x60 + digit;
        }

        public static bool Register(int id, int virtualKey, uint modifiers, out int error)
        {
            if (Native.RegisterHotKey(IntPtr.Zero, id, modifiers, (uint)virtualKey))
            {
                Registered.Add(id);
                error = 0;
                return true;
            }

            error = Marshal.GetLastWin32Error();
            return false;
        }

        public static void UnregisterAll()
        {
            foreach (int id in Registered)
            {
                Native.UnregisterHotKey(IntPtr.Zero, id);
            }

            Registered.Clear();
        }

        public static void Poll()
        {
            while (Native.PeekMessage(out Native.Message message, IntPtr.Zero, WmHotkey, WmHotkey, PmRemove))
            {
                if (message.Code == WmHotkey)
                {
                    Pressed.Add((int)message.WParam.ToUInt32());
                }
            }
        }

        public static List<int> TakePressed()
        {
            List<int> result = [.. Pressed];
            Pressed.Clear();
            return result;
        }

        private static class Native
        {
            [StructLayout(LayoutKind.Sequential)]
            internal struct Message
            {
                public IntPtr Window;
                public uint Code;
                public UIntPtr WParam;
                public IntPtr LParam;
                public uint Time;
                public int X;
                public int Y;
            }

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool UnregisterHotKey(IntPtr window, int id);

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool PeekMessage(out Message message, IntPtr window, uint filterMin, uint filterMax, uint remove);
        }
    }
}

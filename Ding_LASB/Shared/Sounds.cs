using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Ding_LASB.Shared
{
    /// <summary>
    /// 功能开关音效。音频内嵌在修改器中，通过 winmm 异步播放。
    /// 仅编入修改器（Trainer）项目，负载（Payload）不使用音效。
    /// </summary>
    public static class Sounds
    {
        private const uint SndAsync = 0x0001;
        private const uint SndNoDefault = 0x0002;
        private const uint SndMemory = 0x0004;

        private static readonly object Sync = new object();
        private static GCHandle _on;
        private static GCHandle _off;

        public static void Play(bool enabled)
        {
            try
            {
                lock (Sync)
                {
                    if (enabled)
                    {
                        Play(ref _on, "on.wav");
                    }
                    else
                    {
                        Play(ref _off, "off.wav");
                    }
                }
            }
            catch (Exception error)
            {
                Logs.Write("播放音效失败", error);
            }
        }

        private static void Play(ref GCHandle handle, string resource)
        {
            if (!handle.IsAllocated)
            {
                handle = GCHandle.Alloc(Load(resource), GCHandleType.Pinned);
            }

            Native.PlaySound(handle.AddrOfPinnedObject(), IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
        }

        private static byte[] Load(string resource)
        {
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException("缺少内嵌音频: " + resource);

            byte[] data = new byte[(int)stream.Length];
            int offset = 0;

            while (offset < data.Length)
            {
                int read = stream.Read(data, offset, data.Length - offset);
                if (read == 0)
                {
                    throw new EndOfStreamException("读取内嵌音频失败: " + resource);
                }

                offset += read;
            }

            return data;
        }

        private static class Native
        {
            [DllImport("winmm.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool PlaySound(IntPtr data, IntPtr module, uint flags);
        }
    }
}

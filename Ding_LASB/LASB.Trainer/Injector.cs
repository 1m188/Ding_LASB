using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LASB.Trainer
{
    internal static class Injector
    {
        private const uint MemCommitReserve = 0x3000;
        private const uint PageExecuteReadWrite = 0x40;
        private const uint MemRelease = 0x8000;
        private const uint ProcessAllAccess = 0x1F0FFF;

        private const string PayloadNamespace = "LASB.Payload";
        private const string PayloadClass = "Loader";
        private const string PayloadMethod = "Initialize";

        private sealed class Fixup
        {
            public int Offset;
            public int Size;
            public string Symbol;
        }

        public static void Inject(Process game, byte[] assembly, string assemblyName, Action<string> progress)
        {
            MonoModule mono = WaitForMono(game, progress);
            long monoBase = mono.BaseAddress;
            Dictionary<string, int> exports = ReadExports(mono.FileName);

            List<byte> code = new List<byte>();
            List<Fixup> fixups = new List<Fixup>();
            EmitStub(code, fixups);

            int assemblyOffset = Align(code.Count, 16);
            byte[] strings = Encoding.UTF8.GetBytes(
                PayloadNamespace + "\0" + PayloadClass + "\0" + PayloadMethod + "\0" + assemblyName + "\0");
            int stringOffset = assemblyOffset + assembly.Length;
            int statusOffset = Align(stringOffset + strings.Length, 8);
            int total = statusOffset + 8;

            IntPtr handle = Native.OpenProcess(ProcessAllAccess, false, game.Id);
            if (handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("OpenProcess 失败: " + Marshal.GetLastWin32Error());
            }

            IntPtr remote = IntPtr.Zero;
            try
            {
                remote = Native.VirtualAllocEx(handle, IntPtr.Zero, (UIntPtr)total, MemCommitReserve, PageExecuteReadWrite);
                if (remote == IntPtr.Zero)
                {
                    throw new InvalidOperationException("VirtualAllocEx 失败: " + Marshal.GetLastWin32Error());
                }

                long remoteBase = remote.ToInt64();
                Dictionary<string, long> symbols = new Dictionary<string, long>
                {
                    { "data", remoteBase + assemblyOffset },
                    { "length", assembly.Length },
                    { "status", remoteBase + statusOffset },
                    { "namespace", remoteBase + stringOffset },
                    { "className", remoteBase + stringOffset + PayloadNamespace.Length + 1 },
                    { "methodName", remoteBase + stringOffset + PayloadNamespace.Length + 1 + PayloadClass.Length + 1 },
                    { "assemblyName", remoteBase + stringOffset + PayloadNamespace.Length + 1 + PayloadClass.Length + 1 + PayloadMethod.Length + 1 },
                };

                byte[] block = new byte[total];
                code.CopyTo(block, 0);
                Buffer.BlockCopy(assembly, 0, block, assemblyOffset, assembly.Length);
                Buffer.BlockCopy(strings, 0, block, stringOffset, strings.Length);

                foreach (Fixup fixup in fixups)
                {
                    long value = fixup.Symbol != null && exports.ContainsKey(fixup.Symbol) && !symbols.ContainsKey(fixup.Symbol)
                        ? monoBase + exports[fixup.Symbol]
                        : symbols[fixup.Symbol];

                    if (fixup.Size == 8)
                    {
                        BitConverter.GetBytes(value).CopyTo(block, fixup.Offset);
                    }
                    else
                    {
                        BitConverter.GetBytes((int)value).CopyTo(block, fixup.Offset);
                    }
                }

                if (!Native.WriteProcessMemory(handle, remote, block, (UIntPtr)block.Length, out _))
                {
                    throw new InvalidOperationException("WriteProcessMemory 失败: " + Marshal.GetLastWin32Error());
                }

                IntPtr thread = Native.CreateRemoteThread(handle, IntPtr.Zero, UIntPtr.Zero, remote, IntPtr.Zero, 0, out _);
                if (thread == IntPtr.Zero)
                {
                    throw new InvalidOperationException("CreateRemoteThread 失败: " + Marshal.GetLastWin32Error());
                }

                try
                {
                    Native.WaitForSingleObject(thread, 30000);
                }
                finally
                {
                    Native.CloseHandle(thread);
                }

                byte[] status = new byte[4];
                if (Native.ReadProcessMemory(handle, new IntPtr(remoteBase + statusOffset), status, (UIntPtr)status.Length, out _))
                {
                    int monoStatus = BitConverter.ToInt32(status, 0);
                    if (monoStatus != 0)
                    {
                        throw new InvalidOperationException("负载加载失败，mono 状态: " + monoStatus);
                    }
                }
            }
            finally
            {
                if (remote != IntPtr.Zero)
                {
                    Native.VirtualFreeEx(handle, remote, UIntPtr.Zero, MemRelease);
                }

                Native.CloseHandle(handle);
            }
        }

        private static void EmitStub(List<byte> code, List<Fixup> fixups)
        {
            // 保存非易失寄存器并保持 16 字节栈对齐，预留 32 字节 Win64 shadow space。
            Emit(code, 0x53, 0x41, 0x54, 0x41, 0x55, 0x48, 0x83, 0xEC, 0x20);
            CallExport(code, fixups, "mono_get_root_domain");
            Emit(code, 0x48, 0x89, 0xC3);
            Emit(code, 0x48, 0x89, 0xD9);
            CallExport(code, fixups, "mono_thread_attach");
            Emit(code, 0x49, 0x89, 0xC5);

            MovImm64(code, fixups, "data");
            Emit(code, 0x48, 0x89, 0xC1);
            Emit(code, 0xBA);
            AddFixup(code, fixups, 4, "length");
            Emit(code, 0x41, 0xB8, 0x01, 0x00, 0x00, 0x00);
            MovImm64(code, fixups, "status");
            Emit(code, 0x49, 0x89, 0xC1);
            CallExport(code, fixups, "mono_image_open_from_data");
            Emit(code, 0x49, 0x89, 0xC4);

            Emit(code, 0x4C, 0x89, 0xE1);
            MovImm64(code, fixups, "assemblyName");
            Emit(code, 0x48, 0x89, 0xC2);
            MovImm64(code, fixups, "status");
            Emit(code, 0x49, 0x89, 0xC0);
            Emit(code, 0x45, 0x31, 0xC9);
            CallExport(code, fixups, "mono_assembly_load_from_full");
            Emit(code, 0x48, 0x89, 0xC1);
            CallExport(code, fixups, "mono_assembly_get_image");

            Emit(code, 0x48, 0x89, 0xC1);
            MovImm64(code, fixups, "namespace");
            Emit(code, 0x48, 0x89, 0xC2);
            MovImm64(code, fixups, "className");
            Emit(code, 0x49, 0x89, 0xC0);
            CallExport(code, fixups, "mono_class_from_name");

            Emit(code, 0x48, 0x89, 0xC1);
            MovImm64(code, fixups, "methodName");
            Emit(code, 0x48, 0x89, 0xC2);
            Emit(code, 0x45, 0x31, 0xC0);
            CallExport(code, fixups, "mono_class_get_method_from_name");

            Emit(code, 0x48, 0x89, 0xC1);
            Emit(code, 0x31, 0xD2);
            Emit(code, 0x45, 0x31, 0xC0);
            Emit(code, 0x45, 0x31, 0xC9);
            CallExport(code, fixups, "mono_runtime_invoke");

            // 退出远程线程前从 Mono 运行时解绑，避免退出清理或 GC 阶段挂起。
            Emit(code, 0x4C, 0x89, 0xE9);
            CallExport(code, fixups, "mono_thread_detach");

            Emit(code, 0x31, 0xC0, 0x48, 0x83, 0xC4, 0x20, 0x41, 0x5D, 0x41, 0x5C, 0x5B, 0xC3);
        }

        private static void Emit(List<byte> code, params byte[] bytes)
        {
            code.AddRange(bytes);
        }

        private static void MovImm64(List<byte> code, List<Fixup> fixups, string symbol)
        {
            Emit(code, 0x48, 0xB8);
            AddFixup(code, fixups, 8, symbol);
        }

        private static void CallExport(List<byte> code, List<Fixup> fixups, string symbol)
        {
            MovImm64(code, fixups, symbol);
            Emit(code, 0xFF, 0xD0);
        }

        private static void AddFixup(List<byte> code, List<Fixup> fixups, int size, string symbol)
        {
            fixups.Add(new Fixup { Offset = code.Count, Size = size, Symbol = symbol });
            for (int i = 0; i < size; i++)
            {
                code.Add(0);
            }
        }

        private static int Align(int value, int alignment)
        {
            return (value + alignment - 1) / alignment * alignment;
        }

        private static MonoModule WaitForMono(Process game, Action<string> progress)
        {
            Stopwatch watch = Stopwatch.StartNew();
            long reported = 0;

            progress?.Invoke("等待游戏加载 mono……");

            while (watch.ElapsedMilliseconds < 180000)
            {
                if (game.HasExited)
                {
                    throw new InvalidOperationException("游戏已退出。");
                }

                MonoModule module = FindMono(game.Id);
                if (module != null)
                {
                    progress?.Invoke("mono 已加载，正在注入负载……");
                    return module;
                }

                if (watch.ElapsedMilliseconds - reported >= 10000)
                {
                    reported = watch.ElapsedMilliseconds;
                    progress?.Invoke("仍在等待 mono…… " + (reported / 1000) + " 秒");
                }

                Thread.Sleep(200);
            }

            throw new TimeoutException("等待游戏加载 mono 超时。");
        }

        private static MonoModule FindMono(int processId)
        {
            IntPtr snapshot = Native.CreateToolhelp32Snapshot(Native.SnapModule | Native.SnapModule32, (uint)processId);
            if (snapshot == new IntPtr(-1))
            {
                return null;
            }

            try
            {
                Native.ModuleEntry entry = new Native.ModuleEntry();
                entry.Size = (uint)Marshal.SizeOf<Native.ModuleEntry>();

                if (!Native.Module32First(snapshot, ref entry))
                {
                    return null;
                }

                do
                {
                    if (entry.Name.StartsWith("mono", StringComparison.OrdinalIgnoreCase))
                    {
                        return new MonoModule { BaseAddress = entry.BaseAddress.ToInt64(), FileName = entry.Path };
                    }

                    entry.Size = (uint)Marshal.SizeOf<Native.ModuleEntry>();
                }
                while (Native.Module32Next(snapshot, ref entry));
            }
            finally
            {
                Native.CloseHandle(snapshot);
            }

            return null;
        }

        private static Dictionary<string, int> ReadExports(string modulePath)
        {
            byte[] file = File.ReadAllBytes(modulePath);
            int peOffset = ReadInt32(file, 0x3C);
            if (peOffset <= 0 || ReadInt32(file, peOffset) != 0x00004550)
            {
                throw new InvalidOperationException("无法解析 PE: " + modulePath);
            }

            int coff = peOffset + 4;
            int sectionCount = ReadUInt16(file, coff + 2);
            int optionalSize = ReadUInt16(file, coff + 16);
            int optional = coff + 20;
            bool pe32Plus = ReadUInt16(file, optional) == 0x20B;
            int directoryOffset = pe32Plus ? optional + 112 : optional + 96;
            int exportRva = ReadInt32(file, directoryOffset);
            if (exportRva == 0)
            {
                throw new InvalidOperationException("模块没有导出表: " + modulePath);
            }

            int sections = optional + optionalSize;
            int exportOffset = RvaToOffset(file, sections, sectionCount, exportRva);
            int nameCount = ReadInt32(file, exportOffset + 24);
            int functionsOffset = RvaToOffset(file, sections, sectionCount, ReadInt32(file, exportOffset + 28));
            int namesOffset = RvaToOffset(file, sections, sectionCount, ReadInt32(file, exportOffset + 32));
            int ordinalsOffset = RvaToOffset(file, sections, sectionCount, ReadInt32(file, exportOffset + 36));

            Dictionary<string, int> exports = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < nameCount; i++)
            {
                int nameOffset = RvaToOffset(file, sections, sectionCount, ReadInt32(file, namesOffset + i * 4));
                int ordinal = ReadUInt16(file, ordinalsOffset + i * 2);
                exports[ReadAscii(file, nameOffset)] = ReadInt32(file, functionsOffset + ordinal * 4);
            }

            return exports;
        }

        private static int RvaToOffset(byte[] file, int sections, int sectionCount, int rva)
        {
            for (int i = 0; i < sectionCount; i++)
            {
                int section = sections + i * 40;
                int virtualSize = ReadInt32(file, section + 8);
                int virtualAddress = ReadInt32(file, section + 12);
                int rawSize = ReadInt32(file, section + 16);
                int rawPointer = ReadInt32(file, section + 20);
                int size = Math.Max(virtualSize, rawSize);
                if (rva >= virtualAddress && rva < virtualAddress + size)
                {
                    return rawPointer + rva - virtualAddress;
                }
            }

            throw new InvalidOperationException("RVA 不在任何节内: 0x" + rva.ToString("X"));
        }

        private static string ReadAscii(byte[] file, int offset)
        {
            int end = offset;
            while (end < file.Length && file[end] != 0)
            {
                end++;
            }

            return Encoding.ASCII.GetString(file, offset, end - offset);
        }

        private static int ReadInt32(byte[] file, int offset)
        {
            return BitConverter.ToInt32(file, offset);
        }

        private static int ReadUInt16(byte[] file, int offset)
        {
            return BitConverter.ToUInt16(file, offset);
        }

        private sealed class MonoModule
        {
            public long BaseAddress;
            public string FileName;
        }

        private static class Native
        {
            internal const uint SnapModule = 0x00000008;
            internal const uint SnapModule32 = 0x00000010;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            internal struct ModuleEntry
            {
                public uint Size;
                public uint ModuleId;
                public uint ProcessId;
                public uint GlobalUsage;
                public uint ProcessUsage;
                public IntPtr BaseAddress;
                public uint BaseSize;
                public IntPtr ModuleHandle;

                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
                public string Name;

                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
                public string Path;
            }

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern bool Module32First(IntPtr snapshot, ref ModuleEntry entry);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern bool Module32Next(IntPtr snapshot, ref ModuleEntry entry);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint type, uint protect);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint type);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr written);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr read);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr attributes, UIntPtr stackSize, IntPtr start, IntPtr parameter, uint flags, out uint threadId);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern bool CloseHandle(IntPtr handle);
        }
    }
}

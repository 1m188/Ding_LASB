using System;
using System.ComponentModel;
using System.Diagnostics;

namespace LASB.Trainer
{
    internal static class GameProcess
    {
        private const string ProcessName = "LASB";

        private static Process _process;
        private static long _nextScan;

        public static Process Current => _process;

        public static int Id => _process == null ? 0 : _process.Id;

        public static bool Refresh()
        {
            if (_process != null)
            {
                try
                {
                    // 僵尸进程（已终止但句柄未释放）的 HasExited 可能误报"运行中"，
                    // 补充线程数检查：进程死亡后线程表必然清空，这是确定性的存活特征。
                    if (!_process.HasExited && _process.Threads.Count > 0)
                    {
                        return true;
                    }
                }
                catch (InvalidOperationException)
                {
                }
                catch (Win32Exception)
                {
                }

                Detach();
            }

            long now = Environment.TickCount64;
            if (now < _nextScan)
            {
                return false;
            }

            _nextScan = now + 1000;

            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(ProcessName);
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            Process alive = null;
            foreach (Process process in processes)
            {
                try
                {
                    if (!process.HasExited && process.Threads.Count > 0)
                    {
                        alive = process;
                        break;
                    }
                }
                catch (InvalidOperationException)
                {
                }
                catch (Win32Exception)
                {
                }
            }

            for (int i = 0; i < processes.Length; i++)
            {
                Process process = processes[i];
                if (!ReferenceEquals(process, alive))
                {
                    process.Dispose();
                }
            }

            _process = alive;
            return alive != null;
        }

        public static void Detach()
        {
            _process?.Dispose();
            _process = null;
            _nextScan = 0;
        }
    }
}

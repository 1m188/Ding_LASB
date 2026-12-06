using System;
using System.IO;
using System.Text;

namespace Ding_LASB.Shared
{
    /// <summary>
    /// 调试日志功能，所有记录追加到同一个文件，由本类负责时间、来源和文件写入。
    /// 同一份代码编译进 net472 负载与 net10 修改器，保持 C# 7.3 兼容语法。
    /// </summary>
    public static class Logs
    {
        private static readonly object Sync = new object();
        private static readonly string FilePath = Path.Combine(Path.GetTempPath(), "lasb_trainer.log");
        private static readonly string Source = typeof(Logs).Assembly.GetName().Name;
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        public static void Write(string message)
        {
            Write(message, null);
        }

        public static void Write(string message, Exception error)
        {
            string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                          " [" + Source + "] " + message;

            if (error != null)
            {
                text += Environment.NewLine + error;
            }

            text += Environment.NewLine;
            byte[] data = Utf8.GetBytes(text);

            lock (Sync)
            {
                try
                {
                    using (FileStream stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    {
                        stream.Write(data, 0, data.Length);
                    }
                }
                catch (Exception)
                {
                }
            }
        }
    }
}

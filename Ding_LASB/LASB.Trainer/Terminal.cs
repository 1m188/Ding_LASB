using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LASB.Trainer
{
    internal static class Terminal
    {
        private static int _lastWidth;
        private static int _lastHeight;
        private static int _lastLineCount;

        public static int Width => Console.WindowWidth;

        public static int Height => Console.WindowHeight;

        public static bool SizeChanged => Width != _lastWidth || Height != _lastHeight;

        public static void Initialize()
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.Title = "Land Above Sea Below 修改器";
            Console.CursorVisible = false;
            Console.Clear();
        }

        public static void Shutdown()
        {
            Console.ResetColor();
            Console.CursorVisible = true;
            Console.WriteLine();
        }

        /// <summary>
        /// 覆盖绘制整个界面。每行补齐到窗口宽度，上一帧多出来的行用空格擦掉。
        /// 不调用 Console.Clear()，避免整屏闪烁。
        /// </summary>
        public static void Draw(IReadOnlyList<UiLine> lines)
        {
            int width = Width;
            int height = Height;
            if (width < 20 || height < 5)
            {
                return;
            }

            if (width != _lastWidth || height != _lastHeight)
            {
                Console.Clear();
                _lastWidth = width;
                _lastHeight = height;
                _lastLineCount = 0;
            }

            int usableWidth = width - 1;
            int maxLines = height - 1;
            int count = Math.Min(lines.Count, maxLines);

            try
            {
                for (int i = 0; i < count; i++)
                {
                    Console.SetCursorPosition(0, i);
                    Console.ForegroundColor = lines[i].Color;
                    Console.Write(Pad(lines[i].Text, usableWidth));
                }

                Console.ResetColor();

                for (int i = count; i < _lastLineCount; i++)
                {
                    Console.SetCursorPosition(0, i);
                    Console.Write(new string(' ', usableWidth));
                }

                _lastLineCount = count;
                Console.SetCursorPosition(0, Math.Max(0, count - 1));
            }
            catch (ArgumentOutOfRangeException)
            {
                // 绘制过程中窗口被缩放，下一帧会重新布局。
            }
            catch (IOException)
            {
            }
        }

        /// <summary>
        /// 计算终端显示宽度。中文占两格，不能直接用 string.Length 对齐。
        /// </summary>
        public static int DisplayWidth(string text)
        {
            int width = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    width += 2;
                    i++;
                }
                else
                {
                    width += IsWide(text[i]) ? 2 : 1;
                }
            }

            return width;
        }

        public static string Pad(string text, int width)
        {
            text = Truncate(text, width);
            int padding = width - DisplayWidth(text);
            return padding > 0 ? text + new string(' ', padding) : text;
        }

        private static string Truncate(string text, int width)
        {
            int used = 0;
            int index = 0;

            while (index < text.Length)
            {
                int charWidth;
                int charLength;

                if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
                {
                    charWidth = 2;
                    charLength = 2;
                }
                else
                {
                    charWidth = IsWide(text[index]) ? 2 : 1;
                    charLength = 1;
                }

                if (used + charWidth > width)
                {
                    break;
                }

                used += charWidth;
                index += charLength;
            }

            return index == text.Length ? text : text.Substring(0, index);
        }

        private static bool IsWide(char value)
        {
            return value >= 0x1100 && (
                value <= 0x115F ||
                value == 0x2329 ||
                value == 0x232A ||
                (value >= 0x2E80 && value <= 0xA4CF && value != 0x303F) ||
                (value >= 0xAC00 && value <= 0xD7A3) ||
                (value >= 0xF900 && value <= 0xFAFF) ||
                (value >= 0xFE10 && value <= 0xFE19) ||
                (value >= 0xFE30 && value <= 0xFE6F) ||
                (value >= 0xFF00 && value <= 0xFF60) ||
                (value >= 0xFFE0 && value <= 0xFFE6));
        }
    }
}

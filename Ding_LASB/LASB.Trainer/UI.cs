using System;
using System.Collections.Generic;

namespace LASB.Trainer
{
    internal sealed class UiLine(string text, ConsoleColor color)
    {
        public string Text { get; } = text;

        public ConsoleColor Color { get; } = color;
    }

    internal sealed class TrainerState
    {
        public bool GameRunning;
        public string Status = "启动中...";
        public string HotkeyError = string.Empty;
        public IReadOnlyList<FeatureItem> Items = Array.Empty<FeatureItem>();
    }

    internal static class UI
    {
        public static void Render(TrainerState state)
        {
            int width = Math.Max(40, Terminal.Width - 1);
            string separator = new('─', width);

            List<UiLine> lines =
            [
                new UiLine("  Land Above Sea Below 修改器", ConsoleColor.Cyan),
                new UiLine(string.Empty, ConsoleColor.Gray),
                new UiLine("  游戏: " + (state.GameRunning ? "运行中" : "未运行"), ConsoleColor.Gray),
            ];

            if (state.HotkeyError.Length > 0)
            {
                lines.Add(new UiLine("  热键: " + state.HotkeyError, ConsoleColor.Red));
            }

            lines.Add(new UiLine(separator, ConsoleColor.DarkGray));

            foreach (FeatureItem item in state.Items)
            {
                string left = "  [" + item.HotkeyLabel + "] " + item.Name;
                string right = item.Enabled ? "[ 开启 ]" : "[ 关闭 ]";
                lines.Add(new UiLine(
                    Row(left, right, width),
                    item.Enabled ? ConsoleColor.Green : ConsoleColor.DarkGray));
            }

            Terminal.Draw(lines);
        }

        private static string Row(string left, string right, int width)
        {
            int gap = width - Terminal.DisplayWidth(left) - Terminal.DisplayWidth(right);
            if (gap < 1)
            {
                gap = 1;
            }

            return left + new string(' ', gap) + right;
        }
    }
}

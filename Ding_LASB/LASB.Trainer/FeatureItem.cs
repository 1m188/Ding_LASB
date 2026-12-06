using Ding_LASB.Shared;

namespace LASB.Trainer
{
    internal sealed class FeatureItem(string name, string feature, int hotkey, int virtualKey, uint modifiers, string hotkeyLabel)
    {
        public FeatureItem(string name, string feature, int hotkey)
            : this(name, feature, hotkey, Keyboard.NumpadKey(hotkey), Keyboard.ModNoRepeat, "Num" + hotkey)
        {
        }

        public string Name { get; } = name;

        /// <summary>负载里的静态功能类名，例如 SeaLevelLock。</summary>
        public string Feature { get; } = feature;

        /// <summary>热键 ID，只用于注册和查找。</summary>
        public int Hotkey { get; } = hotkey;

        /// <summary>Win32 虚拟键码。</summary>
        public int VirtualKey { get; } = virtualKey;

        /// <summary>RegisterHotKey 的修饰键，例如 Ctrl。</summary>
        public uint Modifiers { get; } = modifiers;

        /// <summary>界面显示的热键名，例如 Num1、Ctrl+Num1。</summary>
        public string HotkeyLabel { get; } = hotkeyLabel;

        public bool Enabled { get; private set; }

        public void Toggle()
        {
            PipeClient.Send(Feature + (Enabled ? ".Stop" : ".Start"));
            Enabled = !Enabled;
            Sounds.Play(Enabled);
        }

        public void Reset()
        {
            Enabled = false;
        }
    }
}

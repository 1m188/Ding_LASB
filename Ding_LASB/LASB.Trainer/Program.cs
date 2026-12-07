using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Ding_LASB.Shared;

namespace LASB.Trainer
{
    internal static class Program
    {
        private const string PayloadResource = "LASB.Payload.dll";
        private const long ConnectTimeout = 15000;
        private const long ReconnectTimeout = 15000;
        private const long PayloadProbeDelay = 1500;

        private static readonly List<FeatureItem> Items =
        [
            new("锁定海平面", "SeaLevelLock", 1),
            new("自动完成小目标", "MiniObjectiveAutoComplete", 2),
        ];

        private static readonly TrainerState State = new() { Items = Items };

        private static bool _quit;
        private static bool _dirty = true;
        private static int _processId;
        private static bool _payloadSeen;
        private static int _injectedPid;
        private static int _failedPid;
        private static long _pipeMissingSince;
        private static long _connectDeadline;
        private static long _reconnectDeadline;

        private static int Main()
        {
            Terminal.Initialize();
            Logs.Write("修改器启动");

            try
            {
                RegisterHotkeys();
                RegisterCancelHandler();
                SetStatus("等待游戏启动...");
                Loop();
            }
            finally
            {
                Logs.Write("修改器退出");
                Keyboard.UnregisterAll();
                PipeClient.Dispose();
                Terminal.Shutdown();
            }

            return 0;
        }

        private static void Loop()
        {
            while (!_quit)
            {
                if (Terminal.SizeChanged)
                {
                    _dirty = true;
                }

                if (!GameProcess.Refresh())
                {
                    if (_processId != 0)
                    {
                        OnGameLost();
                    }
                    else
                    {
                        SetStatus("等待游戏启动...");
                    }
                }
                else
                {
                    int processId = GameProcess.Id;
                    if (processId != _processId)
                    {
                        // 进程换了，旧管道即使还能 Peek 通也不能再用。
                        PipeClient.Dispose();
                        ResetItems();
                        _processId = processId;
                        ResetConnectionState();
                        Logs.Write("检测到游戏进程");
                        SetStatus("检测负载...");
                    }

                    State.GameRunning = true;

                    if (!PipeClient.IsConnected)
                    {
                        EnsureConnection(processId);
                    }
                    else if (!PipeClient.CheckAlive())
                    {
                        OnPipeLost();
                    }
                }

                Keyboard.Poll();
                HandleHotkeys(Keyboard.TakePressed());

                if (_dirty)
                {
                    UI.Render(State);
                    _dirty = false;
                }

                Thread.Sleep(50);
            }
        }

        private static void EnsureConnection(int processId)
        {
            PipeConnectResult result = PipeClient.TryConnect(processId);

            if (result == PipeConnectResult.Connected)
            {
                OnConnected();
                return;
            }

            if (result == PipeConnectResult.Busy)
            {
                _payloadSeen = true;
                _injectedPid = 0;
                _failedPid = 0;
                _connectDeadline = 0;
                _pipeMissingSince = 0;
                SetStatus("另一个修改器已连接");
                return;
            }

            if (result == PipeConnectResult.NotFound)
            {
                if (_failedPid == processId)
                {
                    return;
                }

                if (_injectedPid == processId)
                {
                    if (Environment.TickCount64 < _connectDeadline)
                    {
                        SetStatus("等待负载连接...");
                        return;
                    }

                    _failedPid = processId;
                    SetStatus("负载未响应，请重启游戏");
                    return;
                }

                if (_payloadSeen)
                {
                    if (_reconnectDeadline == 0)
                    {
                        _reconnectDeadline = Environment.TickCount64 + ReconnectTimeout;
                    }

                    if (Environment.TickCount64 < _reconnectDeadline)
                    {
                        SetStatus("等待负载重连...");
                        return;
                    }

                    _failedPid = processId;
                    SetStatus("负载未响应，请重启游戏");
                    return;
                }

                if (_pipeMissingSince == 0)
                {
                    _pipeMissingSince = Environment.TickCount64;
                }

                if (Environment.TickCount64 - _pipeMissingSince < PayloadProbeDelay)
                {
                    SetStatus("检测负载...");
                    return;
                }

                Inject(processId);
                return;
            }

            if (result == PipeConnectResult.AccessDenied)
            {
                _failedPid = processId;
                SetStatus("无法打开管道，请以管理员身份运行");
                return;
            }

            _failedPid = processId;
            SetStatus("管道错误: " + PipeClient.LastError);
        }

        private static void Inject(int processId)
        {
            _injectedPid = processId;
            _connectDeadline = Environment.TickCount64 + ConnectTimeout;
            _pipeMissingSince = 0;
            SetStatus("正在注入负载...");
            UI.Render(State);

            try
            {
                if (GameProcess.Current == null)
                {
                    throw new InvalidOperationException("游戏已退出。");
                }

                byte[] payload = LoadPayload();
                Injector.Inject(GameProcess.Current, payload, PayloadResource, message =>
                {
                    Logs.Write(message);
                    State.Status = message;
                    UI.Render(State);
                });

                Logs.Write("注入完成");
                SetStatus("等待负载连接...");
            }
            catch (Exception error)
            {
                _injectedPid = 0;
                _failedPid = processId;
                Logs.Write("注入失败", error);
                SetStatus("注入失败: " + error.Message);
            }
        }

        private static void OnConnected()
        {
            _payloadSeen = true;
            _injectedPid = 0;
            _failedPid = 0;
            _pipeMissingSince = 0;
            _connectDeadline = 0;
            _reconnectDeadline = 0;
            ResetItems();
            SetStatus("已连接，等待按键");
        }

        private static void OnPipeLost()
        {
            PipeClient.Dispose();
            ResetItems();
            _injectedPid = 0;
            _connectDeadline = 0;
            _pipeMissingSince = 0;
            _reconnectDeadline = Environment.TickCount64 + ReconnectTimeout;
            SetStatus("连接断开，等待重连...");
        }

        private static void OnGameLost()
        {
            PipeClient.Dispose();
            ResetItems();
            State.GameRunning = false;
            _processId = 0;
            ResetConnectionState();
            Logs.Write("游戏进程已退出");
            SetStatus("等待游戏启动...");
        }

        private static void ResetConnectionState()
        {
            _payloadSeen = false;
            _injectedPid = 0;
            _failedPid = 0;
            _pipeMissingSince = 0;
            _connectDeadline = 0;
            _reconnectDeadline = 0;
        }

        private static void ResetItems()
        {
            foreach (FeatureItem item in Items)
            {
                item.Reset();
            }

            _dirty = true;
        }

        private static void HandleHotkeys(List<int> pressed)
        {
            foreach (int id in pressed)
            {
                FeatureItem item = FindItem(id);
                if (item == null)
                {
                    continue;
                }

                if (!PipeClient.IsConnected)
                {
                    SetStatus("未连接，忽略 " + item.HotkeyLabel);
                    continue;
                }

                try
                {
                    item.Toggle();
                    Logs.Write("发送命令: " + item.Feature + (item.Enabled ? ".Start" : ".Stop"));
                    SetStatus("已发送: " + item.Name + " -> " + (item.Enabled ? "开启" : "关闭"));
                }
                catch (Exception error)
                {
                    Logs.Write("发送命令失败", error);
                    OnPipeLost();
                    SetStatus("发送失败: " + error.Message);
                }
            }
        }

        private static FeatureItem FindItem(int hotkey)
        {
            foreach (FeatureItem item in Items)
            {
                if (item.Hotkey == hotkey)
                {
                    return item;
                }
            }

            return null;
        }

        private static void RegisterHotkeys()
        {
            List<string> failures = [];

            foreach (FeatureItem item in Items)
            {
                if (!Keyboard.Register(item.Hotkey, item.VirtualKey, item.Modifiers, out int error))
                {
                    failures.Add(item.HotkeyLabel + "（错误 " + error + "）");
                }
            }

            if (failures.Count > 0)
            {
                State.HotkeyError = string.Join("、", failures);
                Logs.Write("热键注册失败: " + State.HotkeyError);
                _dirty = true;
            }
        }

        private static void RegisterCancelHandler()
        {
            Console.CancelKeyPress += (sender, args) =>
            {
                args.Cancel = true;
                _quit = true;
            };
        }

        private static void SetStatus(string text)
        {
            if (State.Status == text)
            {
                return;
            }

            State.Status = text;
            Logs.Write(text);
            _dirty = true;
        }

        private static byte[] LoadPayload()
        {
            using Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource)
                ?? throw new InvalidOperationException("缺少内嵌负载: " + PayloadResource);

            byte[] data = new byte[(int)source.Length];
            int offset = 0;

            while (offset < data.Length)
            {
                int read = source.Read(data, offset, data.Length - offset);
                if (read == 0)
                {
                    throw new EndOfStreamException("读取内嵌负载失败: " + PayloadResource);
                }

                offset += read;
            }

            return data;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;

namespace CommandLauncher
{
    public class ConfigCommand
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Shell { get; set; } = "";
        public string? HotKey { get; set; } = "";
        // 是否以管理员权限启动该命令。默认 false（普通用户权限），true 时保留管理员权限启动。
        public bool RunAsAdmin { get; set; } = false;
    }

    // 窗口动作热键配置：动作名（见 WindowActions 注册表）+ 热键字符串，全局生效
    public class ConfigWindowAction
    {
        public string Action { get; set; } = "CloseWindow";
        public string HotKey { get; set; } = "Alt+Q";
        public bool Enabled { get; set; } = true;
    }

    // 按键映射方案：把源键替换为目标键（如 z→F2），仅当前台窗口属主的进程名命中 Processes 时生效
    public class ConfigKeyMappingProfile
    {
        public string Name { get; set; } = "";
        public bool Enabled { get; set; } = true;
        // 进程白名单（不区分大小写）；为空表示全局生效（本程序自身窗口除外）
        public List<string> Processes { get; set; } = [];
        public List<ConfigKeyMapping> Mappings { get; set; } = [];
    }

    // 单条按键映射：From/To 均为单个主键名（语法同热键，但不允许带修饰键）
    public class ConfigKeyMapping
    {
        public string From { get; set; } = "";
        public string To { get; set; } = "";
    }

    // 配置文件模型
    public class Config
    {
        public int MaxDisplayItems { get; set; } = 12;
        public string HotKey { get; set; } = AppConfig.DefaultHotKey;
        public List<ConfigCommand> Commands { get; set; } = [];
        public List<ConfigWindowAction> WindowActions { get; set; } = [];
        public List<ConfigKeyMappingProfile> KeyMappingProfiles { get; set; } = [];
    }

    public class AppConfig
    {
        public static readonly string DefaultHotKey = "Ctrl+Shift+I";

        /// <summary>默认的窗口动作热键（LoadConfig 兼容旧配置与 CreateDefaultConfig 共用）。
        /// 恒为每个注册动作给出一条绑定；不需要默认热键的新动作（如护眼模式）用空字符串表示「默认不绑定」。</summary>
        public static List<ConfigWindowAction> DefaultWindowActions() =>
        [
            new() { Action = "CloseWindow", HotKey = "Alt+Q" },
            new() { Action = "VolumeUp", HotKey = "Win+F12" },
            new() { Action = "VolumeDown", HotKey = "Win+F11" },
            new() { Action = "ToggleMute", HotKey = "Win+F10" },
            new() { Action = "ShowClipboardHistory", HotKey = "Ctrl+Alt+C" },
            new() { Action = "Screenshot", HotKey = "F4" },
            new() { Action = "PinClipboard", HotKey = "F7" },
            new() { Action = "TogglePinVisibility", HotKey = "Shift+F7" },
            new() { Action = "PinBoxSelect", HotKey = "Win+Q" },
            new() { Action = "ShowContextMenu", HotKey = "Ctrl+Alt+Enter" },
            new() { Action = "EyeCareNormal", HotKey = "" },
            new() { Action = "EyeCareOffice", HotKey = "" },
            new() { Action = "OpenHotkeySettings", HotKey = "" },
        ];
        public static string ConfigPath
        {
            get
            {
                var configSavePath = Path.Combine(App.BaseDir, "ConfigPath.txt");
                if (!File.Exists(configSavePath))
                {
                    return Path.Combine(App.BaseDir, App.AppName + ".json");
                }

                var configPath = File.ReadAllText(configSavePath).Trim();
                if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath))
                {
                    return Path.Combine(App.BaseDir, App.AppName + ".json");
                }

                return configPath;
            }
            set
            {
                // 确保用户配置目录存在
                if (!Directory.Exists(App.BaseDir))
                {
                    Directory.CreateDirectory(App.BaseDir);
                }

                File.WriteAllText(Path.Combine(App.BaseDir, "ConfigPath.txt"), value);
            }
        }

        private static AppConfig? _instance;
        public static AppConfig Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = new AppConfig();
                    _instance.LoadConfig();
                }
                return _instance;
            }
        }

        public static void OpenConfigFile()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = ConfigPath,
                        UseShellExecute = true
                    });
                    Logger.LogInfo("打开配置文件");
                }
                else
                {
                    MessageBox.Show("配置文件不存在", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("打开配置文件失败", ex);
                MessageBox.Show($"打开配置文件失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public static void SetConfigFile()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择配置文件",
                Filter = "JSON 文件 (*.json)|*.json",
                InitialDirectory = Path.GetDirectoryName(ConfigPath) ?? App.BaseDir,
            };

            if (dialog.ShowDialog() != true)
                return;

            // 先验证、后落盘：解析失败绝不写 ConfigPath.txt。
            // 旧实现先写路径再加载，选中损坏 JSON 时下次启动会读到坏路径、配置整体回退默认。
            string json;
            try
            {
                json = File.ReadAllText(dialog.FileName);
            }
            catch (Exception ex)
            {
                Logger.LogError("读取所选配置文件失败", ex);
                MessageBox.Show($"读取所选配置文件失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseConfig(json, out var config, out var parseError))
            {
                Logger.LogWarning($"所选文件不是有效的配置文件，已保留原配置路径: {parseError?.Message}");
                MessageBox.Show("所选文件不是有效的配置文件（JSON 解析失败），已保留原配置路径。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // ConfigPath 的 setter 有写 ConfigPath.txt 的副作用；写失败时中止，不应用新配置
            try
            {
                ConfigPath = dialog.FileName;
            }
            catch (Exception ex)
            {
                Logger.LogError("保存配置文件路径失败", ex);
                MessageBox.Show($"保存配置文件路径失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 订阅者异常只记日志，不能阻止后面的 watcher 启动
            try
            {
                Instance.ApplyConfig(config, json);
            }
            catch (Exception ex)
            {
                Logger.LogError("应用新配置失败", ex);
            }

            Instance.StartFileWatcher();
            Logger.LogInfo($"配置文件已设置为: {ConfigPath}");
        }

        public Config Config => _config;
        private Config _config = new();

        private FileSystemWatcher? _fileWatcher;

        // 上次成功加载（或自己写出）的文件原文。watcher 去重以内容为准而不是时间戳：
        // 部分编辑器/工具保存时会保留原 mtime，按 LastWriteTime 判定会把真实修改全部漏掉。
        private string? _lastLoadedRaw;

        // 重载判定与加载串行化：FileSystemWatcher 的事件在线程池上并发投递，
        // 原子替换一次保存会同时产生 Renamed/Created 等多个通知，不加锁会重复加载。
        private readonly object _reloadLock = new();

        // 自身写盘后的 watcher 回声抑制窗口（Environment.TickCount64 毫秒刻度）。
        // SaveConfig 写盘前设置，OnConfigFileChanged 在其内直接忽略：写盘后再更新时间戳存在竞态
        // （watcher 线程可能在时间戳更新前就完成判定），提前设时间窗更可靠。
        // 只吞自己写入的回声；窗口内（1 秒）的外部改动理论上会被漏过一次，窗口极小，可接受。
        private long _suppressWatcherReloadUntil;

        /// <summary>反序列化配置的统一选项（LoadConfig 与 SaveConfig 写盘前自检共用）。</summary>
        private static readonly JsonSerializerOptions LoadOptions = new()
        {
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        // 配置更新事件
        public event Action? ConfigUpdated;

        private AppConfig()
        {
            StartFileWatcher();
        }

        private void LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var json = File.ReadAllText(ConfigPath);
                    if (TryParseConfig(json, out var config, out var error))
                    {
                        ApplyConfig(config, json);
                    }
                    else
                    {
                        // 解析失败时刻意不覆写用户文件：旧行为是直接 CreateDefaultConfig 覆盖，
                        // 一旦文件里有一个笔误（或写入方拼出非法 JSON），用户的全部配置就被清空。
                        // 现在只在内存里退回默认值继续运行，文件原样保留供用户修复。
                        Logger.LogError("加载配置文件失败，已保留原文件，本次以内存中的默认值运行（请检查配置文件格式）", error!);
                        if (_config.WindowActions.Count == 0)
                            _config.WindowActions = DefaultWindowActions();
                    }
                }
                else
                {
                    Logger.LogInfo("配置文件不存在，创建默认配置");
                    CreateDefaultConfig();
                }
            }
            catch (Exception ex)
            {
                // 读取失败（IO/权限）同样不覆写用户文件，只在内存里退回默认值继续运行
                Logger.LogError("加载配置文件失败，已保留原文件，本次以内存中的默认值运行（请检查配置文件格式）", ex);
                if (_config.WindowActions.Count == 0)
                    _config.WindowActions = DefaultWindowActions();
            }
        }

        /// <summary>
        /// 反序列化配置 JSON 并补齐字段兜底。纯静态、不含日志、不碰实例状态：
        /// 供 LoadConfig 与「先验证、后落盘」的 SetConfigFile 共用，也便于单测。
        /// 解析失败不抛异常，返回 false 并给出原因；成功时 config 为已补全的对象。
        /// </summary>
        internal static bool TryParseConfig(string json, out Config config, out Exception? error)
        {
            try
            {
                config = JsonSerializer.Deserialize<Config>(json, LoadOptions) ?? throw new JsonException("反序列化配置文件失败");
                // 字段兜底：缺字段或显式写 null 都会走到这里，避免后续 NRE 与空热键
                config.Commands ??= [];
                if (string.IsNullOrWhiteSpace(config.HotKey))
                    config.HotKey = DefaultHotKey;
                // 向后兼容：旧配置文件没有 WindowActions 段时，补默认绑定，行为不回归
                if (config.WindowActions == null || config.WindowActions.Count == 0)
                    config.WindowActions = DefaultWindowActions();
                // 向后兼容：旧配置缺少后续新增动作的绑定时补上默认热键（仅追加，不覆盖用户已有绑定）。
                // 各动作独立 if 判定（不能用 else-if 链，否则用户同时缺多个绑定时只会补第一个）
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "ShowClipboardHistory", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "ShowClipboardHistory", HotKey = "Ctrl+Alt+C" });
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "Screenshot", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "Screenshot", HotKey = "F4" });
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "PinClipboard", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "PinClipboard", HotKey = "F7" });
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "TogglePinVisibility", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "TogglePinVisibility", HotKey = "Shift+F7" });
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "PinBoxSelect", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "PinBoxSelect", HotKey = "Win+Q" });
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "ShowContextMenu", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "ShowContextMenu", HotKey = "Ctrl+Alt+Enter" });
                // 后续新增的「默认不绑定」动作：补齐条目（空热键），让配置文件保持自解释、设置窗口开箱可见
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "EyeCareNormal", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "EyeCareNormal", HotKey = "" });
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "EyeCareOffice", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "EyeCareOffice", HotKey = "" });
                if (!config.WindowActions.Any(a => string.Equals(a.Action, "OpenHotkeySettings", StringComparison.OrdinalIgnoreCase)))
                    config.WindowActions.Add(new() { Action = "OpenHotkeySettings", HotKey = "" });
                // 按键映射方案：缺失则为空表（默认无映射，不预置方案）；显式写 null 的列表/子列表逐项兜底
                config.KeyMappingProfiles ??= [];
                config.KeyMappingProfiles.RemoveAll(p => p == null);
                foreach (var profile in config.KeyMappingProfiles)
                {
                    profile.Processes ??= [];
                    profile.Mappings ??= [];
                }
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                config = new Config();
                error = ex;
                return false;
            }
        }

        /// <summary>把已校验的配置应用为当前配置（加载成功与 SetConfigFile 共用）。</summary>
        private void ApplyConfig(Config config, string rawJson)
        {
            _config = config;
            _lastLoadedRaw = rawJson;
            Logger.LogInfo($"成功加载配置文件，包含 {config.Commands.Count} 个命令");

            // 触发配置更新事件
            ConfigUpdated?.Invoke();
        }

        private void CreateDefaultConfig()
        {
            _config = new Config
            {
                MaxDisplayItems = 12,
                HotKey = DefaultHotKey,
                Commands =
                [
                    new() { Name = "记事本", Description = "打开Windows记事本", Shell = "notepad.exe" , HotKey = "" },
                    new() { Name = "计算器", Description = "打开Windows计算器", Shell = "calc.exe" , HotKey = "" },
                    new() { Name = "命令提示符", Description = "打开命令提示符", Shell = "cmd.exe" , HotKey = "" },
                    new() { Name = "画图", Description = "打开Windows画图程序", Shell = "mspaint.exe" , HotKey = "" },
                    new() { Name = "任务管理器", Description = "打开任务管理器", Shell = "taskmgr.exe" , HotKey = "" }
                ],
                WindowActions = DefaultWindowActions()
            };
            SaveConfig();
        }

        private void StartFileWatcher()
        {
            try
            {
                StopFileWatcher();
                
                var configDir = Path.GetDirectoryName(ConfigPath);
                var configFileName = Path.GetFileName(ConfigPath);
                
                if (string.IsNullOrEmpty(configDir) || string.IsNullOrEmpty(configFileName))
                    return;

                _fileWatcher = new FileSystemWatcher(configDir, configFileName)
                {
                    // FileName 通知是「原子替换」式保存（写临时文件后重命名/替换目标）唯一可靠的信号：
                    // 这类写入不产生 LastWrite/Size 的 Changed 通知，只表现为 Renamed/Created，
                    // 只监听 Changed 会漏掉 VS Code 等编辑器保存的配置。
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                    EnableRaisingEvents = true
                };

                _fileWatcher.Changed += OnConfigFileChanged;
                _fileWatcher.Created += OnConfigFileChanged;
                _fileWatcher.Renamed += OnConfigFileChanged;
                Logger.LogInfo("开始监听配置文件变化");
            }
            catch (Exception ex)
            {
                Logger.LogError("启动文件监听失败", ex);
            }
        }

        private void StopFileWatcher()
        {
            if (_fileWatcher != null)
            {
                _fileWatcher.EnableRaisingEvents = false;
                _fileWatcher.Changed -= OnConfigFileChanged;
                _fileWatcher.Created -= OnConfigFileChanged;
                _fileWatcher.Renamed -= OnConfigFileChanged;
                _fileWatcher.Dispose();
                _fileWatcher = null;
                Logger.LogInfo("停止监听配置文件变化");
            }
        }

        private void OnConfigFileChanged(object sender, FileSystemEventArgs e)
        {
            try
            {
                // 自己写盘触发的回声：SaveConfig 写盘前置的抑制时间窗内直接忽略
                if (Environment.TickCount64 < _suppressWatcherReloadUntil)
                    return;

                // 延迟一点时间，确保文件写入完成
                System.Threading.Thread.Sleep(100);

                // 原子替换过程中目标文件会短暂不存在（Renamed 可能先于内容就绪），此时放弃本次：
                // 后续 Created/Renamed 通知会再次进入，不能在这里加载（读不到文件会退回默认配置）。
                if (!File.Exists(ConfigPath))
                    return;

                var json = File.ReadAllText(ConfigPath);

                lock (_reloadLock)
                {
                    // 以内容而不是时间戳判定变化：保留 mtime 的保存方式不会更新 LastWriteTime，
                    // 旧实现按 mtime 去重会把这些真实修改全部漏掉。
                    if (json == _lastLoadedRaw)
                        return;

                    Logger.LogInfo("检测到配置文件变化，正在重新加载...");
                    LoadConfig();
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("重新加载配置文件失败", ex);
            }
        }

        public void ReloadConfig()
        {
            LoadConfig();
        }

        /// <summary>
        /// 保存配置并立即重新加载生效（快捷键设置窗口等 UI 修改后调用）。
        /// 保存失败不重载：避免界面显示出「已生效」而实际未写入的状态。
        /// </summary>
        public bool SaveAndReload()
        {
            if (!SaveConfig())
                return false;

            ReloadConfig();
            return true;
        }

        public static void RestartFileWatcher()
        {
            Instance.StopFileWatcher();
            Instance.StartFileWatcher();
        }

        /// <summary>
        /// 把配置对象拼装成带注释的 JSON 文本（纯静态，便于单测）。
        /// 保持手写注释格式便于用户直接编辑；所有字符串值经 JsonSerializer 转义——
        /// 旧版直接字符串拼插，Shell/名称里出现反斜杠（如 C:\Program Files\x.exe）或引号会写出非法 JSON，
        /// 下次加载解析失败会走「解析失败」分支导致配置丢失。
        /// </summary>
        public static string ComposeConfigJson(Config config)
        {
            var stringOptions = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            string Str(string? value) => JsonSerializer.Serialize(value ?? "", stringOptions);

            var sb = new StringBuilder();
            sb.Append(@"{
  // 最大显示条目数
  ""MaxDisplayItems"": ").Append(config.MaxDisplayItems).Append(@",
  // 全局热键配置 (支持: Ctrl, Alt, Shift, Win 修饰键 + 字母/数字/F1-F12/方向键/编辑键/常用标点)
  // 示例: ""Ctrl+Space"", ""Alt+R"", ""Win+L""；命令面板执行 hotkeys 可打开快捷键设置窗口可视化修改
  ""HotKey"": ").Append(Str(config.HotKey)).Append(@",
  // 窗口动作热键（全局生效；HotKey 为空表示不绑定该动作）
  // 可用 Action: ""CloseWindow""(关闭前台窗口，等同 Alt+F4) / ""VolumeUp""(增大音量) / ""VolumeDown""(减小音量) / ""ToggleMute""(切换静音) / ""ShowClipboardHistory""(剪贴板历史) / ""Screenshot""(区域截图) / ""PinClipboard""(把剪贴板图片钉为屏幕贴图) / ""TogglePinVisibility""(隐藏/显示所有贴图) / ""PinBoxSelect""(框选贴图整体移动) / ""ShowContextMenu""(模拟 Shift+F10 弹出右键菜单) / ""EyeCareNormal""(护眼：正常) / ""EyeCareOffice""(护眼：办公) / ""OpenHotkeySettings""(打开快捷键设置)
  ""WindowActions"": [");

            for (int i = 0; i < config.WindowActions.Count; i++)
            {
                var action = config.WindowActions[i];
                sb.Append(@"
    {
      ""Action"": ").Append(Str(action.Action)).Append(@",
      ""HotKey"": ").Append(Str(action.HotKey)).Append(@",
      ""Enabled"": ").Append(action.Enabled ? "true" : "false").Append(@"
    }");
                if (i < config.WindowActions.Count - 1)
                    sb.Append(',');
            }

            sb.Append(@"
  ],
  // 命令列表 (每个命令可选配置 HotKey；RunAsAdmin=true 时以管理员权限启动，默认 false 为普通用户权限)
  ""Commands"": [");

            for (int i = 0; i < config.Commands.Count; i++)
            {
                var cmd = config.Commands[i];
                sb.Append(@"
    {
      ""Name"": ").Append(Str(cmd.Name)).Append(@",
      ""Description"": ").Append(Str(cmd.Description)).Append(@",
      ""Shell"": ").Append(Str(cmd.Shell)).Append(@",
      ""HotKey"": ").Append(Str(cmd.HotKey)).Append(@",
      ""RunAsAdmin"": ").Append(cmd.RunAsAdmin ? "true" : "false").Append(@"
    }");
                if (i < config.Commands.Count - 1)
                    sb.Append(',');
            }

            sb.Append(@"
  ],
  // 按键映射方案（可选；仅当前台窗口属主的进程名命中 Processes 列表时映射生效——不区分大小写，
  // Processes 为空 = 全局生效但本程序自身窗口除外；From/To 为单个主键名，语法同热键：
  // A-Z / 0-9 / F1-F12 / 方向键 / 编辑键 / 常用标点，不允许带修饰键）
  // 示例：玩星际争霸时把 z/x/c 映射为 F2/F3/F4，方案仅在 StarCraft.exe 前台时生效
  ""KeyMappingProfiles"": [");

            for (int i = 0; i < config.KeyMappingProfiles.Count; i++)
            {
                var profile = config.KeyMappingProfiles[i];
                sb.Append(@"
    {
      ""Name"": ").Append(Str(profile.Name)).Append(@",
      ""Enabled"": ").Append(profile.Enabled ? "true" : "false").Append(@",
      ""Processes"": [");
                for (int j = 0; j < profile.Processes.Count; j++)
                {
                    sb.Append(Str(profile.Processes[j]));
                    if (j < profile.Processes.Count - 1)
                        sb.Append(", ");
                }
                sb.Append(@"],
      ""Mappings"": [");
                for (int j = 0; j < profile.Mappings.Count; j++)
                {
                    var mapping = profile.Mappings[j];
                    sb.Append(@"
        { ""From"": ").Append(Str(mapping.From)).Append(@", ""To"": ").Append(Str(mapping.To)).Append(@" }");
                    if (j < profile.Mappings.Count - 1)
                        sb.Append(',');
                }
                sb.Append(@"
      ]
    }");
                if (i < config.KeyMappingProfiles.Count - 1)
                    sb.Append(',');
            }

            sb.Append(@"
  ]
}");
            return sb.ToString();
        }

        /// <summary>
        /// 把当前配置写回配置文件。写盘前先用 LoadConfig 同款选项自检拼装结果，
        /// 拼出非法 JSON 就放弃保存（宁可不存也不能让用户配置在下次加载时被判定为损坏）；失败返回 false。
        /// </summary>
        public bool SaveConfig()
        {
            try
            {
                var json = ComposeConfigJson(_config);

                // 写盘前自检：反序列化一遍，确保写出的一定能被 LoadConfig 读回来
                _ = JsonSerializer.Deserialize<Config>(json, LoadOptions) ?? throw new JsonException("配置 JSON 自检反序列化为 null");

                _suppressWatcherReloadUntil = Environment.TickCount64 + 1000;
                File.WriteAllText(ConfigPath, json);
                // 磁盘内容已与内存一致：即使抑制窗口过期后才收到自己写入的回声，
                // 内容比较也会跳过，不会把自身保存误判为外部修改。
                _lastLoadedRaw = json;
                Logger.LogInfo("配置文件保存成功");
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError("保存配置文件失败", ex);
                return false;
            }
        }

        ~AppConfig()
        {
            StopFileWatcher();
        }
    }
}

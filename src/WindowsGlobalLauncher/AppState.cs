using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CommandLauncher
{
    class AppState
    {
        class CommandExecuteInfo
        {
            public string Name { get; set; } = "";
            public DateTime LastExecuted { get; set; } = DateTime.MinValue;
            public int ExecuteCount { get; set; } = 0;
        }

        class State
        {
            public List<CommandExecuteInfo> CommandExecuteInfos { get; set; } = [];
            // 当前护眼模式名（见 EyeCareManager.Modes），空串表示未设置
            public string EyeCareMode { get; set; } = "";
            // 上次截图标注：工具枚举名（"None"/"Rectangle"/...），空串等同 None
            public string AnnotationTool { get; set; } = "";
            // 上次截图标注：颜色（"#RRGGBB"）、线宽与文字字号（默认与 AnnotationController 一致）
            public string AnnotationStrokeColor { get; set; } = "#FF4040";
            public double AnnotationStrokeWidth { get; set; } = 3.0;
            public double AnnotationTextFontSize { get; set; } = 16.0;
            // 上次检查更新的 UTC 时间，MinValue 表示从未检查
            public DateTime LastUpdateCheckUtc { get; set; } = DateTime.MinValue;
            // 用户点「跳过此版本」记下的版本号，如 "1.2.3"，空串表示未跳过
            public string SkippedUpdateVersion { get; set; } = "";
            // 输入法状态提示开关（旧 JSON 缺该字段时保留默认 true）
            public bool ImeIndicatorEnabled { get; set; } = true;
            // 最近一次成功保存文件的目录（截图/贴图 PNG/TXT 共用），空串表示尚无记忆
            public string LastSaveDirectory { get; set; } = "";
            // 各窗口上次的尺寸/位置（key 见 WindowPlacementStore 的常量）
            public Dictionary<string, WindowPlacement> WindowPlacements { get; set; } = [];
        }

        /// <summary>状态文件序列化选项：缩进 + 中文不转义（与旧文件格式保持一致）。</summary>
        private static readonly JsonSerializerOptions StateJsonOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        static string AppStateFilePath
        {
            get
            {
                return Path.Combine(App.BaseDir, "AppState.json");
            }
        }

        static AppState? _instance;
        public static AppState Instance
        {
            get
            {
                _instance ??= new AppState();
                return _instance;
            }
        }

        private State _state = new();

        private readonly string _stateFilePath;

        private AppState() : this(AppStateFilePath)
        {
        }

        /// <summary>测试注入用：直接指定状态文件路径，不碰真实数据目录。</summary>
        internal AppState(string stateFilePath)
        {
            _stateFilePath = stateFilePath;
            LoadState();
        }

        void LoadState()
        {
            // 原子写在 rename 之前中断会留下 .tmp；它从未被提交，删除是安全的
            DeleteLeftoverTempFile();

            if (!File.Exists(_stateFilePath))
            {
                return;
            }

            try
            {
                var json = File.ReadAllText(_stateFilePath);
                _state = JsonSerializer.Deserialize<State>(json) ?? new State();
            }
            catch (Exception ex)
            {
                Logger.LogError("读取应用状态失败", ex);
                // 保持 _state 为默认值
                _state = new State();
                return;
            }

            // 旧版或被外部编辑的文件可能显式写入 null：读后兜底，避免后续访问空引用
            _state.CommandExecuteInfos ??= [];
            _state.WindowPlacements ??= [];
            _state.LastSaveDirectory ??= "";
        }

        void DeleteLeftoverTempFile()
        {
            var tempPath = _stateFilePath + ".tmp";
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                    Logger.LogInfo("已清理应用状态残留临时文件");
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"清理应用状态残留临时文件失败: {ex.Message}");
            }
        }

        void SaveState(bool flushToDisk = true)
        {
            try
            {
                var json = JsonSerializer.Serialize(_state, StateJsonOptions);
                if (!AtomicFile.TryWriteAllText(_stateFilePath, json, flushToDisk, out var error))
                {
                    Logger.LogError("保存应用状态失败", error ?? new IOException("原子写入失败"));
                }
            }
            catch (Exception ex)
            {
                // 序列化等异常同样不能拖垮调用方主流程（截图保存、窗口关闭等）
                Logger.LogError("保存应用状态失败", ex);
            }
        }

        /// <summary>最近一次成功保存文件的目录，空串表示尚无记忆。</summary>
        public string GetLastSaveDirectory()
        {
            return _state.LastSaveDirectory ?? "";
        }

        /// <summary>记录最近一次成功保存文件的目录；值未变化时不重复写盘。</summary>
        public void SetLastSaveDirectory(string directory)
        {
            var value = directory ?? "";
            // Windows 路径大小写不敏感，大小写差异不算变化
            if (string.Equals(_state.LastSaveDirectory, value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _state.LastSaveDirectory = value;
            SaveState();
        }

        /// <summary>取指定窗口上次保存的尺寸/位置，无记录返回 null。</summary>
        public WindowPlacement? GetWindowPlacement(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }

            return _state.WindowPlacements.TryGetValue(key, out var placement) ? placement : null;
        }

        /// <summary>记录指定窗口的尺寸/位置；record 值相等时跳过写盘。</summary>
        public void SetWindowPlacement(string key, WindowPlacement placement)
        {
            if (string.IsNullOrEmpty(key) || placement is null)
            {
                return;
            }

            if (_state.WindowPlacements.TryGetValue(key, out var existing) && existing == placement)
            {
                return;
            }

            _state.WindowPlacements[key] = placement;
            SaveState();
        }

        public DateTime GetCommandLastExecutedTime(string name)
        {
            return _state.CommandExecuteInfos.FirstOrDefault(info => info.Name == name)?.LastExecuted ?? DateTime.MinValue;
        }

        public int GetCommandExecuteCount(string name)
        {
            return _state.CommandExecuteInfos.FirstOrDefault(info => info.Name == name)?.ExecuteCount ?? 0;
        }

        public string GetEyeCareMode()
        {
            return _state.EyeCareMode;
        }

        public void SetEyeCareMode(string name)
        {
            _state.EyeCareMode = name;
            SaveState();
        }

        /// <summary>输入法状态提示是否启用（默认开启）。</summary>
        public bool GetImeIndicatorEnabled()
        {
            return _state.ImeIndicatorEnabled;
        }

        /// <summary>持久化输入法状态提示开关。</summary>
        public void SetImeIndicatorEnabled(bool enabled)
        {
            _state.ImeIndicatorEnabled = enabled;
            SaveState();
        }

        public string GetAnnotationTool()
        {
            return _state.AnnotationTool;
        }

        public string GetAnnotationStrokeColor()
        {
            return _state.AnnotationStrokeColor;
        }

        public double GetAnnotationStrokeWidth()
        {
            return _state.AnnotationStrokeWidth;
        }

        public double GetAnnotationTextFontSize()
        {
            return _state.AnnotationTextFontSize;
        }

        /// <summary>一次写回截图标注设置（会话结束保存一次，避免滚轮高频写盘）。</summary>
        public void SetAnnotationSettings(string tool, string strokeColor, double strokeWidth, double textFontSize)
        {
            _state.AnnotationTool = tool;
            _state.AnnotationStrokeColor = strokeColor;
            _state.AnnotationStrokeWidth = strokeWidth;
            _state.AnnotationTextFontSize = textFontSize;
            SaveState();
        }

        /// <summary>上次检查更新的 UTC 时间（从未检查过为 DateTime.MinValue）。</summary>
        public DateTime GetLastUpdateCheckUtc()
        {
            return _state.LastUpdateCheckUtc;
        }

        /// <summary>记录一次更新检查时间（应传 UTC now）。</summary>
        public void SetLastUpdateCheckUtc(DateTime utc)
        {
            _state.LastUpdateCheckUtc = utc;
            SaveState();
        }

        /// <summary>用户「跳过此版本」记下的版本号，空串表示未跳过。</summary>
        public string GetSkippedUpdateVersion()
        {
            return _state.SkippedUpdateVersion;
        }

        /// <summary>记录用户跳过的版本号（如 "1.2.3"）。</summary>
        public void SetSkippedUpdateVersion(string version)
        {
            _state.SkippedUpdateVersion = version;
            SaveState();
        }

        public void RecordCommandExecution(string name)
        {
            var info = _state.CommandExecuteInfos.FirstOrDefault(i => i.Name == name);
            if (info != null)
            {
                info.LastExecuted = DateTime.Now;
                info.ExecuteCount++;
            }
            else
            {
                _state.CommandExecuteInfos.Add(new CommandExecuteInfo { Name = name, LastExecuted = DateTime.Now, ExecuteCount = 1 });
            }
            // 命令执行统计是高频路径（每次执行命令都写），只刷 OS 缓存、不强制落盘：
            // 原子 rename 仍保证文件不半截，掉电最多丢最后一条统计。
            SaveState(flushToDisk: false);
        }
    }
}

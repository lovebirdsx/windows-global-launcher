using System;
using System.IO;
using CommandLauncher;
using Xunit;

namespace WindowsGlobalLauncher.Tests
{
    /// <summary>
    /// 应用状态持久化测试：用临时目录注入状态文件路径，绝不使用 <see cref="AppState.Instance"/>，
    /// 不碰真实的 %USERPROFILE%\.windows-global-launcher\AppState.json。
    /// </summary>
    public sealed class AppStateTests : IDisposable
    {
        private readonly string _dir;
        private readonly string _statePath;

        public AppStateTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _statePath = Path.Combine(_dir, "AppState.json");
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_dir))
                    Directory.Delete(_dir, recursive: true);
            }
            catch
            {
                // 清理失败不影响测试结果（临时目录，系统会回收）
            }
        }

        [Fact]
        public void Load_MissingFile_UsesDefaults()
        {
            var state = new AppState(_statePath);

            Assert.Equal("", state.GetLastSaveDirectory());
            Assert.Null(state.GetWindowPlacement("HotkeySettings"));
            Assert.Equal(0, state.GetCommandExecuteCount("任意命令"));
        }

        [Fact]
        public void SetNewValues_ThenReload_RoundTrips()
        {
            var placement = new WindowPlacement
            {
                Left = -1280.5,
                Top = 64.25,
                Width = 920.5,
                Height = 700.75,
                IsMaximized = true,
            };

            var state = new AppState(_statePath);
            state.SetLastSaveDirectory(@"C:\用户\图片\截图");
            state.SetWindowPlacement("HotkeySettings", placement);

            // 中文不被转义，便于人工查看状态文件
            var json = File.ReadAllText(_statePath);
            Assert.Contains("截图", json);
            Assert.DoesNotContain("\\u622A", json);

            var reloaded = new AppState(_statePath);
            Assert.Equal(@"C:\用户\图片\截图", reloaded.GetLastSaveDirectory());

            var restored = reloaded.GetWindowPlacement("HotkeySettings");
            Assert.NotNull(restored);
            Assert.Equal(placement, restored); // record 值相等
        }

        [Fact]
        public void Load_CorruptedJson_KeepsDefaultsAndDoesNotOverwriteFile()
        {
            const string corrupted = "{ 这不是合法的 JSON …";
            File.WriteAllText(_statePath, corrupted);

            var state = new AppState(_statePath);

            Assert.Equal("", state.GetLastSaveDirectory());
            Assert.Null(state.GetWindowPlacement("OcrResult"));
            // 解析失败不能覆写用户文件（沿用 AppConfig 的「宁可不存也不覆盖」约定）
            Assert.Equal(corrupted, File.ReadAllText(_statePath));
        }

        [Fact]
        public void Load_NullCollections_AreNormalized()
        {
            File.WriteAllText(_statePath,
                """
                {
                  "CommandExecuteInfos": null,
                  "WindowPlacements": null,
                  "LastSaveDirectory": null
                }
                """);

            var state = new AppState(_statePath);

            Assert.Equal("", state.GetLastSaveDirectory());
            Assert.Null(state.GetWindowPlacement("Update"));

            // CommandExecuteInfos 兜底为空表：记录执行不应抛 NullReferenceException
            state.RecordCommandExecution("测试命令");
            Assert.Equal(1, state.GetCommandExecuteCount("测试命令"));

            var reloaded = new AppState(_statePath);
            Assert.Equal(1, reloaded.GetCommandExecuteCount("测试命令"));
        }

        [Fact]
        public void Load_LeftoverTempFile_IsRemoved()
        {
            File.WriteAllText(_statePath + ".tmp", "上次原子写入中断留下的半截内容");

            var state = new AppState(_statePath);

            Assert.False(File.Exists(_statePath + ".tmp"));
            Assert.Equal("", state.GetLastSaveDirectory());
        }

        [Fact]
        public void SetWindowPlacement_SameValue_DoesNotRewriteFile()
        {
            var state = new AppState(_statePath);
            state.SetWindowPlacement("HotkeySettings", new WindowPlacement
            {
                Left = 10,
                Top = 20,
                Width = 800,
                Height = 600,
            });

            // 外部写入哨兵内容：若 setter 再次写盘，哨兵会被合法 JSON 覆盖
            File.WriteAllText(_statePath, "哨兵内容");

            // 值相等的新实例（record 值相等）不应触发写盘
            state.SetWindowPlacement("HotkeySettings", new WindowPlacement
            {
                Left = 10,
                Top = 20,
                Width = 800,
                Height = 600,
            });

            Assert.Equal("哨兵内容", File.ReadAllText(_statePath));
        }

        [Fact]
        public void SetLastSaveDirectory_CaseOnlyDifference_DoesNotRewriteFile()
        {
            var state = new AppState(_statePath);
            state.SetLastSaveDirectory(@"C:\Temp\Launcher");

            File.WriteAllText(_statePath, "哨兵内容");

            // Windows 路径大小写不敏感：仅大小写不同不算变化
            state.SetLastSaveDirectory(@"c:\temp\launcher");

            Assert.Equal("哨兵内容", File.ReadAllText(_statePath));
        }

        [Fact]
        public void SetLastSaveDirectory_DifferentValue_WritesAndReloads()
        {
            var state = new AppState(_statePath);
            state.SetLastSaveDirectory(@"D:\截图");
            state.SetLastSaveDirectory(@"E:\新目录");

            Assert.Equal(@"E:\新目录", new AppState(_statePath).GetLastSaveDirectory());
        }

        [Fact]
        public void SaveState_UnwritablePath_DoesNotThrow()
        {
            // 父目录不存在：原子写入失败只记日志，绝不能把异常抛回保存/关窗等主流程
            var missingDir = Path.Combine(_dir, "不存在的子目录");
            var state = new AppState(Path.Combine(missingDir, "AppState.json"));

            var exception = Record.Exception(() => state.SetLastSaveDirectory(@"C:\Temp"));

            Assert.Null(exception);
            Assert.False(Directory.Exists(missingDir));
        }
    }
}

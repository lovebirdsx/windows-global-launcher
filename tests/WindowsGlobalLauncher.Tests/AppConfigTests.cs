using System.Linq;
using System.Text.Json;
using CommandLauncher;
using Xunit;

namespace WindowsGlobalLauncher.Tests
{
    /// <summary>
    /// 配置 JSON 拼装（<see cref="AppConfig.ComposeConfigJson"/>）的纯函数测试。
    /// 只构造 Config 对象，不触碰 AppConfig.Instance（单例会读写真实数据目录并启动 FileSystemWatcher）。
    /// </summary>
    public class AppConfigTests
    {
        private static readonly JsonSerializerOptions LoadOptions = new()
        {
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        private static Config RoundTrip(Config config)
            => JsonSerializer.Deserialize<Config>(AppConfig.ComposeConfigJson(config), LoadOptions)!;

        [Fact]
        public void ComposeConfigJson_EscapesBackslashesAndQuotes()
        {
            // 核心断言：Windows 路径里的反斜杠与引号必须被正确转义。
            // 旧版直接字符串拼插会写出非法 JSON，下次加载解析失败会清空用户配置。
            var config = new Config
            {
                HotKey = "Ctrl+Shift+I",
                Commands =
                [
                    new()
                    {
                        Name = "带\"引号\"的命令",
                        Description = "路径 C:\\Program Files\\子目录",
                        Shell = "C:\\Program Files\\\"a\"\\x.exe",
                    },
                ],
            };

            var reloaded = RoundTrip(config);

            Assert.Single(reloaded.Commands);
            Assert.Equal("带\"引号\"的命令", reloaded.Commands[0].Name);
            Assert.Equal("路径 C:\\Program Files\\子目录", reloaded.Commands[0].Description);
            Assert.Equal("C:\\Program Files\\\"a\"\\x.exe", reloaded.Commands[0].Shell);
        }

        [Fact]
        public void ComposeConfigJson_KeepsChineseReadable()
        {
            // 中文不以 \uXXXX 形式落盘，保证用户直接编辑配置文件的可读性
            var config = new Config
            {
                Commands = [new() { Name = "记事本", Description = "打开Windows记事本", Shell = "notepad.exe" }],
                WindowActions = [new() { Action = "Screenshot", HotKey = "F4" }],
                KeyMappingProfiles = [new() { Name = "星际争霸", Mappings = [new() { From = "Z", To = "F2" }] }],
            };

            var json = AppConfig.ComposeConfigJson(config);

            Assert.Contains("记事本", json);
            Assert.Contains("星际争霸", json);
            Assert.Contains("\"Screenshot\"", json);
            Assert.DoesNotContain("\\u", json);
        }

        [Fact]
        public void ComposeConfigJson_RoundTripsAllFields()
        {
            var config = new Config
            {
                MaxDisplayItems = 20,
                HotKey = "Ctrl+Alt+Shift+Win+Q",
                WindowActions =
                [
                    new() { Action = "CloseWindow", HotKey = "Alt+Q", Enabled = true },
                    new() { Action = "EyeCareOffice", HotKey = "", Enabled = false },
                    new() { Action = "PinBoxSelect", HotKey = "Win+Q", Enabled = true },
                ],
                Commands =
                [
                    new() { Name = "记事本", Description = "打开记事本\n第二行", Shell = "notepad.exe", HotKey = "F5", RunAsAdmin = true },
                    new() { Name = "看图", Description = "查看图片", Shell = "mspaint.exe", HotKey = null, RunAsAdmin = false },
                ],
            };

            var reloaded = RoundTrip(config);

            Assert.Equal(20, reloaded.MaxDisplayItems);
            Assert.Equal("Ctrl+Alt+Shift+Win+Q", reloaded.HotKey);
            Assert.Equal(3, reloaded.WindowActions.Count);
            // 顺序保持
            Assert.Equal("CloseWindow", reloaded.WindowActions[0].Action);
            Assert.Equal("EyeCareOffice", reloaded.WindowActions[1].Action);
            Assert.Equal("PinBoxSelect", reloaded.WindowActions[2].Action);
            Assert.True(reloaded.WindowActions[0].Enabled);
            Assert.False(reloaded.WindowActions[1].Enabled);
            Assert.Equal(2, reloaded.Commands.Count);
            Assert.Equal("记事本", reloaded.Commands[0].Name);
            Assert.Equal("打开记事本\n第二行", reloaded.Commands[0].Description);
            Assert.True(reloaded.Commands[0].RunAsAdmin);
            Assert.Equal("", reloaded.Commands[1].HotKey); // null 归一为空串
            Assert.False(reloaded.Commands[1].RunAsAdmin);
        }

        [Fact]
        public void ComposeConfigJson_EmptyLists_ProducesParsableJson()
        {
            var reloaded = RoundTrip(new Config
            {
                HotKey = "Ctrl+Shift+I",
                Commands = [],
                WindowActions = [],
                KeyMappingProfiles = [],
            });

            Assert.Empty(reloaded.Commands);
            Assert.Empty(reloaded.WindowActions);
            Assert.Empty(reloaded.KeyMappingProfiles);
            Assert.Equal("Ctrl+Shift+I", reloaded.HotKey);
        }

        [Fact]
        public void ComposeConfigJson_NullStrings_BecomeEmpty()
        {
            var reloaded = RoundTrip(new Config
            {
                HotKey = null!,
                WindowActions = [new() { Action = "Screenshot", HotKey = null! }],
                Commands = [new() { Name = null!, Description = null!, Shell = null!, HotKey = null }],
            });

            Assert.Equal("", reloaded.HotKey);
            Assert.Equal("", reloaded.WindowActions[0].HotKey);
            Assert.Equal("", reloaded.Commands[0].Name);
        }

        [Fact]
        public void ComposeConfigJson_RoundTripsKeyMappingProfiles()
        {
            // 嵌套两层数组（方案 → 映射）的手写拼接往返：
            // 顺序、中文名、启用状态、进程列表、空 Processes（全局）与空 Mappings 都必须保持
            var config = new Config
            {
                KeyMappingProfiles =
                [
                    new()
                    {
                        Name = "星际争霸",
                        Enabled = true,
                        Processes = ["StarCraft.exe", "StarCraft1.exe"],
                        Mappings =
                        [
                            new() { From = "Z", To = "F2" },
                            new() { From = "X", To = "F3" },
                        ],
                    },
                    new()
                    {
                        Name = "全局备用",
                        Enabled = false,
                        Processes = [],
                        Mappings = [new() { From = "C", To = "F4" }],
                    },
                    new()
                    {
                        Name = "空方案",
                        Processes = [],
                        Mappings = [],
                    },
                ],
            };

            var reloaded = RoundTrip(config);

            Assert.Equal(3, reloaded.KeyMappingProfiles.Count);
            Assert.Equal("星际争霸", reloaded.KeyMappingProfiles[0].Name);
            Assert.True(reloaded.KeyMappingProfiles[0].Enabled);
            Assert.Equal(2, reloaded.KeyMappingProfiles[0].Processes.Count);
            Assert.Equal("StarCraft.exe", reloaded.KeyMappingProfiles[0].Processes[0]);
            Assert.Equal(2, reloaded.KeyMappingProfiles[0].Mappings.Count);
            Assert.Equal("Z", reloaded.KeyMappingProfiles[0].Mappings[0].From);
            Assert.Equal("F2", reloaded.KeyMappingProfiles[0].Mappings[0].To);
            Assert.Equal("全局备用", reloaded.KeyMappingProfiles[1].Name);
            Assert.False(reloaded.KeyMappingProfiles[1].Enabled);
            Assert.Empty(reloaded.KeyMappingProfiles[1].Processes);
            Assert.Empty(reloaded.KeyMappingProfiles[2].Mappings);
        }

        [Fact]
        public void TryParseConfig_ValidJsonWithCommentsAndTrailingCommas_FillsDefaults()
        {
            // 注释与尾逗号沿用 LoadConfig 的解析选项；缺失段按现有规则补默认值
            const string json = """
            {
              // 最大显示条目数
              "MaxDisplayItems": 8,
              "HotKey": "Ctrl+Alt+Q",
              "Commands": [
                { "Name": "记事本", "Shell": "notepad.exe" },
              ],
            }
            """;

            Assert.True(AppConfig.TryParseConfig(json, out var config, out var error));
            Assert.Null(error);
            Assert.Equal(8, config.MaxDisplayItems);
            Assert.Equal("Ctrl+Alt+Q", config.HotKey);
            Assert.Single(config.Commands);
            Assert.Equal("记事本", config.Commands[0].Name);
            // WindowActions 缺失 → 补默认绑定（含后续新增的「默认不绑定」动作）
            Assert.Equal(AppConfig.DefaultWindowActions().Count, config.WindowActions.Count);
            Assert.Contains(config.WindowActions, a => a.Action == "Screenshot" && a.HotKey == "F4");
            Assert.Contains(config.WindowActions, a => a.Action == "OpenHotkeySettings");
            // KeyMappingProfiles 缺失 → 空表
            Assert.NotNull(config.KeyMappingProfiles);
            Assert.Empty(config.KeyMappingProfiles);
        }

        [Fact]
        public void TryParseConfig_InvalidJson_ReturnsFalseWithError()
        {
            // 语法错误：返回 false + 异常，绝不抛出（SetConfigFile 依赖它决定是否落盘路径）
            var ok = AppConfig.TryParseConfig("{ \"HotKey\": ", out _, out var error);

            Assert.False(ok);
            Assert.NotNull(error);
        }

        [Fact]
        public void TryParseConfig_NullLiteral_ReturnsFalseWithError()
        {
            var ok = AppConfig.TryParseConfig("null", out _, out var error);

            Assert.False(ok);
            Assert.NotNull(error);
        }

        [Fact]
        public void TryParseConfig_JsonArray_ReturnsFalseWithError()
        {
            var ok = AppConfig.TryParseConfig("[]", out _, out var error);

            Assert.False(ok);
            Assert.NotNull(error);
        }

        [Fact]
        public void TryParseConfig_EmptyOrWhitespaceHotKey_FallsBackToDefaultHotKey()
        {
            Assert.True(AppConfig.TryParseConfig("""{ "HotKey": "" }""", out var empty, out _));
            Assert.Equal(AppConfig.DefaultHotKey, empty.HotKey);

            Assert.True(AppConfig.TryParseConfig("""{ "HotKey": "   " }""", out var whitespace, out _));
            Assert.Equal(AppConfig.DefaultHotKey, whitespace.HotKey);

            // 字段缺失时同样使用默认热键
            Assert.True(AppConfig.TryParseConfig("{}", out var missing, out _));
            Assert.Equal(AppConfig.DefaultHotKey, missing.HotKey);
        }

        [Fact]
        public void TryParseConfig_NullWindowActions_FallsBackToDefaults()
        {
            Assert.True(AppConfig.TryParseConfig("""{ "WindowActions": null }""", out var config, out _));

            Assert.Equal(AppConfig.DefaultWindowActions().Count, config.WindowActions.Count);
        }

        [Fact]
        public void TryParseConfig_PartialWindowActions_KeepsUserBindingAndAppendsMissing()
        {
            // 已有绑定不被覆盖，缺失动作按默认值追加
            Assert.True(AppConfig.TryParseConfig(
                """{ "WindowActions": [ { "Action": "Screenshot", "HotKey": "Ctrl+F4" } ] }""",
                out var config, out _));

            var screenshot = config.WindowActions.Single(a => a.Action == "Screenshot");
            Assert.Equal("Ctrl+F4", screenshot.HotKey);
            Assert.Contains(config.WindowActions, a => a.Action == "PinClipboard" && a.HotKey == "F7");
            Assert.Contains(config.WindowActions, a => a.Action == "ShowContextMenu" && a.HotKey == "Ctrl+Alt+Enter");
            Assert.Contains(config.WindowActions, a => a.Action == "EyeCareNormal" && a.HotKey == "");
        }

        [Fact]
        public void TryParseConfig_NullCommandsAndKeyMappingProfiles_AreNormalized()
        {
            const string json = """
            {
              "Commands": null,
              "KeyMappingProfiles": [
                null,
                { "Name": "星际争霸", "Processes": null, "Mappings": null }
              ]
            }
            """;

            Assert.True(AppConfig.TryParseConfig(json, out var config, out _));

            Assert.Empty(config.Commands);
            // null 方案被剔除，子列表补为空表
            Assert.Single(config.KeyMappingProfiles);
            Assert.Equal("星际争霸", config.KeyMappingProfiles[0].Name);
            Assert.NotNull(config.KeyMappingProfiles[0].Processes);
            Assert.Empty(config.KeyMappingProfiles[0].Processes);
            Assert.NotNull(config.KeyMappingProfiles[0].Mappings);
            Assert.Empty(config.KeyMappingProfiles[0].Mappings);
        }

        [Fact]
        public void TryParseConfig_ComposeConfigJsonOutput_IsAccepted()
        {
            // SaveConfig 写出的文件必须能被同一套解析逻辑读回
            var json = AppConfig.ComposeConfigJson(new Config
            {
                HotKey = "Ctrl+Shift+I",
                Commands = [new() { Name = "记事本", Shell = "notepad.exe" }],
                WindowActions = AppConfig.DefaultWindowActions(),
            });

            Assert.True(AppConfig.TryParseConfig(json, out var config, out var error));
            Assert.Null(error);
            Assert.Single(config.Commands);
            Assert.Equal("Ctrl+Shift+I", config.HotKey);
        }
    }
}

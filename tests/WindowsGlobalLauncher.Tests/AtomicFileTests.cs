using System;
using System.IO;
using System.Text;
using CommandLauncher;
using Xunit;

namespace WindowsGlobalLauncher.Tests
{
    /// <summary>原子文本写入（AtomicFile）测试：只操作临时目录里的文件。</summary>
    public sealed class AtomicFileTests : IDisposable
    {
        private readonly string _dir;

        public AtomicFileTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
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
        public void TryWriteAllText_NewFile_WritesUtf8WithoutBomAndLeavesNoTemp()
        {
            var path = Path.Combine(_dir, "state.json");
            const string contents = "中文内容 & 换行\n第二行";

            var success = AtomicFile.TryWriteAllText(path, contents, out var error);

            Assert.True(success);
            Assert.Null(error);
            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".tmp"));

            // UTF-8 无 BOM：文件头不能是 EF BB BF
            var bytes = File.ReadAllBytes(path);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            Assert.Equal(contents, new UTF8Encoding(false).GetString(bytes));
        }

        [Fact]
        public void TryWriteAllText_ExistingFile_OverwritesContent()
        {
            var path = Path.Combine(_dir, "state.json");
            File.WriteAllText(path, "旧内容");

            var success = AtomicFile.TryWriteAllText(path, "新内容", out var error);

            Assert.True(success);
            Assert.Null(error);
            Assert.Equal("新内容", File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Fact]
        public void TryWriteAllText_TargetIsDirectory_ReturnsFalseAndCleansTemp()
        {
            var targetDirectory = Path.Combine(_dir, "作为目录的目标");
            Directory.CreateDirectory(targetDirectory);

            var success = AtomicFile.TryWriteAllText(targetDirectory, "内容", out var error);

            Assert.False(success);
            Assert.NotNull(error);
            Assert.True(Directory.Exists(targetDirectory));
            Assert.False(File.Exists(targetDirectory + ".tmp"));
        }

        [Fact]
        public void TryWriteAllText_MissingDirectory_ReturnsFalseWithoutThrow()
        {
            var path = Path.Combine(_dir, "不存在的子目录", "state.json");

            var success = AtomicFile.TryWriteAllText(path, "内容", out var error);

            Assert.False(success);
            Assert.NotNull(error);
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Fact]
        public void TryWriteAllText_NoDiskFlush_StillWritesAndReplaces()
        {
            var path = Path.Combine(_dir, "state.json");
            File.WriteAllText(path, "旧内容");

            var success = AtomicFile.TryWriteAllText(path, "新内容", flushToDisk: false, out var error);

            Assert.True(success);
            Assert.Null(error);
            Assert.Equal("新内容", File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
    }
}

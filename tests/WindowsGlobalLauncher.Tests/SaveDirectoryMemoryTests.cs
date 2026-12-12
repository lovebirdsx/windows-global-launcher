using System;
using System.IO;
using CommandLauncher;
using Xunit;

namespace WindowsGlobalLauncher.Tests
{
    /// <summary>
    /// 保存目录记忆测试：只测三参数纯决策重载，不调用 <see cref="AppState.Instance"/>、
    /// 不碰真实保存目录；目录结构用临时目录隔离。
    /// </summary>
    public sealed class SaveDirectoryMemoryTests : IDisposable
    {
        private readonly string _dir;

        public SaveDirectoryMemoryTests()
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

        /// <summary>在临时根目录下建一个指定名字的真实目录，返回完整路径。</summary>
        private string NewDirectory(string name)
        {
            var path = Path.Combine(_dir, name);
            Directory.CreateDirectory(path);
            return path;
        }

        /// <summary>在临时根目录下建一个文件（用于验证「文件路径不算目录」）。</summary>
        private string NewFile(string name)
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllText(path, "test");
            return path;
        }

        [Fact]
        public void Resolve_AllCandidatesExist_PrefersLastDirectory()
        {
            var last = NewDirectory("last");
            var fallback = NewDirectory("fallback");
            var lastResort = NewDirectory("last-resort");

            var result = SaveDirectoryMemory.ResolveInitialDirectory(last, fallback, lastResort);

            Assert.Equal(last, result);
        }

        [Fact]
        public void Resolve_LastDirectoryMissing_FallsBackToFallback()
        {
            var fallback = NewDirectory("fallback");
            var lastResort = NewDirectory("last-resort");
            var missing = Path.Combine(_dir, "removed");

            var result = SaveDirectoryMemory.ResolveInitialDirectory(missing, fallback, lastResort);

            Assert.Equal(fallback, result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Resolve_LastDirectoryNullOrWhitespace_FallsBackToFallback(string? lastDirectory)
        {
            var fallback = NewDirectory("fallback");
            var lastResort = NewDirectory("last-resort");

            var result = SaveDirectoryMemory.ResolveInitialDirectory(lastDirectory, fallback, lastResort);

            Assert.Equal(fallback, result);
        }

        [Fact]
        public void Resolve_FallbackMissing_FallsBackToLastResort()
        {
            var lastResort = NewDirectory("last-resort");
            var missingLast = Path.Combine(_dir, "removed-last");
            var missingFallback = Path.Combine(_dir, "removed-fallback");

            var result = SaveDirectoryMemory.ResolveInitialDirectory(missingLast, missingFallback, lastResort);

            Assert.Equal(lastResort, result);
        }

        [Fact]
        public void Resolve_NoCandidateExists_ReturnsEmpty()
        {
            var missingLast = Path.Combine(_dir, "removed-last");
            var missingFallback = Path.Combine(_dir, "removed-fallback");
            var missingLastResort = Path.Combine(_dir, "removed-last-resort");

            var result = SaveDirectoryMemory.ResolveInitialDirectory(missingLast, missingFallback, missingLastResort);

            Assert.Equal("", result);
        }

        [Fact]
        public void Resolve_FilePathIsNotTreatedAsDirectory()
        {
            var file = NewFile("saved.png");
            var fallback = NewDirectory("fallback");

            // 最近目录传文件路径 → 跳过；回退目录存在则用它
            var result = SaveDirectoryMemory.ResolveInitialDirectory(file, fallback, _dir);
            Assert.Equal(fallback, result);

            // 三个候选全是文件路径（last resort 是真实目录，验证文件路径不被误判）
            var file2 = NewFile("saved.txt");
            var result2 = SaveDirectoryMemory.ResolveInitialDirectory(file, file2, _dir);
            Assert.Equal(_dir, result2);
        }

        [Fact]
        public void Resolve_AllCandidatesFilesOrMissing_ReturnsEmpty()
        {
            var file1 = NewFile("a.png");
            var file2 = NewFile("b.png");
            var missing = Path.Combine(_dir, "removed");

            var result = SaveDirectoryMemory.ResolveInitialDirectory(file1, file2, missing);

            Assert.Equal("", result);
        }
    }
}

using System;
using System.IO;
using System.Text;

namespace CommandLauncher
{
    /// <summary>
    /// 文本文件的原子写入：先写同目录临时文件并强制落盘，再替换目标文件。
    /// 用于 AppState.json 这类整文件覆写的偏好数据，避免崩溃/断电留下半截 JSON。
    /// </summary>
    internal static class AtomicFile
    {
        /// <summary>
        /// 以 UTF-8（无 BOM）原子写入文本文件。
        /// 任何一步失败都不抛异常：尽力删除临时文件，返回 false 并经 <paramref name="error"/> 带回异常。
        /// </summary>
        internal static bool TryWriteAllText(string path, string contents, out Exception? error)
        {
            return TryWriteAllText(path, contents, flushToDisk: true, out error);
        }

        /// <summary>
        /// 以 UTF-8（无 BOM）原子写入文本文件；<paramref name="flushToDisk"/> 为 false 时只刷到操作系统缓存，
        /// 用于命令执行统计这类高频、可容忍掉电丢失最后一条的数据。
        /// 任何一步失败都不抛异常：尽力删除临时文件，返回 false 并经 <paramref name="error"/> 带回异常。
        /// </summary>
        internal static bool TryWriteAllText(string path, string contents, bool flushToDisk, out Exception? error)
        {
            error = null;
            var tempPath = path + ".tmp";
            try
            {
                // 临时文件必须与目标同目录（同卷），rename 才能保持原子性
                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    writer.Write(contents);
                    writer.Flush();
                    // 偏好类数据先确保内容真正落到磁盘，再做目录项替换
                    if (flushToDisk)
                    {
                        stream.Flush(flushToDisk: true);
                    }
                }

                // 用 Move(overwrite) 而非 File.Replace：目标不存在时也能工作，且不保留 .bak
                File.Move(tempPath, path, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                error = ex;
                TryDelete(tempPath);
                return false;
            }
        }

        /// <summary>尽力删除临时文件；失败不覆盖调用方记录的原始错误。</summary>
        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 忽略清理失败（下次加载时还会做一次 best-effort 清理）
            }
        }
    }
}

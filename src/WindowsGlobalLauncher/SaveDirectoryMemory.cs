using System;
using System.IO;

namespace CommandLauncher
{
    /// <summary>
    /// 保存文件对话框的起始目录记忆：截图、贴图 PNG、贴图 TXT 三处保存入口
    /// 共用最近一次成功保存的目录；记忆的目录消失时按文件类型回退到系统文件夹，
    /// 再回退到应用数据目录。
    /// </summary>
    internal static class SaveDirectoryMemory
    {
        /// <summary>
        /// 解析保存对话框的初始目录：最近保存目录 → 指定特殊文件夹 → 应用数据目录。
        /// 都不可用时返回空串，调用方不要设置 InitialDirectory（交给系统对话框默认行为）。
        /// </summary>
        internal static string ResolveInitialDirectory(Environment.SpecialFolder fallbackFolder)
        {
            return ResolveInitialDirectory(
                AppState.Instance.GetLastSaveDirectory(),
                Environment.GetFolderPath(fallbackFolder),
                App.BaseDir);
        }

        /// <summary>
        /// 纯决策重载（便于单测）：只做目录存在性判断，不碰 AppState。
        /// 路径为空白或指向文件（而非目录）时视为不存在。
        /// </summary>
        internal static string ResolveInitialDirectory(string? lastDirectory, string? fallbackDirectory, string lastResortDirectory)
        {
            if (IsExistingDirectory(lastDirectory))
                return lastDirectory!;
            if (IsExistingDirectory(fallbackDirectory))
                return fallbackDirectory!;
            if (IsExistingDirectory(lastResortDirectory))
                return lastResortDirectory;
            return "";
        }

        /// <summary>
        /// 记录刚保存成功的文件所在目录，供下次保存时作为初始目录。
        /// 文件此时已经保存成功，记忆失败不能误报成保存失败，故绝不抛出、只记 WARN。
        /// </summary>
        internal static void Remember(string savedFilePath)
        {
            try
            {
                var directory = Path.GetDirectoryName(savedFilePath);
                if (string.IsNullOrWhiteSpace(directory))
                    return;

                // 规范化，保证与用户手动选择后在 AppState 里保存的字符串口径一致
                directory = Path.GetFullPath(directory);

                // Windows 路径大小写不敏感，大小写差异不算变化（SetLastSaveDirectory 内部同口径）
                if (string.Equals(AppState.Instance.GetLastSaveDirectory(), directory, StringComparison.OrdinalIgnoreCase))
                    return;

                AppState.Instance.SetLastSaveDirectory(directory);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"记录最近保存目录失败: {ex.Message}");
            }
        }

        /// <summary>路径非空白且确实是已存在的目录。</summary>
        private static bool IsExistingDirectory(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            try
            {
                return Directory.Exists(path);
            }
            catch
            {
                // 非法路径等极端情况按不存在处理，与本方法的决策语义一致
                return false;
            }
        }
    }
}

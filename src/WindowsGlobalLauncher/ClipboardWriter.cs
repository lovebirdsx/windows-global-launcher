using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace CommandLauncher
{
    /// <summary>
    /// 统一的剪贴板写入入口，**仓库内所有剪贴板写入必须经由本类**，禁止直接用
    /// <c>Clipboard.SetText</c>/<c>Clipboard.SetImage</c>。
    /// 它们固定走 <c>SetDataObject(data, copy: true)</c> 并立刻同步 Flush：OleSetClipboard 触发剪贴板
    /// 更新通知后，剪贴板监听程序（实测搜狗输入法 CrossDeviceClipboardMonitorWindow）会抢先
    /// OpenClipboard 读取内容，与本进程同步 Flush 的 OpenClipboard 互锁约 1 秒并抛
    /// CLIPBRD_E_CANT_OPEN；重试同步 Flush 仍会再次触发同样的互锁，且阻塞 UI 线程期间延迟渲染请求
    /// 无法响应（表现为点「复制」界面卡 ~3 秒且仍失败）。
    /// 本类改用 <c>SetDataObject(data, copy: false)</c> 延迟渲染：只登记数据立即返回，数据由本进程
    /// UI 线程消息泵响应；launcher 常驻后台，生命周期覆盖目标窗口粘贴。
    /// 仅可从 UI（STA）线程调用；延迟渲染的数据在进程退出时未 Flush 会丢失（已接受的取舍）。
    /// </summary>
    internal static class ClipboardWriter
    {
        internal const int RetryCount = 3;
        private const int RetryDelayMs = 50;

        /// <summary>写文本到剪贴板（延迟渲染 + 被占用重试）。最终失败向上抛 ExternalException。</summary>
        public static void SetText(string text)
        {
            var data = new DataObject();
            data.SetText(text);
            SetDataObject(data);
        }

        /// <summary>写图片到剪贴板（延迟渲染 + 被占用重试）。image 须为冻结的 BitmapSource。</summary>
        public static void SetImage(BitmapSource image)
        {
            var data = new DataObject();
            data.SetImage(image);
            SetDataObject(data);
        }

        /// <summary>延迟渲染写入 DataObject（copy:false）+ 被占用重试，最终失败向上抛 ExternalException。</summary>
        public static void SetDataObject(DataObject data) =>
            WriteWithRetry(() => Clipboard.SetDataObject(data, false));

        /// <summary>
        /// 带重试地写剪贴板：被占用（ExternalException）时间隔重试，仍失败则向上抛。
        /// 参数可注入供单测验证，生产调用使用默认值（与仓库其它剪贴板写入一致：3 次 / 50ms）。
        /// </summary>
        internal static void WriteWithRetry(
            Action write,
            int retryCount = RetryCount,
            int retryDelayMs = RetryDelayMs)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    write();
                    return;
                }
                catch (ExternalException ex) when (attempt < retryCount)
                {
                    Logger.LogWarning($"写入剪贴板被占用，{retryDelayMs}ms 后重试（第 {attempt + 1}/{retryCount} 次）: {ex.Message}");
                    Thread.Sleep(retryDelayMs);
                }
            }
        }
    }
}

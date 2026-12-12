using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace CommandLauncher
{
    /// <summary>
    /// 短命窗口（快捷键设置 / OCR 结果 / 更新提示）的尺寸与位置记忆。
    /// <para>
    /// 几何以 DIP 持久化在 <see cref="AppState"/>。构造期只写 DIP 的 Left/Top/Width/Height，
    /// 不做屏幕工作区换算（HWND 就绪前 DPI 不可信）；真正的可见性钳制放到 Loaded 之后，
    /// 用真实 DPI 修正构造期偏差与显示器变化。
    /// </para>
    /// </summary>
    internal static class WindowPlacementStore
    {
        public const string HotkeySettingsKey = "HotkeySettings";
        public const string OcrResultKey = "OcrResult";
        public const string UpdateKey = "Update";

        /// <summary>
        /// 构造期尝试恢复上次几何。无记录或记录无效时返回 false，且<b>不改动</b>
        /// <see cref="Window.WindowStartupLocation"/>，保留各窗口原有的 CenterScreen/鼠标屏居中行为。
        /// </summary>
        internal static bool TryRestoreInitial(Window window, string key)
        {
            try
            {
                var saved = AppState.Instance.GetWindowPlacement(key);
                if (saved is null || !IsValid(saved))
                {
                    return false;
                }

                // 必须在写 Left/Top 之前切到 Manual，否则 CenterScreen 会在 Show 时覆盖恢复值
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = saved.Left;
                window.Top = saved.Top;
                window.Width = Math.Max(saved.Width, window.MinWidth);
                window.Height = Math.Max(saved.Height, window.MinHeight);

                // 先恢复普通态几何再置最大化，保证用户取消最大化后仍回到上次的普通尺寸
                if (saved.IsMaximized)
                {
                    window.WindowState = WindowState.Maximized;
                }

                return true;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"恢复窗口位置失败（{key}）: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Loaded 后把窗口钳制到可见工作区：修正构造期 DPI 估计偏差，以及保存后显示器被拔掉/改布局的情况。
        /// 仅处理 Normal 状态；最大化/最小化交给窗口自身恢复。
        /// </summary>
        internal static void ClampToVisibleWorkArea(Window window)
        {
            try
            {
                // 最小化时没有可用的可见几何；最大化时用 RestoreBounds 钳制「还原矩形」，
                // 否则拔掉副屏后取消最大化会回到已不存在的屏幕坐标。
                var isMaximized = window.WindowState == WindowState.Maximized;
                if (window.WindowState != WindowState.Normal && !isMaximized)
                {
                    return;
                }

                var bounds = isMaximized
                    ? window.RestoreBounds
                    : new Rect(window.Left, window.Top, window.Width, window.Height);
                if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
                {
                    return;
                }

                // Screen 的工作区是物理像素，按本窗口 DPI 换算为 DIP（与 MainWindow.CenterWindowOnCurrentScreen、
                // OcrResultWindow.CenterWindowOnCurrentScreen、PinWindow.ClampOutsideToNearestScreen 同一约定）
                var dpi = VisualTreeHelper.GetDpi(window);
                var screens = System.Windows.Forms.Screen.AllScreens;

                var workAreas = new List<Rect>(screens.Length);
                foreach (var screen in screens)
                {
                    workAreas.Add(ToDipWorkArea(screen.WorkingArea, dpi.DpiScaleX, dpi.DpiScaleY));
                }

                var primaryScreen = System.Windows.Forms.Screen.PrimaryScreen
                    ?? (screens.Length > 0 ? screens[0] : null);
                Rect? primaryWorkArea = primaryScreen is null
                    ? null
                    : ToDipWorkArea(primaryScreen.WorkingArea, dpi.DpiScaleX, dpi.DpiScaleY);

                // 极罕见（无屏幕信息）时退化为 SystemParameters.WorkArea（已是 DIP）
                primaryWorkArea ??= SystemParameters.WorkArea;

                var resolved = WindowGeometry.Resolve(
                    new WindowPlacement
                    {
                        Left = bounds.Left,
                        Top = bounds.Top,
                        Width = bounds.Width,
                        Height = bounds.Height,
                        IsMaximized = false
                    },
                    bounds.Width,
                    bounds.Height,
                    window.MinWidth,
                    window.MinHeight,
                    primaryWorkArea.Value,
                    workAreas);

                // 最大化窗口的 Left/Top/Width/Height 是最大化后的值，不能直接写；
                // 先回到 Normal 把钳制后的还原矩形写回，再恢复最大化，保证取消最大化后仍可见。
                if (isMaximized)
                {
                    window.WindowState = WindowState.Normal;
                }

                window.Left = resolved.Left;
                window.Top = resolved.Top;
                window.Width = resolved.Width;
                window.Height = resolved.Height;

                if (isMaximized)
                {
                    window.WindowState = WindowState.Maximized;
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"钳制窗口到可见工作区失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 关窗前保存几何。Normal 用当前矩形；最大化/最小化用 <see cref="Window.RestoreBounds"/>
        /// （普通态矩形，DIP）。最小化不持久化最大化状态，恢复后按普通窗口显示。
        /// </summary>
        internal static void Save(Window window, string key)
        {
            try
            {
                Rect bounds = window.WindowState == WindowState.Normal
                    ? new Rect(window.Left, window.Top, window.Width, window.Height)
                    : window.RestoreBounds;

                if (bounds.IsEmpty
                    || !IsFinite(bounds.Left) || !IsFinite(bounds.Top)
                    || !IsFinite(bounds.Width) || !IsFinite(bounds.Height)
                    || bounds.Width <= 0 || bounds.Height <= 0)
                {
                    return;
                }

                AppState.Instance.SetWindowPlacement(key, new WindowPlacement
                {
                    Left = bounds.Left,
                    Top = bounds.Top,
                    Width = bounds.Width,
                    Height = bounds.Height,
                    IsMaximized = window.WindowState == WindowState.Maximized
                });
            }
            catch (Exception ex)
            {
                // 关窗路径：位置写盘失败只记 WARN，绝不能阻断关闭
                Logger.LogWarning($"保存窗口位置失败（{key}）: {ex.Message}");
            }
        }

        /// <summary>物理像素工作区 → DIP（PerMonitorV2 语义：物理 ÷ 窗口 DPI）。</summary>
        private static Rect ToDipWorkArea(System.Drawing.Rectangle area, double dpiScaleX, double dpiScaleY)
        {
            return new Rect(
                area.Left / dpiScaleX,
                area.Top / dpiScaleY,
                area.Width / dpiScaleX,
                area.Height / dpiScaleY);
        }

        /// <summary>保存值是否可用：坐标有限、宽高为正且有限。</summary>
        private static bool IsValid(WindowPlacement placement)
        {
            return IsFinite(placement.Left)
                && IsFinite(placement.Top)
                && IsFinite(placement.Width)
                && IsFinite(placement.Height)
                && placement.Width > 0
                && placement.Height > 0;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}

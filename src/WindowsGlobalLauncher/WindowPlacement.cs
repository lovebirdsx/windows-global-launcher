using System;
using System.Collections.Generic;
using System.Windows;

namespace CommandLauncher
{
    /// <summary>窗口尺寸/位置（DIP），由 <see cref="AppState"/> 持久化；record 值相等便于跳过无变化写盘。</summary>
    public sealed record WindowPlacement
    {
        public double Left { get; init; }
        public double Top { get; init; }
        public double Width { get; init; }
        public double Height { get; init; }
        public bool IsMaximized { get; init; }
    }

    /// <summary>
    /// 窗口几何的纯计算逻辑：把持久化的位置解析为「当前屏幕布局下完整可见」的位置。
    /// 不依赖 Window/AppState/Screen，直接单测。
    /// </summary>
    internal static class WindowGeometry
    {
        /// <summary>
        /// 解析保存的窗口位置。
        /// <list type="bullet">
        /// <item>无记录或数值无效（NaN/Infinity/非正尺寸）→ 默认尺寸在主屏工作区居中；</item>
        /// <item>有记录且与某工作区相交 → 取交集面积最大的工作区，尺寸钳到 [Min, max(工作区, Min)]，
        ///       位置钳到该工作区内完整可见（窗口比工作区大时贴左上），保留最大化状态；</item>
        /// <item>无任何交集（显示器被拔掉/整体越界）→ 保存尺寸钳制后在主屏居中，并丢弃最大化状态。</item>
        /// </list>
        /// </summary>
        internal static WindowPlacement Resolve(
            WindowPlacement? saved,
            double defaultWidth,
            double defaultHeight,
            double minWidth,
            double minHeight,
            Rect primaryWorkArea,
            IReadOnlyList<Rect> workAreas)
        {
            var minW = SanitizeMinimum(minWidth);
            var minH = SanitizeMinimum(minHeight);
            var primary = SanitizePrimary(primaryWorkArea, defaultWidth, defaultHeight, minW, minH);

            if (saved is null || !IsValid(saved))
            {
                return CenterInPrimary(defaultWidth, defaultHeight, minW, minH, primary);
            }

            var savedRect = new Rect(saved.Left, saved.Top, saved.Width, saved.Height);
            Rect? bestWorkArea = null;
            var bestIntersection = 0.0;
            foreach (var workArea in EnumerateWorkAreas(workAreas, primary))
            {
                var intersection = IntersectionArea(savedRect, workArea);
                if (intersection > bestIntersection)
                {
                    bestIntersection = intersection;
                    bestWorkArea = workArea;
                }
            }

            if (bestWorkArea is null)
            {
                // 不是「保存位置不对」，而是那块屏幕没了：尺寸保留，位置回主屏，最大化不再成立
                return CenterInPrimary(saved.Width, saved.Height, minW, minH, primary);
            }

            var work = bestWorkArea.Value;
            var width = ClampSize(saved.Width, minW, work.Width);
            var height = ClampSize(saved.Height, minH, work.Height);

            // 窗口比工作区大（仅当 Min 大于工作区）时二者回落到工作区左上角，允许溢出但不缩到不可用
            var maxLeft = Math.Max(work.Left, work.Right - width);
            var maxTop = Math.Max(work.Top, work.Bottom - height);

            return new WindowPlacement
            {
                Left = Math.Clamp(saved.Left, work.Left, maxLeft),
                Top = Math.Clamp(saved.Top, work.Top, maxTop),
                Width = width,
                Height = height,
                IsMaximized = saved.IsMaximized
            };
        }

        /// <summary>保存值是否可用：坐标有限、宽高为正且有限。</summary>
        private static bool IsValid(WindowPlacement saved)
        {
            return IsFinite(saved.Left)
                && IsFinite(saved.Top)
                && IsFinite(saved.Width)
                && IsFinite(saved.Height)
                && saved.Width > 0
                && saved.Height > 0;
        }

        /// <summary>工作区是否可用（过滤 Rect.Empty 与 NaN/Infinity/非正尺寸）。</summary>
        private static bool IsValid(Rect rect)
        {
            return !rect.IsEmpty
                && IsFinite(rect.X)
                && IsFinite(rect.Y)
                && IsFinite(rect.Width)
                && IsFinite(rect.Height)
                && rect.Width > 0
                && rect.Height > 0;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        /// <summary>最小尺寸本身也做防御：NaN/Infinity/负值按 0 处理。</summary>
        private static double SanitizeMinimum(double value)
        {
            return IsFinite(value) && value > 0 ? value : 0;
        }

        /// <summary>主屏工作区无效时退化为「原点 + 默认尺寸」，保证后续计算仍有可用的数值。</summary>
        private static Rect SanitizePrimary(Rect primaryWorkArea, double defaultWidth, double defaultHeight, double minWidth, double minHeight)
        {
            if (IsValid(primaryWorkArea))
            {
                return primaryWorkArea;
            }

            var width = Math.Max(NormalizeLength(defaultWidth, minWidth), 1);
            var height = Math.Max(NormalizeLength(defaultHeight, minHeight), 1);
            return new Rect(0, 0, width, height);
        }

        /// <summary>把任意长度规范为有限正数，并且不低于 Min。</summary>
        private static double NormalizeLength(double value, double minimum)
        {
            if (!IsFinite(value) || value <= 0)
            {
                value = 1;
            }
            return Math.Max(value, minimum);
        }

        private static double NormalizeSize(double value, double minimum, double workAreaLength)
        {
            var size = NormalizeLength(value, minimum);
            // 超过工作区时缩到工作区，但绝不低于 Min
            return Math.Clamp(size, minimum, Math.Max(workAreaLength, minimum));
        }

        /// <summary>默认尺寸在主屏工作区居中（尺寸超过工作区时先钳制）。</summary>
        private static WindowPlacement CenterInPrimary(double width, double height, double minWidth, double minHeight, Rect primary)
        {
            var normalizedWidth = NormalizeSize(width, minWidth, primary.Width);
            var normalizedHeight = NormalizeSize(height, minHeight, primary.Height);
            return new WindowPlacement
            {
                Left = primary.Left + (primary.Width - normalizedWidth) / 2,
                Top = primary.Top + (primary.Height - normalizedHeight) / 2,
                Width = normalizedWidth,
                Height = normalizedHeight,
                IsMaximized = false
            };
        }

        /// <summary>尺寸钳到 [Min, max(工作区, Min)]。</summary>
        private static double ClampSize(double value, double minimum, double workAreaLength)
        {
            return Math.Clamp(value, minimum, Math.Max(workAreaLength, minimum));
        }

        /// <summary>只遍历有效工作区；列表为空（或全部无效）时退回主屏，避免无处钳制。</summary>
        private static IEnumerable<Rect> EnumerateWorkAreas(IReadOnlyList<Rect>? workAreas, Rect primary)
        {
            var hasValidWorkArea = false;
            if (workAreas is not null)
            {
                foreach (var workArea in workAreas)
                {
                    if (!IsValid(workArea))
                    {
                        continue;
                    }

                    hasValidWorkArea = true;
                    yield return workArea;
                }
            }

            if (!hasValidWorkArea)
            {
                yield return primary;
            }
        }

        /// <summary>两块矩形的交集面积；不相交（含仅贴边）为 0。</summary>
        private static double IntersectionArea(Rect a, Rect b)
        {
            var width = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
            var height = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
            if (width <= 0 || height <= 0)
            {
                return 0;
            }
            return width * height;
        }
    }
}

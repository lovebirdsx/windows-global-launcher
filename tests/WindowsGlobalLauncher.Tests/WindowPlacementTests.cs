using System;
using System.Collections.Generic;
using System.Windows;
using CommandLauncher;
using Xunit;

namespace WindowsGlobalLauncher.Tests
{
    /// <summary>
    /// 窗口几何解析（<see cref="WindowGeometry.Resolve"/>）纯函数测试：
    /// 使用 <see cref="Rect"/> 模拟工作区，不创建 Window、不碰 AppState。
    /// </summary>
    public sealed class WindowPlacementTests
    {
        // 主屏 1920×1040（已扣除任务栏），副屏在主屏左侧、同样尺寸
        private static readonly Rect Primary = new(0, 0, 1920, 1040);
        private static readonly Rect Secondary = new(-1920, 0, 1920, 1040);
        private static readonly Rect[] PrimaryOnly = [Primary];

        private static WindowPlacement Saved(double left, double top, double width, double height, bool maximized = false)
            => new()
            {
                Left = left,
                Top = top,
                Width = width,
                Height = height,
                IsMaximized = maximized,
            };

        private static WindowPlacement Resolve(
            WindowPlacement? saved,
            double defaultWidth = 800,
            double defaultHeight = 600,
            double minWidth = 400,
            double minHeight = 300,
            Rect? primary = null,
            IReadOnlyList<Rect>? workAreas = null)
        {
            return WindowGeometry.Resolve(
                saved,
                defaultWidth,
                defaultHeight,
                minWidth,
                minHeight,
                primary ?? Primary,
                workAreas ?? PrimaryOnly);
        }

        [Fact]
        public void Resolve_NoSavedPlacement_CentersDefaultSizeOnPrimary()
        {
            // (1920 - 800) / 2 = 560，(1040 - 600) / 2 = 220
            var resolved = Resolve(null);

            Assert.Equal(560, resolved.Left);
            Assert.Equal(220, resolved.Top);
            Assert.Equal(800, resolved.Width);
            Assert.Equal(600, resolved.Height);
            Assert.False(resolved.IsMaximized);
        }

        [Fact]
        public void Resolve_FullyVisiblePlacement_KeepsPositionAndMaximized()
        {
            var saved = Saved(100, 120, 800, 600, maximized: true);

            var resolved = Resolve(saved);

            Assert.Equal(saved, resolved);
        }

        [Fact]
        public void Resolve_OverflowRightAndBottom_ClampsFullyInsideWorkArea()
        {
            // 1920 - 800 = 1120，1040 - 600 = 440
            var resolved = Resolve(Saved(1500, 900, 800, 600));

            Assert.Equal(1120, resolved.Left);
            Assert.Equal(440, resolved.Top);
            Assert.Equal(800, resolved.Width);
            Assert.Equal(600, resolved.Height);
        }

        [Fact]
        public void Resolve_NoIntersection_CentersOnPrimaryAndDropsMaximized()
        {
            // 保存位置在那块已被拔掉的屏幕上：尺寸保留，居中到主屏，最大化不再成立
            var resolved = Resolve(Saved(5000, 5000, 800, 600, maximized: true));

            Assert.Equal(560, resolved.Left);
            Assert.Equal(220, resolved.Top);
            Assert.Equal(800, resolved.Width);
            Assert.Equal(600, resolved.Height);
            Assert.False(resolved.IsMaximized);
        }

        [Fact]
        public void Resolve_SavedLargerThanWorkArea_ClampsToWorkArea()
        {
            var resolved = Resolve(Saved(0, 0, 3000, 2000));

            Assert.Equal(0, resolved.Left);
            Assert.Equal(0, resolved.Top);
            Assert.Equal(1920, resolved.Width);
            Assert.Equal(1040, resolved.Height);
        }

        [Fact]
        public void Resolve_SavedSmallerThanMinimum_RaisesToMinimum()
        {
            var resolved = Resolve(Saved(10, 20, 100, 80), minWidth: 600, minHeight: 400);

            Assert.Equal(10, resolved.Left);
            Assert.Equal(20, resolved.Top);
            Assert.Equal(600, resolved.Width);
            Assert.Equal(400, resolved.Height);
        }

        [Fact]
        public void Resolve_WorkAreaSmallerThanMinimum_KeepsMinimumAlignedTopLeft()
        {
            var smallWorkArea = new Rect(0, 0, 500, 300);

            var resolved = Resolve(
                Saved(0, 0, 100, 100),
                minWidth: 600,
                minHeight: 400,
                primary: smallWorkArea,
                workAreas: [smallWorkArea]);

            // 窗口不可能缩到 Min 以下，只能贴工作区左上并允许溢出
            Assert.Equal(0, resolved.Left);
            Assert.Equal(0, resolved.Top);
            Assert.Equal(600, resolved.Width);
            Assert.Equal(400, resolved.Height);
        }

        [Fact]
        public void Resolve_MultipleWorkAreas_PicksLargestIntersection()
        {
            // 横跨两块屏：主屏交集 100px 宽，副屏交集 700px 宽 → 选副屏；
            // 选副屏后右边越界 100px，左移钳到 -800（若误选主屏则左边会被钳到 0）。
            var resolved = Resolve(
                Saved(-700, 100, 800, 600),
                workAreas: [Primary, Secondary]);

            Assert.Equal(-800, resolved.Left);
            Assert.Equal(100, resolved.Top);
            Assert.Equal(800, resolved.Width);
        }

        [Fact]
        public void Resolve_NegativeCoordinatesOnSecondaryScreen_AreKept()
        {
            var resolved = Resolve(
                Saved(-1500, 200, 800, 600),
                workAreas: [Primary, Secondary]);

            Assert.Equal(-1500, resolved.Left);
            Assert.Equal(200, resolved.Top);
            Assert.Equal(800, resolved.Width);
            Assert.Equal(600, resolved.Height);
        }

        [Fact]
        public void Resolve_NonFiniteOrNonPositivePlacement_FallsBackToDefaultCentered()
        {
            var invalidPlacements = new[]
            {
                Saved(double.NaN, 0, 800, 600),
                Saved(0, double.PositiveInfinity, 800, 600),
                Saved(double.NegativeInfinity, 0, 800, 600),
                Saved(0, 0, double.NaN, 600),
                Saved(0, 0, double.PositiveInfinity, 600),
                Saved(0, 0, 0, 600),
                Saved(0, 0, -800, 600),
                Saved(0, 0, 800, 0),
                Saved(0, 0, 800, -600),
                Saved(0, 0, 800, double.NaN),
            };

            foreach (var saved in invalidPlacements)
            {
                var resolved = Resolve(saved, defaultWidth: 800, defaultHeight: 600);

                Assert.Equal(560, resolved.Left);
                Assert.Equal(220, resolved.Top);
                Assert.Equal(800, resolved.Width);
                Assert.Equal(600, resolved.Height);
                Assert.False(resolved.IsMaximized);
            }
        }

        [Fact]
        public void Resolve_EmptyWorkAreaList_OutsideSavedPlacement_CentersOnPrimary()
        {
            var resolved = Resolve(
                Saved(5000, 0, 800, 600, maximized: true),
                workAreas: Array.Empty<Rect>());

            Assert.Equal(560, resolved.Left);
            Assert.Equal(220, resolved.Top);
            Assert.False(resolved.IsMaximized);
        }

        [Fact]
        public void Resolve_EmptyWorkAreaList_VisibleSavedPlacement_KeepsPosition()
        {
            // 工作区列表为空时退回主屏，而不是无脑居中
            var resolved = Resolve(
                Saved(100, 120, 800, 600),
                workAreas: Array.Empty<Rect>());

            Assert.Equal(100, resolved.Left);
            Assert.Equal(120, resolved.Top);
        }

        [Fact]
        public void Resolve_InvalidWorkAreaEntries_AreIgnored()
        {
            var invalidWorkArea = new Rect(double.NaN, 0, 1920, 1040);

            var resolved = Resolve(
                Saved(100, 120, 800, 600),
                workAreas: [invalidWorkArea, Primary]);

            Assert.Equal(100, resolved.Left);
            Assert.Equal(120, resolved.Top);
        }

        [Fact]
        public void Resolve_EmptyPrimaryAndNoWorkAreas_ReturnsFiniteSanePlacement()
        {
            var resolved = Resolve(
                null,
                defaultWidth: 800,
                defaultHeight: 600,
                primary: Rect.Empty,
                workAreas: Array.Empty<Rect>());

            Assert.True(double.IsFinite(resolved.Left));
            Assert.True(double.IsFinite(resolved.Top));
            Assert.Equal(800, resolved.Width);
            Assert.Equal(600, resolved.Height);
            Assert.False(resolved.IsMaximized);
        }

        [Fact]
        public void Resolve_DefaultSizeLargerThanWorkArea_ClampsToWorkArea()
        {
            var resolved = Resolve(null, defaultWidth: 3000, defaultHeight: 2000);

            Assert.Equal(0, resolved.Left);
            Assert.Equal(0, resolved.Top);
            Assert.Equal(1920, resolved.Width);
            Assert.Equal(1040, resolved.Height);
        }
    }
}

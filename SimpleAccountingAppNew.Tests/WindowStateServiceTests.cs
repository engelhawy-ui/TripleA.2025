using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// توريث حالة النافذة الرئيسية عبر التنقل (v02.14.00): منطق نقي
    /// بلا نوافذ WPF فعلية — مكبّرة→مكبّرة، عادية→نفس الحجم/الموضع،
    /// والحوار لا يرث ولا يُمرَّر للمساعد.
    /// </summary>
    public class WindowStateServiceTests
    {
        private static readonly WindowBounds Restore = new(100, 80, 1400, 850);
        private static readonly WindowBounds Screen = new(0, 0, 1920, 1040);

        [Fact]
        public void Maximized_CapturesMaximized_WithRestoreBounds()
        {
            // حدود الشاشة الكاملة الحالية ليست حدود الاستعادة
            WindowPlacement placement = WindowPlacementLogic.Capture(
                isMaximized: true, isMinimized: false,
                currentBounds: new WindowBounds(0, 0, 1920, 1040),
                restoreBounds: Restore);

            Assert.True(placement.IsMaximized);
            Assert.Equal(Restore, placement.RestoreBounds);
        }

        [Fact]
        public void Maximized_WithoutValidRestore_StillMaximized()
        {
            WindowPlacement placement = WindowPlacementLogic.Capture(
                isMaximized: true, isMinimized: false,
                currentBounds: new WindowBounds(0, 0, 1920, 1040),
                restoreBounds: new WindowBounds(0, 0, 0, 0));

            Assert.True(placement.IsMaximized);
            Assert.Null(placement.RestoreBounds);
        }

        [Fact]
        public void Normal_CapturesSameSizeAndPosition()
        {
            WindowPlacement placement = WindowPlacementLogic.Capture(
                isMaximized: false, isMinimized: false,
                currentBounds: Restore,
                restoreBounds: new WindowBounds(0, 0, 800, 600));

            Assert.False(placement.IsMaximized);
            Assert.Equal(Restore, placement.RestoreBounds);
        }

        [Fact]
        public void Minimized_FallsBackToRestoreBounds_NotOffscreenBounds()
        {
            WindowPlacement placement = WindowPlacementLogic.Capture(
                isMaximized: false, isMinimized: true,
                currentBounds: new WindowBounds(-32000, -32000, 160, 28),
                restoreBounds: Restore);

            Assert.False(placement.IsMaximized);
            Assert.Equal(Restore, placement.RestoreBounds);
        }

        [Fact]
        public void Clamp_KeepsBoundsInsideScreen()
        {
            // نافذة على شاشة ثانية فُصلت: تُسحب داخل الشاشة الحالية
            WindowBounds clamped = WindowPlacementLogic.ClampToArea(
                new WindowBounds(2500, 900, 1400, 850), Screen, 0, 0);

            Assert.Equal(1920 - 1400, clamped.Left);
            Assert.Equal(1040 - 850, clamped.Top);
            Assert.Equal(1400, clamped.Width);
            Assert.Equal(850, clamped.Height);
        }

        [Fact]
        public void Clamp_ShrinksOversized_AndRespectsDestinationMinimums()
        {
            WindowBounds clamped = WindowPlacementLogic.ClampToArea(
                new WindowBounds(0, 0, 3000, 2000), Screen,
                minWidth: 1000, minHeight: 600);

            Assert.Equal(1920, clamped.Width);
            Assert.Equal(1040, clamped.Height);

            WindowBounds raised = WindowPlacementLogic.ClampToArea(
                new WindowBounds(10, 10, 700, 500), Screen,
                minWidth: 1000, minHeight: 600);

            Assert.Equal(1000, raised.Width);
            Assert.Equal(600, raised.Height);
            Assert.Equal(10, raised.Left);
            Assert.Equal(10, raised.Top);
        }

        [Fact]
        public void Clamp_SecondMonitorPosition_SurvivesVirtualScreenArea()
        {
            // منطقة كل الشاشات: موضع على الشاشة الثانية لا يُسحب للأولى
            var virtualScreen = new WindowBounds(-1920, 0, 3840, 1040);
            var onSecond = new WindowBounds(-1500, 100, 1400, 850);

            WindowBounds clamped = WindowPlacementLogic.ClampToArea(
                onSecond, virtualScreen, 0, 0);

            Assert.Equal(onSecond, clamped);
        }

        [Theory]
        // صفحة رئيسية بلا مالك وقابلة لتغيير الحجم: ترث
        [InlineData(true, false, true, true)]
        // حوار مملوك — حتى من نوع صفحة رئيسية — لا يرث
        [InlineData(true, true, true, false)]
        // ثابت الحجم (دخول/رسالة) لا يرث
        [InlineData(true, false, false, false)]
        // نوع غير رئيسي (حوار اختيار/رسائل) لا يرث أصلًا
        [InlineData(false, false, true, false)]
        [InlineData(false, true, false, false)]
        public void ShouldInherit_MainPagesOnly_NeverDialogs(
            bool isMainPageType, bool hasOwner, bool canResize, bool expected)
        {
            Assert.Equal(expected,
                WindowPlacementLogic.ShouldInherit(isMainPageType, hasOwner, canResize));
        }

        [Fact]
        public void FromSettings_NothingSaved_ReturnsNull()
        {
            // ملف إعدادات قديم بلا حقول النافذة: لا حالة، أحجام XAML كما هي
            Assert.Null(WindowPlacementLogic.FromSettings(
                saved: false, maximized: false, 0, 0, 0, 0));
        }

        [Fact]
        public void FromSettings_SavedMaximized_RestoresMaximizedWithBounds()
        {
            WindowPlacement? placement = WindowPlacementLogic.FromSettings(
                saved: true, maximized: true, 100, 80, 1400, 850);

            Assert.NotNull(placement);
            Assert.True(placement.Value.IsMaximized);
            Assert.Equal(Restore, placement.Value.RestoreBounds);
        }

        [Fact]
        public void FromSettings_SavedNormal_RestoresSameBounds()
        {
            WindowPlacement? placement = WindowPlacementLogic.FromSettings(
                saved: true, maximized: false, 100, 80, 1400, 850);

            Assert.NotNull(placement);
            Assert.False(placement.Value.IsMaximized);
            Assert.Equal(Restore, placement.Value.RestoreBounds);
        }

        [Fact]
        public void FromSettings_CorruptBounds_KeepsStateDropsBounds()
        {
            WindowPlacement? placement = WindowPlacementLogic.FromSettings(
                saved: true, maximized: true, double.NaN, 0, -5, 0);

            Assert.NotNull(placement);
            Assert.True(placement.Value.IsMaximized);
            Assert.Null(placement.Value.RestoreBounds);
        }
    }
}

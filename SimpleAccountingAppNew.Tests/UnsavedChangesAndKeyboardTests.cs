using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات منطق بندي 8 و10: حارس التغييرات غير المحفوظة
    /// واختصارات لوحة المفاتيح — منطق نقي، بلا قاعدة بيانات ولا واجهة.
    /// </summary>
    public class UnsavedChangesGuardTests
    {
        [Fact]
        public void Tracker_IgnoresChangesBeforeArming_SoLoadingDoesNotPrompt()
        {
            var tracker = new DirtyTracker();
            tracker.MarkDirty(); // تعبئة حقول أثناء التحميل
            Assert.False(tracker.IsDirty);
            Assert.False(UnsavedChangesLogic.ShouldPrompt(
                tracker.IsDirty, leaveAlreadyApproved: false));
        }

        [Fact]
        public void Tracker_ArmedThenChanged_IsDirty_UntilCleanOrDisarmed()
        {
            var tracker = new DirtyTracker();
            tracker.Arm();
            Assert.False(tracker.IsDirty);

            tracker.MarkDirty();
            Assert.True(tracker.IsDirty);
            Assert.True(UnsavedChangesLogic.ShouldPrompt(
                tracker.IsDirty, leaveAlreadyApproved: false));

            tracker.MarkClean(); // بعد حفظ ناجح
            Assert.False(tracker.IsDirty);
            Assert.True(tracker.IsArmed);

            tracker.MarkDirty();
            tracker.Disarm(); // خروج من وضع التحرير/إلغاء
            Assert.False(tracker.IsDirty);
            tracker.MarkDirty();
            Assert.False(tracker.IsDirty);
        }

        [Fact]
        public void ShouldPrompt_FalseWhenLeaveAlreadyApproved()
        {
            Assert.False(UnsavedChangesLogic.ShouldPrompt(
                hasUnsavedChanges: true, leaveAlreadyApproved: true));
            Assert.False(UnsavedChangesLogic.ShouldPrompt(
                hasUnsavedChanges: false, leaveAlreadyApproved: false));
        }

        [Theory]
        [InlineData(UnsavedChangesChoice.Discard, false, true, true)]
        [InlineData(UnsavedChangesChoice.Discard, false, false, true)]
        [InlineData(UnsavedChangesChoice.Save, true, false, true)]
        [InlineData(UnsavedChangesChoice.Save, true, true, false)] // بقي متسخًا
        [InlineData(UnsavedChangesChoice.Save, false, true, false)] // فشل الحفظ
        [InlineData(UnsavedChangesChoice.Stay, true, false, false)]
        [InlineData(UnsavedChangesChoice.Stay, false, true, false)]
        public void AllowLeave_FollowsChoiceAndSaveOutcome(
            UnsavedChangesChoice choice, bool saveSucceeded,
            bool stillDirty, bool expected)
        {
            Assert.Equal(expected, UnsavedChangesLogic.AllowLeave(
                choice, saveSucceeded, stillDirty));
        }

        [Theory]
        [InlineData("PieceNumberSearch", true)]
        [InlineData("SearchBox", true)]
        [InlineData("MembershipFilterCombo", true)]
        [InlineData("خانة_بحث_القائمة", true)]
        [InlineData("فلتر_المشروع", true)]
        [InlineData("OwnerNameTextBox", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsSearchBox_ExcludesSearchFieldsFromDirtyTracking(
            string? name, bool expected)
        {
            Assert.Equal(expected, DirtyTracking.IsSearchBox(name));
        }
    }

    public class KeyboardShortcutLogicTests
    {
        private static ShortcutContext Dialog(
            bool multiline = false, bool button = false,
            bool combo = false, bool grid = false) =>
            new(IsMultilineTextBox: multiline,
                IsButtonFocused: button,
                IsComboBoxFocused: combo,
                IsDataGridFocused: grid,
                EnterSavesForm: true,
                IsDialog: true);

        private static ShortcutContext Page() =>
            new(false, false, false, false,
                EnterSavesForm: false, IsDialog: false);

        [Theory]
        [InlineData(ShortcutKey.K, ShortcutAction.GlobalSearch)]
        [InlineData(ShortcutKey.S, ShortcutAction.Save)]
        [InlineData(ShortcutKey.N, ShortcutAction.New)]
        [InlineData(ShortcutKey.F, ShortcutAction.FocusSearch)]
        [InlineData(ShortcutKey.P, ShortcutAction.Print)]
        public void CtrlShortcuts_ResolveFromAnyWindow(
            ShortcutKey key, ShortcutAction expected)
        {
            Assert.Equal(expected, KeyboardShortcutLogic.Resolve(
                key, ctrl: true, alt: false, Page()));
            Assert.Equal(expected, KeyboardShortcutLogic.Resolve(
                key, ctrl: true, alt: false, Dialog()));
        }

        [Fact]
        public void CtrlShortcuts_WorkInsideMultilineAndGrid()
        {
            // Ctrl+S داخل نص متعدد الأسطر أو جدول يبقى حفظًا
            Assert.Equal(ShortcutAction.Save, KeyboardShortcutLogic.Resolve(
                ShortcutKey.S, ctrl: true, alt: false, Dialog(multiline: true)));
            Assert.Equal(ShortcutAction.GlobalSearch, KeyboardShortcutLogic.Resolve(
                ShortcutKey.K, ctrl: true, alt: false, Dialog(grid: true)));
        }

        [Fact]
        public void AltCombinations_AreNotOurs()
        {
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.K, ctrl: true, alt: true, Page()));
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.S, ctrl: false, alt: true, Dialog()));
        }

        [Fact]
        public void Enter_SavesOnlyInAddEditDialogs()
        {
            Assert.Equal(ShortcutAction.Save, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Enter, ctrl: false, alt: false, Dialog()));
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Enter, ctrl: false, alt: false, Page()));
        }

        [Fact]
        public void Enter_IsNotStolenFromMultilineButtonComboOrGrid()
        {
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Enter, false, false, Dialog(multiline: true)));
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Enter, false, false, Dialog(button: true)));
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Enter, false, false, Dialog(combo: true)));
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Enter, false, false, Dialog(grid: true)));
        }

        [Fact]
        public void Escape_Cancels_ExceptInsideComboOrGrid()
        {
            Assert.Equal(ShortcutAction.Cancel, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Escape, false, false, Dialog()));
            Assert.Equal(ShortcutAction.Cancel, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Escape, false, false, Page()));
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Escape, false, false, Dialog(combo: true)));
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Escape, false, false, Dialog(grid: true)));
        }

        [Fact]
        public void PlainLetters_DoNothing()
        {
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.S, ctrl: false, alt: false, Dialog()));
            Assert.Equal(ShortcutAction.None, KeyboardShortcutLogic.Resolve(
                ShortcutKey.Other, ctrl: true, alt: false, Dialog()));
        }
    }
}

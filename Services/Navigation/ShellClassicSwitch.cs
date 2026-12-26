// ShellClassicSwitch.cs — منطق التبديل كلاسيكي ↔ Shell النقي (W1-wire).
//
// جلسة واحدة وصلاحيات واحدة: التبديل لا يمس CurrentUser ولا
// يسجّل خروجًا ولا يفتح نسخة ثانية من التطبيق. الترتيب ملزم:
// حارس تغييرات غير محفوظة مرة واحدة، ثم بناء الوجهة الجديدة،
// ثم إظهارها وإغلاق الحالية — فشل البناء أو إلغاء الحارس يبقي
// المستخدم حيث هو تمامًا. المنطق نقي بلا WPF ليُختبر ذهابًا
// وعودة مرتين على الأقل.
using System;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.Navigation
{
    /// <summary>شكل الواجهة الحالي.</summary>
    public enum ShellViewMode
    {
        Shell,
        Classic
    }

    /// <summary>نتيجة محاولة تبديل الشكل.</summary>
    public enum ShellSwitchOutcome
    {
        Switched,
        CancelledByUnsavedGuard,
        BuildFailed
    }

    public sealed record ShellSwitchResult(
        ShellSwitchOutcome Outcome,
        ShellViewMode Mode);

    /// <summary>
    /// آلة تبديل الشكل: من Shell إلى الكلاسيكي ومنه إليه،
    /// متكررة بلا تراكم نوافذ (المبدِّل يغلق الحالية بعد إظهار
    /// الجديدة دائمًا، ولا يبقي نسختين).
    /// </summary>
    public sealed class ShellClassicSwitch
    {
        public ShellClassicSwitch(ShellViewMode initial = ShellViewMode.Shell)
        {
            Mode = initial;
        }

        public ShellViewMode Mode { get; private set; }

        /// <param name="confirmLeaveCurrent">
        /// حارس التغييرات غير المحفوظة للوجهة الحالية، يُسأل مرة
        /// واحدة فقط في كل محاولة تبديل.
        /// </param>
        /// <param name="buildDestination">
        /// بناء نافذة الوجهة الجديدة دون إظهارها؛ رمي استثناء
        /// يعني بقاء الشكل الحالي كما هو.
        /// </param>
        /// <param name="showDestinationAndCloseCurrent">
        /// إظهار الجديدة ثم إغلاق الحالية (بهذا الترتيب).
        /// </param>
        public async Task<ShellSwitchResult> SwitchAsync(
            Func<Task<bool>> confirmLeaveCurrent,
            Func<object> buildDestination,
            Action<object> showDestinationAndCloseCurrent)
        {
            if (!await confirmLeaveCurrent())
                return new ShellSwitchResult(
                    ShellSwitchOutcome.CancelledByUnsavedGuard, Mode);

            object destination;
            try
            {
                destination = buildDestination();
            }
            catch (Exception)
            {
                // التفاصيل يسجلها الباني؛ الشكل الحالي لم يتغير
                return new ShellSwitchResult(
                    ShellSwitchOutcome.BuildFailed, Mode);
            }

            showDestinationAndCloseCurrent(destination);
            Mode = Mode == ShellViewMode.Shell
                ? ShellViewMode.Classic
                : ShellViewMode.Shell;
            return new ShellSwitchResult(
                ShellSwitchOutcome.Switched, Mode);
        }
    }
}

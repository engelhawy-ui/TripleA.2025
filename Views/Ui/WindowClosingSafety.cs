// WindowClosingSafety.cs
// سلامة الإغلاق مركزيًا: بلاغ متكرر «خطأ في البرنامج: تعذر إتمام
// عملية في الخلفية» بتفاصيل AggregateException غير ملاحظة وسببها
// InvalidOperationException: Cannot set Visibility to Visible or
// call Show, ShowDialog, Close, or WindowInteropHelper.EnsureHandle
// while a Window is closing — عند الخروج من صفحة العقود المهنية
// ومن صفحة متابعة المواقع. النمط عام: كل صفحة نافذة مستقلة،
// والتنقل WindowStateService.Navigate مهمة لا ينتظرها أحد
// (fire-and-forget من كل المستدعين)، فأي Show/Close يصطدم بنافذة
// في طريقها للإغلاق (نقر مزدوج، إغلاق أثناء انتظار حارس
// التغييرات، مغادرة قبل اكتمال تحميل) كان يتحول لاستثناء غير
// ملاحظ يظهر للمستخدم كخطأ برنامج رغم أن النتيجة المطلوبة —
// إغلاق النافذة — تحققت أصلًا.
//
// هنا التمييز الآمن الوحيد: هذا الاستثناء بعينه (رسالة WPF
// نفسها) غير مؤذٍ فيُسجَّل ولا يُعرض. أي استثناء آخر — ولو
// InvalidOperationException برسالة مختلفة، أو Aggregate يحوي
// غيره — يبقى خطأ حقيقيًا يُعرض كما كان، فلا تُخفى أخطاء.
using System.Windows;

// طبقة الواجهة (Views/Ui): محوّل WPF نقي — نُقل من Services/
// في موجة حدود الطبقات 2026-12-26. فضاء الاسم باقٍ كما هو
// مؤقتًا حتى لا تنكسر نقاط النداء؛ الحدّ بالمجلد لا بالاسم
// (docs/ARCHITECTURE-LAYERS.md).
namespace SimpleAccountingAppNew.Services
{
    /// <summary>منطق نقي بلا WPF لتمييز استثناء إغلاق النافذة غير المؤذي.</summary>
    public static class WindowClosingLogic
    {
        // نص رسالة WPF الثابت (Window.VerifyNotClosing) — التمييز
        // به وحده حتى لا يُبتلع أي InvalidOperationException آخر.
        private const string ClosingPhrase = "while a Window is closing";

        /// <summary>
        /// true فقط إن كان الاستثناء — أو كل ما داخل Aggregate —
        /// هو استثناء «النافذة تُغلق» نفسه. Aggregate مختلط
        /// (فيه خطأ حقيقي بجانبه) ليس غير مؤذٍ.
        /// </summary>
        public static bool IsBenignClosingException(Exception? ex)
        {
            if (ex == null)
                return false;
            if (ex is AggregateException aggregate)
            {
                var leaves = aggregate.Flatten().InnerExceptions;
                return leaves.Count > 0 &&
                       leaves.All(IsBenignClosingException);
            }
            return ex is InvalidOperationException &&
                   ex.Message.Contains(ClosingPhrase,
                       StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Show/Close آمنان عند الإغلاق وملاحظة مهام الخلفية: لا
    /// يرميان أبدًا بسبب نافذة تُغلق، ولا يبتلعان خطأ حقيقيًا
    /// (يُسجَّل ويُعاد رميه لمن يملك سياق عرضه، أو يُعرض في
    /// Observe لمن لا منتظر له).
    /// </summary>
    public static class SafeWindowOps
    {
        /// <summary>
        /// إظهار نافذة؛ false إن تعذّر لأنها (أو مالكها) في طريق
        /// الإغلاق — عندها يبقى المستدعي على شاشته الحالية بدل
        /// إغلاقها نحو وجهة لم تظهر. خطأ حقيقي يُعاد رميه.
        /// </summary>
        public static bool TryShow(Window window)
        {
            try
            {
                window.Show();
                return true;
            }
            catch (Exception ex) when (
                WindowClosingLogic.IsBenignClosingException(ex))
            {
                App.LogException(ex, "SafeWindowOps.TryShow");
                return false;
            }
        }

        /// <summary>
        /// إغلاق نافذة؛ الإغلاق الثاني أثناء إغلاق جارٍ نجاح لا
        /// خطأ (النتيجة المطلوبة متحققة). خطأ حقيقي يُعاد رميه.
        /// </summary>
        public static bool TryClose(Window window)
        {
            try
            {
                window.Close();
                return true;
            }
            catch (Exception ex) when (
                WindowClosingLogic.IsBenignClosingException(ex))
            {
                App.LogException(ex, "SafeWindowOps.TryClose");
                return false;
            }
        }

        /// <summary>
        /// ملاحظة مهمة خلفية لا منتظر لها: بدل تركها تصل إلى
        /// UnobservedTaskException عند جمع القمامة، يُسجَّل فشلها
        /// فورًا؛ غير المؤذي منه (إغلاق نافذة) سجل فقط، والحقيقي
        /// يُعرض للمستخدم بنفس رسالة «عملية في الخلفية» السابقة.
        /// </summary>
        public static void Observe(Task task, string context)
        {
            _ = task.ContinueWith(t =>
            {
                Exception? ex = t.Exception;
                if (ex == null)
                    return;
                App.LogException(ex, context);
                if (WindowClosingLogic.IsBenignClosingException(ex))
                    return;
                ShowBackgroundError(ex);
            }, TaskScheduler.Default);
        }

        /// <summary>
        /// عرض خطأ خلفي حقيقي على خيط الواجهة (معالج الاستثناءات
        /// غير الملاحظة يعمل على خيط جمع القمامة، وMessageBox من
        /// هناك غير آمن). فشل العرض نفسه لا يرمي أبدًا: السجل
        /// كتب الخطأ أصلًا قبل الوصول هنا.
        /// </summary>
        public static void ShowBackgroundError(Exception ex)
        {
            try
            {
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher == null || dispatcher.HasShutdownStarted)
                    return;
                if (dispatcher.CheckAccess())
                {
                    ArabicError.Show(null, "إتمام عملية في الخلفية",
                        ex, "خطأ في البرنامج");
                }
                else
                {
                    dispatcher.BeginInvoke(() => ArabicError.Show(
                        null, "إتمام عملية في الخلفية", ex,
                        "خطأ في البرنامج"));
                }
            }
            catch
            {
                // العرض تحسين بلاغ؛ الخطأ مسجل قبلها
            }
        }
    }
}

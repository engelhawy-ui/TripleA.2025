// ShellHostedContent.cs — عقد المحتوى المستضاف الصريح (W1-wire).
//
// كل كاتب (W2–W6) سلّم محتواه بعقد مختلف الاسم: RefreshAsync أو
// RefreshData أو RefreshOnActivate، وCleanup أو DisposeContent أو
// OnHostClosing، وSetHostedInShell أو IsHostedInShell أو
// IsShellHosted. المصنع وحده يترجم كل عقد إلى هذا الشكل الواحد
// بمفوَّضات مكتوبة النوع — لا انعكاس (reflection) لقراءة معاملات
// أو استدعاء أعضاء، ولا تعديل في محتوى الكتّاب من هنا.
using System;
using System.Threading.Tasks;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services.Navigation
{
    /// <summary>
    /// محتوى مستضاف جاهز للعرض داخل Shell مع دورة حياته الصريحة:
    /// تحديث عند التفعيل، تنظيف عند الإزالة النهائية، ومصدر
    /// تغييرات غير محفوظة لحارس المغادرة الواحد.
    /// </summary>
    public sealed class ShellHostedContent
    {
        private readonly Func<Task> _refresh;
        private readonly Func<NavigationParameters, Task>?
            _refreshWithParameters;
        private readonly Action _cleanup;
        private readonly Func<bool> _hasUnsavedChanges;
        private bool _cleanedUp;

        public ShellHostedContent(
            FrameworkElement element,
            Func<Task>? refresh = null,
            Action? cleanup = null,
            IUnsavedChangesSource? dirtySource = null,
            Func<bool>? hasUnsavedChanges = null,
            string? unsavedTitle = null,
            Func<NavigationParameters, Task>? refreshWithParameters = null)
        {
            Element = element;
            _refresh = refresh ?? (() => Task.CompletedTask);
            _refreshWithParameters = refreshWithParameters;
            _cleanup = cleanup ?? (() => { });
            DirtySource = dirtySource;
            _hasUnsavedChanges = hasUnsavedChanges
                ?? (() => dirtySource?.HasUnsavedChanges ?? false);
            UnsavedTitle = unsavedTitle
                ?? dirtySource?.UnsavedChangesTitle
                ?? "الصفحة الحالية";
        }

        public FrameworkElement Element { get; }

        /// <summary>مصدر الحارس الكامل (حفظ/تجاهل) إن وُجد.</summary>
        public IUnsavedChangesSource? DirtySource { get; }

        /// <summary>اسم الصفحة في حوار التغييرات غير المحفوظة.</summary>
        public string UnsavedTitle { get; }

        /// <summary>
        /// هل توجد تغييرات غير محفوظة الآن؟ يشمل المصادر الكاملة
        /// والمحتوى الذي يكشف حالة اتساخ فقط بلا عقد حفظ/تجاهل
        /// (إعدادات/مستخدمون/مسودة مساعد) — حارس المغادرة يسأل
        /// عندها تجاهل/بقاء ولا يدّعي حفظًا لا يملكه.
        /// </summary>
        public bool HasUnsavedChanges => _hasUnsavedChanges();

        /// <summary>أحداث المحتوى رُبطت بالهيكل مرة واحدة فقط.</summary>
        public bool EventsWired { get; set; }

        /// <summary>
        /// هل يطبّق المحتوى معاملات الرابط العميق عند التحديث
        /// (OnShellRefresh)؟ عندها تمرير المعاملات إليه يكفي
        /// لتنفيذ نية/قسم «أنت هنا» بلا تنفيذ مكرر من الهيكل.
        /// </summary>
        public bool HasParameterRefresh =>
            _refreshWithParameters != null;

        /// <summary>تحديث عند تفعيل الوجهة (لا عند كل رسم).</summary>
        public Task RefreshAsync() =>
            RefreshAsync(NavigationParameters.Empty);

        /// <summary>
        /// تحديث التفعيل بمعاملات الوجهة: محتوى بعقد
        /// OnShellRefresh يستلمها فيطبّق تغير المعامل/النية/
        /// القسم على النسخة نفسها، وغيره يُحدَّث كما قبل.
        /// </summary>
        public Task RefreshAsync(NavigationParameters parameters) =>
            _refreshWithParameters != null
                ? _refreshWithParameters(parameters)
                : _refresh();

        /// <summary>تنظيف نهائي مرة واحدة عند التخلي عن النسخة.</summary>
        public void Cleanup()
        {
            if (_cleanedUp)
                return;
            _cleanedUp = true;
            _cleanup();
        }
    }
}

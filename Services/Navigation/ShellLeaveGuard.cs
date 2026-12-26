// ShellLeaveGuard.cs — حارس مغادرة الوجهة الحالية في الـShell.
//
// سؤال واحد فقط عن المحتوى المستضاف الحالي بعقده الصريح
// (ShellHostedContent): حفظ/تجاهل/بقاء من مصدره الكامل، أو
// تجاهل/بقاء صريح لاتساخ بلا عقد حفظ — لا مصدر قديم مسجل
// على نافذة الـShell، ولا سؤال مزدوج من تسجيلين.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services.Navigation
{
    public sealed class ShellLeaveGuard
    {
        private bool _prompting;

        /// <summary>
        /// حارس مغادرة الوجهة الحالية مرة واحدة فقط: المحتوى
        /// المستضاف الحالي وحده بعقده الصريح؛ محتوى سابق غادر
        /// لا يُسأل عنه أبدًا.
        /// </summary>
        public async Task<bool> ConfirmLeaveAsync(
            Window shell, object? currentContent,
            string? currentTitle = null)
        {
            if (_prompting)
                return false;
            _prompting = true;
            try
            {
                if (currentContent is ShellHostedContent hosted)
                    return await ConfirmLeaveHostedAsync(
                        shell, hosted, currentTitle);

                return true;
            }
            finally
            {
                _prompting = false;
            }
        }

        private static async Task<bool> ConfirmLeaveHostedAsync(
            Window shell, ShellHostedContent hosted,
            string? currentTitle)
        {
            if (!hosted.HasUnsavedChanges)
                return true;

            if (hosted.DirtySource is { } source)
            {
                // الحوار نفسه حوار الحارس المركزي القائم،
                // بمالك هو الـShell ومصدر هو المحتوى الحالي
                return await UnsavedChangesGuard.ConfirmLeaveAsync(
                    shell, source);
            }

            // اتساخ مكشوف بلا عقد حفظ/تجاهل (إعدادات/مستخدمون/
            // مسودة مساعد/فلاتر تقرير): سؤال تجاهل/بقاء صريح،
            // ولا ادعاء حفظ لا يملكه المحتوى.
            bool discard = SafeConfirm.Ask(
                shell,
                $"توجد تغييرات غير محفوظة في {currentTitle ?? hosted.UnsavedTitle}. " +
                "تجاهلها والمغادرة؟",
                "تغييرات غير محفوظة",
                yesText: "تجاهل والمغادرة",
                noText: "البقاء هنا");
            return discard;
        }

        /// <summary>
        /// زر «رجوع للإعدادات» في صفحات الإعدادات الفرعية
        /// المستضافة مباشرة في الـShell يُربط بمسار الإعدادات
        /// مرة واحدة فقط حتى لا يتكرر التنقل مع كل تفعيل.
        /// </summary>
        public static void WireSettingsBackButton(
            DependencyObject root, Action goToSettings)
        {
            foreach (DependencyObject node in Descendants(root))
            {
                if (node is Button button
                    && button.Name == "BackToSettingsButton"
                    && button.Tag as string != "ShellWired")
                {
                    button.Tag = "ShellWired";
                    button.Click += (_, _) => goToSettings();
                }
            }
        }

        private static IEnumerable<DependencyObject> Descendants(
            DependencyObject root)
        {
            yield return root;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is DependencyObject dependency)
                {
                    foreach (DependencyObject descendant in
                             Descendants(dependency))
                        yield return descendant;
                }
            }
        }
    }
}

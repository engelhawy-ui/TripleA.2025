using System;
using System.IO;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.04: في صفحة «عناصر القوالب» تعذّر اختيار حقل
    /// البرنامج عند «إضافة عنصر جديد» لأن قائمة الحقول مجمّعة
    /// بفئات (GroupStyle) بينما قالب ComboBoxStyle العام في
    /// App.xaml كان يستعمل StackPanel بـIsItemsHost بدل
    /// ItemsPresenter، فتظهر قائمة أي ComboBox مجمّع فارغة.
    /// وخانة النص الثابت كانت للقراءة فقط حتى يُختار «نص ثابت»
    /// من تلك القائمة الفارغة، فبدت معطلة هي الأخرى.
    /// الفحص مصدري (بلا ويندوز) حتى لا يرجع العيب.
    /// </summary>
    public class TemplateFieldCombo21804Tests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        [Fact]
        public void ComboBoxStyleTemplate_UsesItemsPresenter_NotItemsHostPanel()
        {
            string appXaml = File.ReadAllText(Path.Combine(RepoRoot(), "App.xaml"));
            int styleStart = appXaml.IndexOf("x:Key=\"ComboBoxStyle\"", StringComparison.Ordinal);
            Assert.True(styleStart >= 0, "لم يُعثر على ComboBoxStyle في App.xaml");
            int styleEnd = appXaml.IndexOf("x:Key=\"DatePickerStyle\"", styleStart,
                StringComparison.Ordinal);
            string style = appXaml.Substring(styleStart,
                (styleEnd > styleStart ? styleEnd : appXaml.Length) - styleStart);

            Assert.Contains("<ItemsPresenter", style);
            Assert.DoesNotContain("<StackPanel IsItemsHost", style);
        }

        [Fact]
        public void ConstantTextBox_EditableWhileEditing_TypingSelectsConstantNotFocus()
        {
            string root = RepoRoot();
            string code = File.ReadAllText(
                Path.Combine(root, "ManageTemplatePlaceholdersPage.xaml.cs"));
            string xaml = File.ReadAllText(
                Path.Combine(root, "ManageTemplatePlaceholdersPage.xaml"));

            // خانة النص الثابت ليست محبوسة خلف اختيار «نص ثابت»
            Assert.Contains("ConstantTextBox.IsReadOnly = !editing;", code);
            Assert.DoesNotContain("ConstantTextBox.IsReadOnly = !editing || !constant;", code);
            // والكتابة فيها تختار «نص ثابت» تلقائيًا — مجرد
            // التركيز عليها لا يبدّل الربط
            Assert.Contains("TextChanged=\"ConstantTextBox_TextChanged\"", xaml);
            Assert.DoesNotContain("GotFocus=\"ConstantTextBox_GotFocus\"", xaml);
            Assert.Contains("ConstantFieldKey", code);
        }

        [Fact]
        public void StartAdd_EnablesFieldComboBox()
        {
            string code = File.ReadAllText(Path.Combine(RepoRoot(),
                "ManageTemplatePlaceholdersPage.xaml.cs"));
            // وضع الإضافة يُضبط قبل تحديث حالة المحرر، والقائمة
            // مفعّلة في أي وضع تحرير (إضافة أو تعديل)
            int modeIndex = code.IndexOf("_editorMode = EditorMode.Adding;",
                StringComparison.Ordinal);
            int updateIndex = code.IndexOf("UpdateFieldDescription();", modeIndex,
                StringComparison.Ordinal);
            Assert.True(modeIndex >= 0 && updateIndex > modeIndex,
                "StartAdd يجب أن يضبط وضع الإضافة ثم يحدّث حالة المحرر");
            Assert.Contains("FieldComboBox.IsEnabled = editing;", code);
        }
    }
}

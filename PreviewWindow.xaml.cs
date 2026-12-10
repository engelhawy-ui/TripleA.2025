using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using System.Windows.Controls;
using ClosedXML.Excel;
using System.Data;
using System.Windows.Media;
using System.Threading.Tasks;
using Excel = Microsoft.Office.Interop.Excel;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Interaction logic for PreviewWindow.xaml
    /// </summary>
    public partial class PreviewWindow : Window
    {
        private readonly string _filePath;

        public PreviewWindow(string filePath)
        {
            InitializeComponent();
            _filePath = filePath;

            // تحميل البيانات وعرضها (Excel فقط؛ ملفات Word تُفتح/تُطبع مباشرة)
            if (Path.GetExtension(_filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(_filePath).Equals(".doc", StringComparison.OrdinalIgnoreCase))
            {
                var infoText = new TextBlock
                {
                    Text = "📄 هذا ملف Word — المعاينة الداخلية للإكسل فقط.\nاستخدم «طباعة الملف» للطباعة أو «تعديل الملف» لفتحه في Word أو «حفظ الملف» لحفظ نسخة.",
                    FontSize = 16,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(20)
                };
                PrintPreviewContainer.Children.Add(infoText);
            }
            else
            {
                LoadExcelData();
            }

            // جدولة مهمة لحذف الملف المؤقت بعد 15 دقيقة
            Task.Delay(TimeSpan.FromMinutes(15)).ContinueWith(_ =>
            {
                try
                {
                    // التحقق من وجود الملف قبل محاولة حذفه
                    if (File.Exists(_filePath)) File.Delete(_filePath);
                }
                catch (Exception) { /* تجاهل الأخطاء التي قد تحدث أثناء الحذف */ }
            });
        }

        /// <summary>
        /// تقرأ البيانات من ملف الإكسل وتقوم بإنشاء عناصر واجهة المستخدم ديناميكيًا لعرضها.
        /// </summary>
        private void LoadExcelData()
        {
            // التحقق من وجود الملف
            if (!File.Exists(_filePath))
            {
                MessageBox.Show("الملف المحدد غير موجود.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                // استخدام LoadOptions لتجنب مشاكل المراجب الخارجية
                using (var workbook = new XLWorkbook(_filePath, new LoadOptions { RecalculateAllFormulas = false }))
                {
                    // الحصول على ورقة العمل الأولى
                    var worksheet = workbook.Worksheet(1);

                    // الحصول على نطاق الخلايا المستخدمة
                    var usedRange = worksheet.RangeUsed();
                    if (usedRange == null)
                    {
                        PrintPreviewContainer.Children.Add(new TextBlock
                        {
                            Text = "الملف فارغ — لا توجد بيانات للعرض.",
                            FontSize = 16,
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(20)
                        });
                        return;
                    }

                    // مسح أي محتوى سابق من الـ StackPanel
                    PrintPreviewContainer.Children.Clear();

                    // إضافة البيانات كـ TextBlocks
                    // Iterate through each row in the used range
                    foreach (var row in usedRange.Rows())
                    {
                        var rowPanel = new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Margin = new Thickness(0, 5, 0, 5) // هوامش بين الصفوف
                        };

                        // Iterate through each cell in the current row
                        foreach (var cell in row.Cells())
                        {
                            var textBlock = new TextBlock
                            {
                                Text = cell.GetFormattedString(),
                                Margin = new Thickness(0, 0, 20, 0), // هوامش بين الخلايا
                                FontSize = (cell.Address.RowNumber == 1) ? 16 : 14, // حجم خط أكبر للصف الأول (العناوين)
                                FontWeight = (cell.Address.RowNumber == 1) ? FontWeights.Bold : FontWeights.Normal // جعل الصف الأول بخط عريض
                            };

                            rowPanel.Children.Add(textBlock);
                        }

                        // إضافة صف TextBlocks إلى الـ StackPanel الرئيسي
                        PrintPreviewContainer.Children.Add(rowPanel);
                    }
                }
            }
            catch (Exception ex) when (ex.Message.Contains("References from other files"))
            {
                // معالجة خاصة لملفات Excel التي تحتوي على مراجب خارجية
                PrintPreviewContainer.Children.Clear();
                
                var infoText = new TextBlock
                {
                    Text = "⚠️ هذا الملف يحتوي على مراجب خارجية غير مدعومة للمعاينة",
                    FontSize = 18,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Colors.Orange),
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 20, 0, 20)
                };
                PrintPreviewContainer.Children.Add(infoText);

                var hintText = new TextBlock
                {
                    Text = "يمكنك:\n1. استخدام زر 'طباعة الملف' للطباعة مباشرة\n2. استخدام زر 'تعديل الملف' لفتحه في Excel\n3. استخدام زر 'حفظ الملف' لحفظه في مكان آخر",
                    FontSize = 14,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 10, 0, 20)
                };
                PrintPreviewContainer.Children.Add(hintText);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحميل الملف للعرض: {ex.Message}\n\nقد يحتوي الملف على مراجب خارجية غير مدعومة.\nيمكنك تجربة طباعة الملف مباشرة بدلاً من المعاينة.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                // لا تغلق النافذة، دع المستخدم يقرر
            }
        }

        /// <summary>
        /// يتعامل مع حدث النقر على زر الطباعة.
        /// </summary>
        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // قراءة عدد النسخ
                if (!int.TryParse(CopiesTextBox.Text, out int copies) || copies < 1)
                {
                    MessageBox.Show("الرجاء إدخال عدد نسخ صحيح (1 أو أكثر).", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (Path.GetExtension(_filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(_filePath).Equals(".doc", StringComparison.OrdinalIgnoreCase))
                {
                    for (int i = 0; i < copies; i++)
                    {
                        var printProcess = new Process
                        {
                            StartInfo = new ProcessStartInfo(_filePath)
                            {
                                Verb = "print",
                                CreateNoWindow = true,
                                UseShellExecute = true
                            }
                        };
                        printProcess.Start();
                        printProcess.WaitForExit();
                    }
                    MessageBox.Show($"تم إرسال {copies} نسخة/نسخ للطباعة بنجاح.", "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                // استخدام Excel Automation لفتح نافذة إعدادات الطباعة
                Excel.Application excelApp = new Excel.Application();
                Excel.Workbook workbook = excelApp.Workbooks.Open(_filePath);

                bool dialogResult = (bool)excelApp.Dialogs[Excel.XlBuiltInDialog.xlDialogPrint].Show();
                if (dialogResult)
                {
                    for (int i = 1; i < copies; i++)
                    {
                        workbook.PrintOut();
                    }
                    MessageBox.Show($"تم إرسال {copies} نسخة/نسخ للطباعة بنجاح.", "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                workbook.Close(false);
                excelApp.Quit();
                System.Runtime.InteropServices.Marshal.ReleaseComObject(workbook);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(excelApp);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء محاولة الطباعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// يتعامل مع حدث النقر على زر التعديل.
        /// </summary>
        private void EditButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // فتح ملف الإكسل باستخدام التطبيق الافتراضي
                Process.Start(new ProcessStartInfo(_filePath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء فتح الملف للتعديل: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// يتعامل مع حدث النقر على زر الحفظ.
        /// </summary>
        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                SaveFileDialog saveFileDialog = new SaveFileDialog
                {
                    Filter = Path.GetExtension(_filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase)
                        ? "Word Files (*.docx)|*.docx|All files (*.*)|*.*"
                        : "Excel Files (*.xlsx)|*.xlsx|All files (*.*)|*.*",
                    FileName = Path.GetFileName(_filePath)
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    // نسخ الملف المؤقت إلى المسار الذي يختاره المستخدم
                    File.Copy(_filePath, saveFileDialog.FileName, true);
                    MessageBox.Show("تم حفظ الملف بنجاح.", "تم الحفظ", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// يتعامل مع حدث النقر على زر الإغلاق.
        /// </summary>
        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        /// <summary>
        /// يتعامل مع حدث إغلاق النافذة لحذف الملف المؤقت.
        /// </summary>
        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                if (File.Exists(_filePath)) File.Delete(_filePath);
            }
            catch (Exception) { /* تجاهل الأخطاء */ }
        }
    }
}

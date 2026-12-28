// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من ClientsPageContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Diagnostics; // لإطلاق العمليات (مثل فتح المجلد)
using System.Windows.Controls; // Added SelectionChangedEventArgs using
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Models;
using ClosedXML.Excel;
using MessageBox = System.Windows.MessageBox; // تحديد MessageBox الخاص بـ WPF
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class ClientsPageContent
    {
        private void PieceNumberSearch_SearchChanged(object sender, EventArgs e)
        {
            // بحث أثناء إضافة/تعديل كان يعيد بناء القائمة فيتغير
            // التحديد ويضيع التعديل غير المحفوظ — الخانة معطلة
            // أصلًا في هذا الوضع، وهذا حارس ثانٍ لأي مسار برمجي
            if (_isAddingNewClient || _isEditMode)
                return;
            try
            {
                using (var dbContext = new AppDbContext())
                {
                    var clientsQuery = dbContext.Clients.Include(c => c.Engineer).Include(c => c.SoilConsultantEngineer).Include(c => c.LicenseCity).Include(c => c.LicenseActivity).AsQueryable();

                    // البحث: اسم العميل، رقم العميل، رقم القطعة، الهاتف —
                    // بمطابقة البحث الشامل الموحدة (تطبيع عربي على
                    // الطرفين) في الذاكرة؛ التطبيع لا يُترجم إلى SQL
                    // وقائمة العملاء صغيرة أصلًا ومحملة للعرض.
                    var searchTextBox = sender as System.Windows.Controls.TextBox;
                    if (searchTextBox != null && !string.IsNullOrWhiteSpace(searchTextBox.Text))
                    {
                        var filteredClients = clientsQuery
                            .ToList()
                            .Where(c => GlobalSearchService.MatchesListQuery(
                                new[] { c.OwnerName, c.ClientCode, c.PieceNumber, c.PhoneNumber },
                                searchTextBox.Text))
                            .ToList();

                        ClientsListBox.ItemsSource = filteredClients;

                        // عرض عدد النتائج
                        var resultCount = filteredClients.Count;
                        var totalCount = _allClients.Count;

                        System.Diagnostics.Debug.WriteLine($"تم العثور على {resultCount} من {totalCount} عميل");
                    }
                    else
                    {
                        // إذا كان النص فارغ، عرض جميع العملاء
                        ClientsListBox.ItemsSource = _allClients;
                    }
                }
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ أثناء البحث: {ex.Message}", "خطأ في البحث",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ClientsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // تعيين CurrentClient عند تغيير التحديد في ListBox
            CurrentClient = ClientsListBox.SelectedItem as Client;
        }

        private bool IsViewerBlocked(string action)
        {
            if (CurrentUser.LoggedInUser?.Role == UserRole.Viewer)
            {
                AppDialogs.Show($"ليس لديك صلاحية {action}. اتصل بالمسؤول.", "صلاحية غير كافية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return true;
            }
            return false;
        }

        private void AddClientButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsViewerBlocked("لإضافة العملاء")) return;
            if (!_dataLoaded)
            {
                // نقر أثناء التحميل الأولي: نفس نية الإضافة
                // المعلّقة، تُنفَّذ فور اكتمال التحميل بدل فتح
                // نموذج فوق قائمة لم تصل بعد ثم دهسه بالتحميل
                _pendingAddIntent = true;
                _ = EnsureDataLoadedAsync(forceReload: false);
                return;
            }
            // مراجعة وإصلاح الأكواد المكررة قبل إضافة عميل جديد
            FixDuplicateClientCodes();

            CurrentClient = new Client(); // إنشاء عميل جديد وتعيينه لـ CurrentClient
            ClearClientData();
            SetInputFieldsReadOnly(false);
            _isAddingNewClient = true;
            _isEditMode = false;
            UpdateActionButtonsState();
            ClientCodeTextBox.Text = GenerateNewClientCode();

            // تعيين القيم الافتراضية للمدينة والمحافظة للقطعة
            PieceGovernorateTextBox.Text = "الشرقية";
            SelectLicensePricing(new Client());
            PieceCityTextBox.Text =
                (LicenseCityComboBox.SelectedItem as LicenseCity)?.Name ?? "العاشر من رمضان";

            // التسليح بعد تعبئة الافتراضيات حتى لا تُحسب تغييرًا
            _dirty.Arm();
            OwnerNameTextBox.Focus();
        }

        // عميل بأكثر من قطعة (الحل الخفيف): سجل جديد مستقل لقطعة
        // ثانية تُنسخ إليه البيانات الشخصية فقط، وبيانات القطعة
        // فارغة جاهزة للإدخال. لا كيان قطعة مستقل ولا ترحيل،
        // وحسابات/عقود كل سجل تبقى منفصلة بقطعتها.
        private void AddPieceForClientButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsViewerBlocked("لإضافة قطعة لعميل")) return;
            if (CurrentClient == null || CurrentClient.ID == 0)
            {
                AppDialogs.Show("اختر عميلًا محفوظًا أولًا لإضافة قطعة ثانية له.",
                    "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            FixDuplicateClientCodes();

            // التعيين يعرض البيانات المنسوخة (شخصية فقط، والقطعة
            // فارغة) ويصفّر وضعَي الإضافة/التعديل، فنعيد ضبطهما بعده
            CurrentClient = ClientPieceLogic.CopyPersonalDataForNewPiece(CurrentClient);
            SetInputFieldsReadOnly(false);
            _isAddingNewClient = true;
            _isEditMode = false;
            UpdateActionButtonsState();
            ClientCodeTextBox.Text = GenerateNewClientCode();

            // نفس افتراضيات إضافة عميل جديد لمدينة/محافظة القطعة
            PieceGovernorateTextBox.Text = "الشرقية";
            SelectLicensePricing(new Client());
            PieceCityTextBox.Text =
                (LicenseCityComboBox.SelectedItem as LicenseCity)?.Name ?? "العاشر من رمضان";

            _dirty.Arm();
            PieceNumberTextBox.Focus();
            AppDialogs.Show(
                "نُسخت البيانات الشخصية فقط إلى سجل جديد فارغ القطعة.\n" +
                "أدخل بيانات القطعة الجديدة ثم احفظ، وسيظهر السجلان في القوائم مميزين برقم القطعة والحي والمجاورة والكود.\n" +
                "كلمة مرور بوابة العميل لم تُنسخ؛ أدخلها من جديد إن احتجتها لهذا السجل.",
                "إضافة قطعة لنفس العميل",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static string GenerateNewClientCode()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    return GenerateNewClientCode(context);
                }
            }
            catch
            {
                // في حالة حدوث خطأ، استخدم القيمة الافتراضية
                return "C-01";
            }
        }

        private static string GenerateNewClientCode(AppDbContext context)
        {
            try
            {
                // البحث عن جميع الأكواد الموجودة (ليس فقط التي تبدأ بـ C-)
                var allClientCodes = context.Clients
                    .Select(c => c.ClientCode)
                    .ToList();

                // استخراج جميع الأرقام من الأكواد (مع دعم صيغ مختلفة: C-100, 100-C, إلخ)
                var allNumbers = new List<int>();
                foreach (var code in allClientCodes)
                {
                    // محاولة استخراج الرقم من صيغ مختلفة
                    var numberStr = code;

                    // إزالة "C-" من البداية
                    if (code.StartsWith("C-"))
                    {
                        numberStr = code.Substring(2);
                    }
                    // إزالة "-C" من النهاية
                    else if (code.EndsWith("-C"))
                    {
                        numberStr = code.Substring(0, code.Length - 2);
                    }
                    // إزالة "C" من البداية
                    else if (code.StartsWith("C"))
                    {
                        numberStr = code.Substring(1);
                    }
                    // إزالة "C" من النهاية
                    else if (code.EndsWith("C"))
                    {
                        numberStr = code.Substring(0, code.Length - 1);
                    }

                    // محاولة تحويل الرقم
                    if (int.TryParse(numberStr, out int number))
                    {
                        allNumbers.Add(number);
                    }
                }

                // إذا لم يوجد أي أكواد، ابدأ من 01
                if (allNumbers.Count == 0)
                {
                    return "C-01";
                }

                // الحصول على أكبر رقم موجود
                int maxNumber = allNumbers.Max();

                // التحقق من أن الكود الجديد غير مكرر
                string newCode;
                int attempts = 0;
                do
                {
                    maxNumber++;
                    newCode = $"C-{maxNumber:D2}";
                    attempts++;

                    // حماية من حلقة لا نهائية
                    if (attempts > 1000)
                    {
                        return $"C-{DateTime.Now.Ticks}";
                    }
                }
                while (allClientCodes.Contains(newCode));

                return newCode;
            }
            catch
            {
                // في حالة حدوث خطأ، استخدم القيمة الافتراضية
                return "C-01";
            }
        }

        private void EditClientButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsViewerBlocked("لتعديل العملاء")) return;
            if (CurrentClient != null)
            {
                _engineerIdBeforeEdit = CurrentClient.EngineerId;
                _soilConsultantIdBeforeEdit = CurrentClient.SoilConsultantEngineerId;
                SetInputFieldsReadOnly(false);
                _isEditMode = true;
                _isAddingNewClient = false;
                UpdateActionButtonsState();
                _dirty.Arm();
                OwnerNameTextBox.Focus();
            }
            else
            {
                AppDialogs.Show("الرجاء تحديد عميل لتعديل بياناته.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeleteClientButton_Click(object sender, RoutedEventArgs e)
        {
            // التحقق من الصلاحيات - فقط Admin و Accountant يمكنهم الحذف
            if (CurrentUser.LoggedInUser?.Role == UserRole.Viewer)
            {
                AppDialogs.Show("ليس لديك صلاحية لحذف العملاء. اتصل بالمسؤول.", "صلاحية غير كافية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (CurrentClient != null)
            {
                using (var dbContext = new AppDbContext())
                {
                    // لا حذف لعميل له أي سجل مرتبط: كل الارتباطات
                    // تُعدّ (عقود إشراف/ترخيص حالية وقديمة، دفعات
                    // عقود، فواتير، دفعات موردين، لقطات تكاليف...)
                    // حتى لا يترك الحذف يتامى أو يفشل بقيد مرجعي.
                    var links = PeopleDeletionGuard.ClientLinks(dbContext, CurrentClient.ID);
                    if (links.Any)
                    {
                        AppDialogs.Show(
                            $"لا يمكن حذف العميل {CurrentClient.OwnerName} لوجود سجلات مرتبطة به:\n" +
                            links.Describe() + "\n" +
                            "احذف السجلات المرتبطة أولًا أو أبقِ العميل كما هو حفاظًا على سلامة الحسابات.",
                            "حذف غير مسموح", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                // مجلد ملفات العميل على القرص لا يُحذف مع السجل:
                // تنبيه صريح حتى لا يُظن أن أوراقه حُذفت أو العكس
                string clientFolder = Services.ClientContractFileService.ResolveClientFolderPath(
                    BaseClientFilesPath, CurrentClient.OwnerName, CurrentClient.ClientCode);
                string folderNote = Directory.Exists(clientFolder)
                    ? $"\n\nتنبيه: مجلد ملفاته على الجهاز لن يُحذف وسيبقى كما هو:\n{clientFolder}"
                    : string.Empty;
                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد أنك تريد حذف العميل {CurrentClient.OwnerName}؟{folderNote}", "تأكيد الحذف", yesText: "نعم، احذف"))
                {
                    try
                    {
                        using (var dbContext = new AppDbContext())
                        {
                            var clientToDelete = dbContext.Clients.Find(CurrentClient.ID);
                            if (clientToDelete != null)
                            {
                                // اللقطات لا تمنع الحذف ولا تُحذف معه:
                                // تُفصل وتبقى سجلًا تاريخيًا بأسمائها
                                PeopleDeletionGuard.DetachClientSnapshots(
                                    dbContext, CurrentClient.ID);
                                dbContext.Clients.Remove(clientToDelete);
                                SaveFailureCleanup.SaveChangesOrClear(dbContext);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "حذف العميل", ex.InnerException ?? ex);
                        return;
                    }
                    LoadAllClients();
                    ClearClientData();
                    AppDialogs.Show("تم حذف العميل بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    CurrentClient = null; // إعادة تعيين CurrentClient
                    _isEditMode = false;
                    _isAddingNewClient = false;
                    UpdateActionButtonsState();
                }
            }
            else
            {
                AppDialogs.Show("الرجاء تحديد عميل لحذفه.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SaveClientButton_Click(object sender, RoutedEventArgs e) =>
            SaveClient();
    }
}

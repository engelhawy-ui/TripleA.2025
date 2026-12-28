using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services.Plan4.Crm;
using SimpleAccountingAppNew.Services.Plan4.Foundations;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// خطة 4 — مهمة 71 (موجة 2): تحويل عرض CRM المقبول
    /// إلى عقد تشغيلي فعلي من الصفحة بلا إعادة إدخال
    /// بنوده، وبمدخلات عقد صريحة كلها (نوع/عميل برقمه/
    /// مهندس برقمه/رقم وتاريخ وفاعل ومكتب وقطعة وخدمة
    /// وسداد وتأكيدا اسم العميل والعملة). الحفظ معاملة
    /// واحدة عبر CrmOperationalConversionService:
    /// عقد تشغيلي + فرصة مكسبًا + عرض محوّل بمرجعه +
    /// سجل مرحلة، والأنشطة أسطر AuditEntries داخل
    /// قاعدة البيانات بمعاملة الحفظ نفسها لا ملف جانبي.
    /// بيانات المكتب والفاعل تُعبَّأ من أسس الشركة
    /// الحالية (مهمة 40) والمستخدم المسجل إن كانت
    /// فارغة فقط — لا إعادة إدخال لما هو مسجل، ولا
    /// مسّ لما عدّله المستخدم صراحة قبل التحويل.
    /// </summary>
    public partial class CrmContent
    {
        /// <summary>
        /// تعبئة فراغات بيانات مكتب العقد وفاعله من أسس
        /// الشركة الحالية/المستخدم المسجل؛ الحقل المعبّأ
        /// أصلًا (تعديل صريح) لا يُمس، والغائب في الأسس
        /// يبقى فارغًا مطلوبًا صراحة لا مخترعًا.
        /// </summary>
        private void PrefillContractOfficeFromFoundation()
        {
            try
            {
                var company = CurrentFoundationService
                    .Current().Context.Company;
                FillIfBlank(ContractOfficeNameBox, company.Name);
                FillIfBlank(
                    ContractOfficeAddressBox, company.Address);
                FillIfBlank(
                    ContractOfficePhoneBox, company.Phone);
            }
            catch
            {
                // تعذر قراءة الأسس لا يمنع التحويل اليدوي:
                // الحقول تبقى مطلوبة صراحة كما كانت.
            }
            FillIfBlank(ContractActorBox,
                CurrentUser.LoggedInUser?.Username);
        }

        private static void FillIfBlank(
            TextBox box, string? value)
        {
            if (string.IsNullOrWhiteSpace(box.Text)
                && !string.IsNullOrWhiteSpace(value))
                box.Text = value.Trim();
        }

        private async void ConvertOfferToContract_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireRealDataMode()) return;
            var opportunityId = SelectedOpportunityId();
            if (opportunityId == null)
            {
                SetStatus(
                    "حدّد فرصة حقيقية من جدول الفرص أولًا "
                    + "لتحويل عرضها المقبول إلى عقد تشغيلي.");
                return;
            }
            try
            {
                PrefillContractOfficeFromFoundation();
                var input = ReadOperationalContractInput();
                await using var db = CreateContext();
                var result = await CrmOperationalConversionService
                    .ConvertAsync(
                        db, Plan4CompanyId, opportunityId, input,
                        DateTime.UtcNow);
                if (!result.Success)
                {
                    SetStatus(
                        "لم يُحوَّل العرض ولم يتغير أي سجل. "
                        + string.Join(" ", result.Errors)
                        + (result.MissingFields.Count > 0
                            ? " نواقص: "
                              + string.Join(
                                  "، ", result.MissingFields)
                            : string.Empty));
                    return;
                }
                await LoadFromDatabaseAsync();
                SetStatus(result.AlreadyConverted
                    ? "العرض محوّل أصلًا إلى العقد التشغيلي «"
                      + result.ContractNumber + "» ("
                      + ContractKindArabic(result.ContractKind)
                      + " رقم " + result.ContractId
                      + ")؛ لن يُنشأ عقد ثانٍ."
                    : "حُوّل العرض المقبول إلى عقد تشغيلي «"
                      + result.ContractNumber + "» ("
                      + ContractKindArabic(result.ContractKind)
                      + " رقم " + result.ContractId
                      + ") بلا إعادة إدخال بنوده: الفرصة "
                      + "مكسبًا والعرض محوّلًا بمرجعه، و"
                      + result.ActivitiesSaved
                      + " نشاطًا حُفظ في AuditEntries داخل "
                      + "قاعدة البيانات بمعاملة الحفظ نفسها"
                      + (result.OpenFollowUpsToReview > 0
                          ? "، و"
                            + result.OpenFollowUpsToReview
                            + " متابعة مفتوحة بقيت للمراجعة "
                            + "ولم تُغلق صامتًا."
                          : "."));
            }
            catch (Exception ex)
            {
                SetStatus(
                    "لم يُحوَّل العرض إلى عقد تشغيلي: "
                    + ex.Message);
            }
        }

        private CrmOperationalContractInput
            ReadOperationalContractInput()
        {
            var kind = ContractKindCombo.SelectedItem
                    is ComboBoxItem item
                && item.Tag is string tag
                && Enum.TryParse<CrmOperationalContractKind>(
                    tag, out var parsedKind)
                ? parsedKind
                : throw new InvalidOperationException(
                    "نوع العقد التشغيلي مطلوب اختيارًا صريحًا.");
            if (ContractDatePicker.SelectedDate
                is not DateTime contractDate)
                throw new InvalidOperationException(
                    "تاريخ العقد مطلوب صراحة؛ لا يُؤخذ من اليوم.");
            return new CrmOperationalContractInput(
                kind,
                ParseContractId(
                    ContractClientIdBox, "رقم العميل"),
                ParseContractId(
                    ContractEngineerIdBox, "رقم المهندس"),
                RequiredContractText(
                    ContractNumberBox, "رقم العقد"),
                DateOnly.FromDateTime(contractDate),
                ContractEndDatePicker.SelectedDate
                    is DateTime endDate
                    ? DateOnly.FromDateTime(endDate)
                    : null,
                RequiredContractText(
                    ContractActorBox, "فاعل التحويل"),
                RequiredContractText(
                    ContractOfficeNameBox, "اسم المكتب"),
                RequiredContractText(
                    ContractOfficeAddressBox, "عنوان المكتب"),
                RequiredContractText(
                    ContractOfficePhoneBox, "هاتف المكتب"),
                ContractBlankToNull(ContractOfficeTaxBox.Text),
                ContractBlankToNull(ContractOfficeLicenseBox.Text),
                ContractBlankToNull(ContractPlotNumberBox.Text),
                ContractBlankToNull(ContractPlotAreaBox.Text),
                ContractBlankToNull(ContractPlotLocationBox.Text),
                ContractBlankToNull(ContractPlotDistrictBox.Text),
                ContractBlankToNull(ContractPlotNeighborhoodBox.Text),
                RequiredContractText(
                    ContractScopeBox, "وصف الخدمة/نطاق العقد"),
                RequiredContractText(
                    ContractPaymentMethodBox, "طريقة السداد"),
                ContractBlankToNull(ContractPaymentScheduleBox.Text),
                ContractBlankToNull(ContractNotesBox.Text),
                ContractConfirmClientMismatchCheck.IsChecked
                    == true,
                ContractConfirmCurrencyCheck.IsChecked == true);
        }

        private static int ParseContractId(
            TextBox box, string label) =>
            int.TryParse(box.Text.Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int id)
                && id > 0
                ? id
                : throw new InvalidOperationException(
                    label + " مطلوب رقمًا موجبًا صريحًا.");

        private static string RequiredContractText(
            TextBox box, string label) =>
            ContractBlankToNull(box.Text)
            ?? throw new InvalidOperationException(
                label + " مطلوب صراحة.");

        private static string? ContractBlankToNull(
            string? value) =>
            string.IsNullOrWhiteSpace(value)
                ? null : value.Trim();

        private static string ContractKindArabic(
            CrmOperationalContractKind? kind) => kind switch
            {
                CrmOperationalContractKind.License => "ترخيص",
                CrmOperationalContractKind.Supervision => "إشراف",
                _ => "غير معروف"
            };
    }
}

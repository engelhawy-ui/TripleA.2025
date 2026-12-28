// HrPartnersContent.xaml.cs
// [خطة 4] صفحة الموارد البشرية وجدول الساعات والشركاء: عربية
// RTL مربوطة بمنطق Services/Plan4/Hr (رواتب/إجازات/ساعات) و
// Services/Plan4/Partners (كشوف/توزيع مرجح زمنيًا/مسحوبات)
// النقي نفسه. الافتراضي حقيقي: الموظفون ومصروفات الرواتب
// والشركاء وأسهمهم وقيود جاريهم من الجداول القائمة،
// وسياسات/طلبات الإجازة وسجلات الساعات وطاقات المهندسين
// من كيانات Plan4 قراءة وحفظًا دائمًا، ومسير الرواتب
// المحسوب يُحفظ مسودة فقط بزر صريح. لا قيد محاسبي هنا.
// لا بيانات تجريبية ولا معدلات
// مخترعة: الخانات الرقمية تبدأ فارغة، وكل نسبة أو سعر ساعة
// أو مقسّم أو طاقة أو عطلة أسبوعية أو حد مسحوبات يدخله
// المستخدم صراحة أو لا يدخل الحساب أصلًا. الربط الحقيقي
// يمرر قوائمه إلى LoadData للمعاينة، وبيانات التشغيل
// القائمة تمر قراءة فقط عبر HrOperationalAdapter؛ الصافي
// المسجل لا يتحول إلى بند أو نسبة مفترضة. تعديلات قسم
// الشركاء داخل الصفحة معاينة فقط ولا تُكتب في جداول
// الشركاء القائمة (لها شاشتها وصلاحيتها). مهمتا 27
// و30: تعديلات الشركاء محبوسة خلف «وضع معاينة
// الشركاء» الصريح الموسوم، مطفأ افتراضيًا، فلا تعديل
// ذاكري فوق بيانات حقيقية محمّلة بلا قصد معلن،
// ومسودة مسير الرواتب (مدخلاته وبنوده المعلقة)
// محفوظة دائمًا في AppMetaEntries عبر
// Plan4MetaJsonStore وتُسترجع عند فتح الصفحة حتى
// تُحفظ مسيرًا بزرها الصريح أو تُفرَّغ. CompanyId=1
// نطاق المكتب الوحيد الحالي.
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Hr;
using SimpleAccountingAppNew.Services.Plan4.Partners;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

// جزء ثانٍ من HrPartnersContent (تقسيم ملف عملاق، خطة 4 مهمة 79) — أعضاء منقولة حرفيًا.
namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class HrPartnersContent
    {
        private bool PersistLeavePolicy(
            LeavePolicy policy, out string? error)
        {
            error = null;
            try
            {
                using var db = CreateContext();
                var today = DateOnly.FromDateTime(DateTime.Today);
                var entity = db.Set<Plan4HrLeavePolicyEntity>()
                    .FirstOrDefault(e =>
                        e.CompanyId == Plan4CompanyId
                        && e.EmployeeRef == policy.EmployeeId
                        && e.LeaveType == (int)policy.Type
                        && e.EffectiveFrom == today);
                var now = DateTime.UtcNow;
                if (entity == null)
                {
                    entity = new Plan4HrLeavePolicyEntity
                    {
                        CompanyId = Plan4CompanyId,
                        EmployeeRef = policy.EmployeeId,
                        LeaveType = (int)policy.Type,
                        EffectiveFrom = today,
                        RowVersion = 1,
                        CreatedAtUtc = now
                    };
                    db.Set<Plan4HrLeavePolicyEntity>().Add(entity);
                }
                entity.OpeningBalanceDays =
                    policy.OpeningBalanceDays;
                entity.EntitlementDays = policy.EntitlementDays;
                entity.CarriedOverDays = policy.CarriedOverDays;
                entity.CarryOverCapDays =
                    policy.CarryOverCapDays;
                entity.AllowNegativeBalance =
                    policy.AllowNegativeBalance;
                entity.RowVersion++;
                entity.UpdatedAtUtc = now;
                db.SaveChanges();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private bool DeleteLeavePolicy(
            LeavePolicy policy, out string? error)
        {
            error = null;
            try
            {
                using var db = CreateContext();
                var entities = db.Set<Plan4HrLeavePolicyEntity>()
                    .Where(e => e.CompanyId == Plan4CompanyId
                        && e.EmployeeRef == policy.EmployeeId
                        && e.LeaveType == (int)policy.Type)
                    .OrderByDescending(e => e.EffectiveFrom)
                    .Take(1).ToList();
                db.Set<Plan4HrLeavePolicyEntity>()
                    .RemoveRange(entities);
                db.SaveChanges();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private bool PersistLeaveRequest(
            LeaveRequest request, out string? error)
        {
            error = null;
            try
            {
                using var db = CreateContext();
                var now = DateTime.UtcNow;
                db.Set<Plan4HrLeaveRequestEntity>().Add(
                    new Plan4HrLeaveRequestEntity
                    {
                        CompanyId = Plan4CompanyId,
                        RequestId = request.Id,
                        EmployeeRef = request.EmployeeId,
                        LeaveType = (int)request.Type,
                        FromDate = request.From,
                        ToDate = request.To,
                        Status = (int)request.Status,
                        HalfDayAtStart = request.HalfDayAtStart,
                        HalfDayAtEnd = request.HalfDayAtEnd,
                        RowVersion = 1,
                        CreatedAtUtc = now, UpdatedAtUtc = now
                    });
                db.SaveChanges();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private bool PersistTimesheetEntry(
            HrTimesheetEntry entry, out string? error)
        {
            error = null;
            try
            {
                using var db = CreateContext();
                var now = DateTime.UtcNow;
                db.Set<Plan4HrTimesheetEntryEntity>().Add(
                    new Plan4HrTimesheetEntryEntity
                    {
                        CompanyId = Plan4CompanyId,
                        EntryId = entry.Id,
                        EmployeeRef = entry.EmployeeId,
                        EntryDate = entry.Date,
                        ProjectRef = entry.ProjectId,
                        Category = (int)entry.Category,
                        Hours = entry.Hours,
                        BillingRate = entry.BillingRate,
                        RowVersion = 1,
                        CreatedAtUtc = now, UpdatedAtUtc = now
                    });
                db.SaveChanges();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private bool PersistCapacity(
            EngineerCapacity capacity, string periodLabel,
            out string? error)
        {
            error = null;
            try
            {
                using var db = CreateContext();
                var entity = db
                    .Set<Plan4HrEngineerCapacityEntity>()
                    .FirstOrDefault(e =>
                        e.CompanyId == Plan4CompanyId
                        && e.EmployeeRef == capacity.EmployeeId
                        && e.PeriodLabel == periodLabel);
                var now = DateTime.UtcNow;
                if (entity == null)
                {
                    entity = new Plan4HrEngineerCapacityEntity
                    {
                        CompanyId = Plan4CompanyId,
                        EmployeeRef = capacity.EmployeeId,
                        PeriodLabel = periodLabel,
                        RowVersion = 1,
                        CreatedAtUtc = now
                    };
                    db.Set<Plan4HrEngineerCapacityEntity>()
                        .Add(entity);
                }
                entity.EmployeeName = capacity.EmployeeName;
                entity.CapacityHours = capacity.CapacityHours;
                entity.EmploymentCost = capacity.EmploymentCost;
                entity.RowVersion++;
                entity.UpdatedAtUtc = now;
                db.SaveChanges();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private bool DeleteByBusinessId<TEntity>(
            System.Linq.Expressions.Expression<
                Func<TEntity, bool>> predicate,
            out string? error) where TEntity : class
        {
            error = null;
            try
            {
                using var db = CreateContext();
                var entities = db.Set<TEntity>()
                    .Where(predicate).ToList();
                db.Set<TEntity>().RemoveRange(entities);
                db.SaveChanges();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// حفظ آخر مسير محسوب صراحة مسودةً في
        /// Plan4HrPayrollRunEntity وقسائمه وبنودها.
        /// إعادة حفظ نفس الفترة تستبدل قسائم مسودتها
        /// المحفوظة. لا قيد ولا دفع ولا اعتماد هنا.
        /// </summary>
        private void SavePayrollRun_Click(
            object sender, RoutedEventArgs e)
        {
            if (_lastPayslips.Count == 0)
            {
                SetError("احسب الرواتب أولًا ثم احفظ المسير "
                    + "المحسوب.");
                return;
            }
            var periods = _lastPayslips
                .Select(p => p.PeriodLabel)
                .Distinct(StringComparer.Ordinal).ToList();
            if (periods.Count != 1)
            {
                SetError("المسير المحسوب فيه أكثر من فترة؛ "
                    + "احفظ كل فترة وحدها.");
                return;
            }
            if (_lastPayslips.GroupBy(p => p.EmployeeId)
                    .Any(g => g.Count() > 1))
            {
                SetError("موظف مكرر في المسير المحسوب؛ "
                    + "صحّحه قبل الحفظ.");
                return;
            }
            foreach (var slip in _lastPayslips)
            {
                if (slip.Lines.GroupBy(
                            l => (l.Label, l.Kind))
                        .Any(g => g.Count() > 1)
                    || slip.Lines.Any(l => l.Amount < 0))
                {
                    SetError($"بنود قسيمة {slip.EmployeeName} "
                        + "فيها اسم ونوع مكرران أو مبلغ سالب؛ "
                        + "لم يُحفظ المسير.");
                    return;
                }
            }
            try
            {
                using var db = CreateContext();
                var now = DateTime.UtcNow;
                var run = db.Set<Plan4HrPayrollRunEntity>()
                    .Include(r => r.Payslips)
                    .FirstOrDefault(r =>
                        r.CompanyId == Plan4CompanyId
                        && r.PeriodLabel == periods[0]);
                if (run == null)
                {
                    run = new Plan4HrPayrollRunEntity
                    {
                        CompanyId = Plan4CompanyId,
                        PeriodLabel = periods[0],
                        Status = 0,
                        RowVersion = 1,
                        CreatedAtUtc = now
                    };
                    db.Set<Plan4HrPayrollRunEntity>().Add(run);
                }
                else
                {
                    db.Set<Plan4HrPayslipEntity>()
                        .RemoveRange(run.Payslips.ToList());
                    run.Payslips.Clear();
                }
                run.Status = 0;
                run.RowVersion++;
                run.UpdatedAtUtc = now;
                foreach (var slip in _lastPayslips)
                {
                    var payslip = new Plan4HrPayslipEntity
                    {
                        EmployeeRef = slip.EmployeeId,
                        EmployeeName = slip.EmployeeName,
                        BaseSalary = slip.BaseSalary,
                        TotalEarnings = slip.TotalEarnings,
                        GrossPay = slip.GrossPay,
                        TotalDeductions = slip.TotalDeductions,
                        NetPay = slip.NetPay,
                        TotalEmployerCosts =
                            slip.TotalEmployerCosts,
                        TotalEmploymentCost =
                            slip.TotalEmploymentCost,
                        RowVersion = 1,
                        CreatedAtUtc = now, UpdatedAtUtc = now
                    };
                    int lineNumber = 1;
                    foreach (var line in slip.Lines)
                        payslip.Lines.Add(
                            new Plan4HrPayslipLineEntity
                            {
                                LineNumber = lineNumber++,
                                Label = line.Label,
                                Kind = (int)line.Kind,
                                FixedAmount = line.FixedAmount,
                                Percent = line.Percent,
                                PercentBaseAmount =
                                    line.PercentBaseAmount,
                                ComputedAmount = line.Amount
                            });
                    run.Payslips.Add(payslip);
                }
                db.SaveChanges();
                // المسير صار محفوظًا بكياناته؛ مسودة
                // الصفحة تُحذف حتى لا تُسترجع وتُحفظ ثانية.
                Plan4MetaJsonStore.Save(
                    db, PayrollDraftSectionName, null);
                SetStatus($"حُفظ مسير رواتب فترة {periods[0]} "
                    + $"مسودة دائمة بـ{_lastPayslips.Count} "
                    + "قسيمة وبنودها المدخلة؛ لا قيد ولا دفع "
                    + "ولا اعتماد حدث هنا.");
            }
            catch (Exception ex)
            {
                SetError("لم يُحفظ مسير الرواتب دائمًا: "
                    + ex.Message);
            }
        }

        // ---------- الشركاء ----------

        /// <summary>
        /// بوابة وضع معاينة الشركاء الصريح (مهمة 30):
        /// مطفأ افتراضيًا، وكل تعديل ذاكري على بيانات
        /// الشركاء المحمّلة حقيقيًا ممنوع حتى يفعّله
        /// المستخدم قصدًا وهو موسوم أنه لا يُحفظ.
        /// الحساب والعرض لا يحتاجان الوضع.
        /// </summary>
        private bool RequirePartnerPreviewMode()
        {
            if (PartnerPreviewModeCheck.IsChecked == true)
                return true;
            SetError(
                "تعديلات الشركاء معاينة ذاكرية لا تُحفظ في "
                + "جداول الشركاء ولا تبقى بعد إغلاق الصفحة؛ "
                + "فعّل «وضع معاينة الشركاء» الصريح أعلى "
                + "التبويب أولًا إن قصدت المعاينة فعلًا.");
            PartnerPreviewModeCheck.Focus();
            return false;
        }

        private bool PartnerExists(int partnerId, TextBox box)
        {
            if (_partners.Any(p => p.PartnerId == partnerId))
                return true;
            SetError($"الشريك {partnerId} غير مضاف بعد؛ أضفه "
                + "في قسم الشركاء أولًا.");
            box.Focus();
            return false;
        }

        private void AddPartner_Click(object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            if (!TryPartnerId(PartnerIdBox, "رقم الشريك",
                    out int partnerId))
                return;
            string name = RequiredText(PartnerNameBox);
            if (name.Length == 0)
            {
                SetError("أدخل اسم الشريك.");
                PartnerNameBox.Focus();
                return;
            }
            if (_partners.Any(p => p.PartnerId == partnerId))
            {
                SetError($"رقم الشريك {partnerId} مضاف أصلًا.");
                return;
            }
            _partners.Add(new Plan4Partner(partnerId, name));
            RefreshPartnerGrids();
            SetStatus($"أُضيف الشريك {name} في معاينة الصفحة فقط ولا يُحفظ في جداول الشركاء. احفظ افتتاحيه إن "
                + "كان له رصيد قبل أقدم حركة، وإلا بدأ من صفر.");
        }

        private void SaveOpening_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            if (!TryPartnerId(PartnerIdBox, "رقم الشريك",
                    out int partnerId)
                || !PartnerExists(partnerId, PartnerIdBox)
                || !TryDecimal(OpeningCapitalBox,
                    "رأس المال الافتتاحي", out decimal capital)
                || !TryDecimal(OpeningCurrentBox,
                    "الجاري الافتتاحي", out decimal current))
                return;
            _openings.RemoveAll(o => o.PartnerId == partnerId);
            _openings.Add(new Plan4OpeningBalances(
                partnerId, capital, current));
            RefreshPartnerGrids();
            SetStatus($"حُفظ الافتتاحي المدخل للشريك {partnerId} "
                + "في معاينة الصفحة فقط ولا يُحفظ في جداول الشركاء.");
        }

        private void RemovePartner_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            int index = PartnersGrid.SelectedIndex;
            if (index < 0 || index >= _partners.Count)
            {
                SetError("حدّد شريكًا في الجدول أولًا.");
                return;
            }
            int partnerId = _partners[index].PartnerId;
            if (_movements.Any(m => m.PartnerId == partnerId)
                || _currentEntries.Any(en => en.PartnerId == partnerId)
                || _shareSlices.Any(s => s.PartnerId == partnerId))
            {
                SetError("للشريك حركات أو قيود أو أسهم مدخلة؛ "
                    + "احذفها أولًا حتى لا تتيتم.");
                return;
            }
            _partners.RemoveAt(index);
            _openings.RemoveAll(o => o.PartnerId == partnerId);
            _workCompensation.Remove(partnerId);
            RefreshPartnerGrids();
            RefreshWorkCompText();
            SetStatus("تم حذف الشريك وافتتاحيه من المعاينة.");
        }

        private void AddMovement_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            if (!TryPartnerId(MovementPartnerIdBox,
                    "رقم الشريك (رأس مال)", out int partnerId)
                || !PartnerExists(partnerId, MovementPartnerIdBox)
                || !TryDate(MovementDatePicker, "تاريخ الحركة",
                    out DateOnly date)
                || !TryDecimal(MovementAmountBox,
                    "مبلغ حركة رأس المال", out decimal amount))
                return;
            string id;
            do { id = $"CAP-{++_movementSeq}"; }
            while (_movements.Any(m => m.Id == id));
            string description =
                RequiredText(MovementDescriptionBox);
            _movements.Add(new Plan4CapitalMovement(
                id, partnerId, date,
                SelectedTag<Plan4CapitalMovementKind>(
                    MovementKindCombo),
                amount,
                description.Length == 0 ? null : description));
            RefreshPartnerGrids();
            SetStatus($"أُضيفت حركة رأس المال {id} في معاينة الصفحة فقط ولا تُحفظ.");
        }

        private void RemoveMovement_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            RemoveSelected(MovementsGrid, _movements,
                RefreshPartnerGrids, "حركة رأس المال");
        }

        private void AddCurrentEntry_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            if (!TryPartnerId(CurrentPartnerIdBox,
                    "رقم الشريك (جارٍ)", out int partnerId)
                || !PartnerExists(partnerId, CurrentPartnerIdBox)
                || !TryDate(CurrentDatePicker, "تاريخ القيد",
                    out DateOnly date)
                || !TryDecimal(CurrentAmountBox,
                    "مبلغ قيد الجاري", out decimal amount))
                return;
            string id;
            do { id = $"CUR-{++_currentEntrySeq}"; }
            while (_currentEntries.Any(en => en.Id == id));
            string description = RequiredText(CurrentDescriptionBox);
            _currentEntries.Add(new Plan4CurrentEntry(
                id, partnerId, date,
                SelectedTag<Plan4CurrentEntryKind>(CurrentKindCombo),
                amount,
                description.Length == 0 ? null : description));
            RefreshPartnerGrids();
            SetStatus($"أُضيف قيد الجاري {id} في معاينة الصفحة فقط ولا يُحفظ.");
        }

        private void RemoveCurrentEntry_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            RemoveSelected(CurrentEntriesGrid, _currentEntries,
                RefreshPartnerGrids, "قيد الجاري");
        }

        private void AddShareSlice_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            if (!TryPartnerId(SharePartnerIdBox,
                    "رقم الشريك (أسهم)", out int partnerId)
                || !PartnerExists(partnerId, SharePartnerIdBox)
                || !TryDecimal(ShareSharesBox,
                    "عدد الأسهم", out decimal shares)
                || !TryDate(ShareFromPicker, "سريان الأسهم من",
                    out DateOnly from))
                return;
            DateOnly? toExclusive = ShareToPicker.SelectedDate == null
                ? null
                : DateOnly.FromDateTime(ShareToPicker.SelectedDate.Value);
            if (toExclusive is { } to && to <= from)
            {
                SetError("نهاية سريان الأسهم يجب أن تكون بعد "
                    + "بدايتها (وهي غير شاملة).");
                return;
            }
            _shareSlices.Add(new Plan4ShareSlice(
                partnerId, shares, from, toExclusive));
            RefreshPartnerGrids();
            SetStatus($"أُضيفت شريحة أسهم للشريك {partnerId} في معاينة الصفحة فقط ولا تُحفظ.");
        }

        private void RemoveShareSlice_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            RemoveSelected(SharesGrid, _shareSlices,
                RefreshPartnerGrids, "شريحة الأسهم");
        }

        private void RefreshPartnerGrids()
        {
            _partnerRows.Clear();
            // ترتيب العرض = ترتيب القائمة حتى يطابق حذف المحدد
            // بالفهرس الشريك المعروض فعلًا.
            foreach (var p in _partners)
            {
                var opening = _openings
                    .FirstOrDefault(o => o.PartnerId == p.PartnerId);
                _partnerRows.Add(new HpPartnerRow(
                    p.PartnerId, p.Name,
                    opening?.Capital ?? 0m,
                    opening?.Current ?? 0m));
            }
            _movementRows.Clear();
            foreach (var m in _movements)
                _movementRows.Add(new HpMovementRow(
                    m.Id, m.PartnerId, m.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    CapitalKindLabel(m.Kind), m.SignedAmount,
                    m.Description ?? string.Empty));
            _currentEntryRows.Clear();
            foreach (var en in _currentEntries)
                _currentEntryRows.Add(new HpCurrentEntryRow(
                    en.Id, en.PartnerId,
                    en.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    CurrentKindLabel(en.Kind), en.SignedAmount,
                    en.Description ?? string.Empty));
            _shareRows.Clear();
            foreach (var s in _shareSlices)
                _shareRows.Add(new HpShareRow(
                    s.PartnerId, s.Shares,
                    s.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    s.ToExclusive?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        ?? "لنهاية الفترة"));
        }

        private bool TryPartnerPeriod(out Plan4Period period)
        {
            period = null!;
            if (!TryDate(PartnerPeriodFromPicker, "بداية الفترة",
                    out DateOnly from)
                || !TryDate(PartnerPeriodToPicker, "نهاية الفترة",
                    out DateOnly to))
                return false;
            if (to < from)
            {
                SetError("نهاية فترة الشركاء قبل بدايتها.");
                return false;
            }
            if (_partners.Count == 0)
            {
                SetError("أضف شريكًا واحدًا على الأقل أولًا.");
                return false;
            }
            period = new Plan4Period(from, to);
            return true;
        }

        private void BuildStatements_Click(
            object sender, RoutedEventArgs e)
        {
            if (!TryPartnerPeriod(out Plan4Period period)) return;
            try
            {
                var statements = Plan4PartnerLedger.BuildStatements(
                    period, _partners, _openings, _movements,
                    _currentEntries);
                _statementRows.Clear();
                _statementLineRows.Clear();
                foreach (var s in statements)
                {
                    _statementRows.Add(new HpStatementRow(
                        s.Name, s.OpeningCapital,
                        s.CapitalContributed, s.CapitalReturned,
                        s.ClosingCapital, s.OpeningCurrent,
                        s.ProfitCredited, s.LossDebited,
                        s.WorkCompensationCredited,
                        s.InterestOnCapitalCredited, s.CashDrawings,
                        s.GoodsDrawn, s.AdjustmentsNet,
                        s.ClosingCurrent, s.TotalEquity,
                        s.AvailableForDrawings,
                        s.CurrentIsDebit
                            ? "الجاري مدين على الشريك" : string.Empty));
                    foreach (var line in s.Lines)
                        _statementLineRows.Add(new HpStatementLineRow(
                            s.Name, line.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            line.Account == Plan4PartnerAccount.Capital
                                ? "رأس مال" : "جارٍ",
                            StatementKindLabel(line.KindCode),
                            line.SignedAmount,
                            line.CapitalBalanceAfter,
                            line.CurrentBalanceAfter,
                            line.Description ?? string.Empty));
                }
                SetStatus($"بُنيت كشوف {statements.Count} شريك عن "
                    + $"{period.From:yyyy-MM-dd} إلى "
                    + $"{period.ToInclusive:yyyy-MM-dd}؛ رأس المال "
                    + "والجاري منفصلان كما أدخلتهما.");
            }
            catch (ArgumentException ex)
            {
                SetError(ex.Message);
            }
        }

        private static string StatementKindLabel(string kindCode) =>
            kindCode switch
            {
                nameof(Plan4CapitalMovementKind.Contribution) =>
                    "مساهمة رأس مال",
                nameof(Plan4CapitalMovementKind.ReturnOfCapital) =>
                    "رد رأس مال",
                nameof(Plan4CurrentEntryKind.ProfitShare) =>
                    "نصيب ربح",
                nameof(Plan4CurrentEntryKind.LossShare) =>
                    "نصيب خسارة",
                nameof(Plan4CurrentEntryKind.WorkCompensation) =>
                    "مقابل عمل",
                nameof(Plan4CurrentEntryKind.InterestOnCapital) =>
                    "فائدة/عائد على رأس المال",
                nameof(Plan4CurrentEntryKind.Drawings) =>
                    "مسحوبات نقدية",
                nameof(Plan4CurrentEntryKind.GoodsDrawn) =>
                    "مسحوبات عينية",
                nameof(Plan4CurrentEntryKind.Adjustment) =>
                    "تسوية موقّعة",
                _ => kindCode
            };

        private void ShowDistribution(
            Plan4DistributionResult result, string summaryPrefix)
        {
            _distributionRows.Clear();
            foreach (var line in result.Lines)
                _distributionRows.Add(new HpDistributionRow(
                    line.Name, line.Weight, line.WeightPercent,
                    line.AverageBasisAmount, line.ExactAmount,
                    line.AllocatedAmount));
            DistributionSummaryText.Text =
                summaryPrefix
                + $"الموزّع {Money(result.TotalAllocated)} من "
                + $"{Money(result.NetProfit)}، غير الموزّع "
                + $"{Money(result.Undistributed)}"
                + (result.Warnings.Count > 0
                    ? ". تنبيهات: " + string.Join(" ", result.Warnings)
                    : ".");
        }

        private void Distribute_Click(
            object sender, RoutedEventArgs e)
        {
            if (!TryPartnerPeriod(out Plan4Period period)
                || !TryDecimal(NetProfitBox,
                    "صافي الربح", out decimal netProfit))
                return;
            try
            {
                var result = Plan4TimeWeightedDistribution.Distribute(
                    netProfit, period, _partners,
                    SelectedTag<Plan4ProfitWeightBasis>(
                        DistributionBasisCombo),
                    _openings, _movements, _shareSlices);
                _lastDistribution = result;
                _lastWasAppropriation = false;
                _appropriationRows.Clear();
                ShowDistribution(result, "توزيع مرجح زمنيًا: ");
                SetStatus(result.IsFullyAllocated
                    ? "وُزّع المبلغ كله بالقرش على الوزن الزمني."
                    : "بقي مبلغ غير موزّع معلن؛ راجع أساس الوزن "
                        + "المدخل ولا قيود حتى يُحسم.");
            }
            catch (ArgumentException ex)
            {
                SetError(ex.Message);
            }
        }

        private void AddWorkComp_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            if (!TryPartnerId(WorkCompPartnerIdBox,
                    "رقم شريك مقابل العمل", out int partnerId)
                || !PartnerExists(partnerId, WorkCompPartnerIdBox)
                || !TryDecimal(WorkCompAmountBox,
                    "مقابل عمل الفترة", out decimal amount))
                return;
            bool replaced = _workCompensation.ContainsKey(partnerId);
            _workCompensation[partnerId] = amount;
            RefreshWorkCompText();
            SetStatus((replaced ? "استُبدل" : "أُضيف")
                + $" مقابل عمل الشريك {partnerId} المدخل "
                + $"{Money(amount)}.");
        }

        private void ClearWorkComp_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            _workCompensation.Clear();
            RefreshWorkCompText();
            SetStatus("فُرّغ مقابل العمل المدخل.");
        }

        private void RefreshWorkCompText()
        {
            WorkCompText.Text = _workCompensation.Count == 0
                ? "مقابل العمل المدخل: لا شيء."
                : "مقابل العمل المدخل: " + string.Join("؛ ",
                    _workCompensation
                        .OrderBy(kv => kv.Key)
                        .Select(kv =>
                            $"شريك {kv.Key}: {Money(kv.Value)}"))
                    + ".";
        }

        private void DistributeAppropriations_Click(
            object sender, RoutedEventArgs e)
        {
            if (!TryPartnerPeriod(out Plan4Period period)
                || !TryDecimal(NetProfitBox,
                    "صافي الربح قبل الاعتمادات",
                    out decimal netProfit)
                || !TryOptionalDecimal(InterestRateBox,
                    "نسبة فائدة رأس المال السنوية",
                    out decimal? rate))
                return;
            try
            {
                // فارغ النسبة يعني صراحة بلا فائدة، لا نسبة مخترعة.
                var result = Plan4TimeWeightedDistribution
                    .DistributeWithAppropriations(
                        netProfit, period, _partners,
                        SelectedTag<Plan4ProfitWeightBasis>(
                            DistributionBasisCombo),
                        _openings, _movements, _shareSlices,
                        _workCompensation, rate ?? 0m);
                _lastAppropriation = result;
                _lastWasAppropriation = true;
                _appropriationRows.Clear();
                foreach (var line in result.Lines)
                    _appropriationRows.Add(new HpAppropriationRow(
                        line.Name, line.WorkCompensation,
                        line.InterestOnCapital,
                        line.ResidualProfitShare,
                        line.TotalCreditedToCurrent));
                ShowDistribution(result.ResidualDistribution,
                    $"اعتمادات: مقابل عمل "
                    + $"{Money(result.TotalWorkCompensation)} وفائدة "
                    + $"{Money(result.TotalInterestOnCapital)}"
                    + (rate == null
                        ? " (بلا فائدة لأن النسبة فارغة)" : string.Empty)
                    + $"، والربح المتبقي "
                    + $"{Money(result.ResidualProfit)} وُزّع مرجحًا "
                    + "زمنيًا: ");
                SetStatus("حُسب التوزيع باعتمادات مدخلة فقط؛ "
                    + "مقابل العمل والفائدة اعتماد من الربح لا "
                    + "مصروف مخصوم أصلًا.");
            }
            catch (ArgumentException ex)
            {
                SetError(ex.Message);
            }
        }

        private void CalculateInterest_Click(
            object sender, RoutedEventArgs e)
        {
            if (!TryPartnerPeriod(out Plan4Period period)
                || !TryDecimal(InterestRateBox,
                    "نسبة فائدة رأس المال السنوية المدخلة",
                    out decimal rate))
                return;
            try
            {
                var result = Plan4TimeWeightedDistribution
                    .CalculateInterestOnCapital(
                        period, _partners, rate, _openings, _movements);
                _interestRows.Clear();
                foreach (var line in result.Lines)
                    _interestRows.Add(new HpInterestRow(
                        line.Name, line.CapitalDays,
                        line.AverageCapital, line.ExactInterest,
                        line.InterestAmount));
                DistributionSummaryText.Text =
                    $"فائدة رأس مال بنسبة سنوية مدخلة {Money(rate)}٪ "
                    + $"عن الفترة: المجموع {Money(result.TotalInterest)} "
                    + "مقرّبًا للقرش سطرًا سطرًا.";
                SetStatus("حُسبت الفائدة بالنسبة المدخلة صراحة فقط.");
            }
            catch (ArgumentException ex)
            {
                SetError(ex.Message);
            }
        }

        private void GenerateCurrentEntries_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequirePartnerPreviewMode()) return;
            string prefix = RequiredText(GeneratedEntryPrefixBox);
            if (prefix.Length == 0)
            {
                SetError("أدخل بادئة معرفات القيود المولدة.");
                GeneratedEntryPrefixBox.Focus();
                return;
            }
            if (!TryDate(GeneratedEntryDatePicker, "تاريخ القيد",
                    out DateOnly entryDate))
                return;
            try
            {
                IReadOnlyList<Plan4CurrentEntry> generated;
                if (_lastWasAppropriation
                    && _lastAppropriation != null)
                    generated = Plan4TimeWeightedDistribution
                        .ToCurrentEntries(
                            _lastAppropriation, entryDate, prefix);
                else if (_lastDistribution != null)
                    generated = Plan4TimeWeightedDistribution
                        .ToCurrentEntries(
                            _lastDistribution, entryDate, prefix);
                else
                {
                    SetError("وزّع أولًا (توزيعًا أو باعتمادات) ثم "
                        + "ولّد قيوده.");
                    return;
                }
                var duplicate = generated.FirstOrDefault(g =>
                    _currentEntries.Any(en => en.Id == g.Id));
                if (duplicate != null)
                {
                    SetError($"المعرف المولد «{duplicate.Id}» موجود "
                        + "أصلًا؛ غيّر البادئة حتى لا يتكرر قيد.");
                    return;
                }
                _currentEntries.AddRange(generated);
                RefreshPartnerGrids();
                SetStatus($"وُلّدت {generated.Count} قيود جارٍ "
                    + "وأُضيفت لمعاينة الصفحة فقط، بلا حفظ ولا "
                    + "قيد فعلي. ابنِ الكشوف لترى أثرها.");
            }
            catch (Exception ex) when (
                ex is ArgumentException
                || ex is InvalidOperationException)
            {
                SetError(ex.Message);
            }
        }

        private void EvaluateDrawings_Click(
            object sender, RoutedEventArgs e)
        {
            if (!TryPartnerId(DrawingsPartnerIdBox,
                    "رقم شريك المسحوبات", out int partnerId)
                || !PartnerExists(partnerId, DrawingsPartnerIdBox)
                || !TryDecimal(DrawingsAmountBox,
                    "مبلغ المسحوبات المقترحة", out decimal amount)
                || !TryDate(DrawingsDatePicker,
                    "تاريخ المسحوبات", out DateOnly proposedDate)
                || !TryDate(DrawingsAsOfPicker,
                    "تاريخ الفحص", out DateOnly asOf)
                || !TryOptionalDecimal(DrawingsMonthlyLimitBox,
                    "الحد الشهري للمسحوبات", out decimal? limit))
                return;
            try
            {
                decimal openingCurrent = _openings
                    .FirstOrDefault(o => o.PartnerId == partnerId)
                    ?.Current ?? 0m;
                // المنطق يشترط قيود هذا الشريك وحده.
                var ownEntries = _currentEntries
                    .Where(en => en.PartnerId == partnerId).ToList();
                var decision = Plan4PartnerLedger.EvaluateDrawings(
                    partnerId, amount, proposedDate, asOf,
                    openingCurrent, ownEntries,
                    new Plan4DrawingsPolicy(
                        limit,
                        DrawingsAllowOverdrawCheck.IsChecked == true,
                        DrawingsAllowExceedCheck.IsChecked == true));
                DrawingsResultText.Text =
                    (decision.IsAllowed
                        ? "مسموحة بالسياسة المدخلة. "
                        : "غير مسموحة بالسياسة المدخلة. ")
                    + $"الجاري قبلها {Money(decision.CurrentBalanceBefore)}"
                    + $" وبعدها {Money(decision.CurrentBalanceAfter)}، "
                    + $"مسحوبات الشهر قبلها "
                    + $"{Money(decision.DrawnInMonthBefore)} وبعدها "
                    + $"{Money(decision.DrawnInMonthAfter)}"
                    + (decision.MonthlyLimitRemainingAfter is { } left
                        ? $"، المتبقي من الحد الشهري {Money(left)}"
                        : string.Empty)
                    + (decision.Errors.Count > 0
                        ? ". أخطاء مانعة: "
                            + string.Join(" ", decision.Errors)
                        : string.Empty)
                    + (decision.Warnings.Count > 0
                        ? ". تحذيرات معلنة: "
                            + string.Join(" ", decision.Warnings)
                        : string.Empty)
                    + ".";
                SetStatus("فُحصت المسحوبات بلا أي أثر جانبي "
                    + "ولا لمس لرأس المال.");
            }
            catch (ArgumentException ex)
            {
                SetError(ex.Message);
            }
        }
    }
}

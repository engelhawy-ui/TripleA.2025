using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات التنبيهات الذكية الحية (بند 9) — بيانات اصطناعية فقط.
    /// الباني نقي: مستحقات (رصيد سالب/أتعاب إشراف)، عقود قربت تخلص،
    /// تراخيص واقفة، وحالة «لا شيء»، وملخص واتساب بلا أرقام هواتف.
    /// </summary>
    public class SmartAlertsTests
    {
        private static readonly DateTime Today = new(2026, 12, 14);

        private static List<SmartAlert> Build(
            List<ClientBalanceInput>? clients = null,
            List<SupervisionReceivableInput>? supervision = null,
            List<ContractExpiryInput>? contracts = null,
            List<LicenseWorkflowInput>? licenses = null)
            => SmartAlertsBuilder.Build(
                clients ?? new List<ClientBalanceInput>(),
                supervision ?? new List<SupervisionReceivableInput>(),
                contracts ?? new List<ContractExpiryInput>(),
                licenses ?? new List<LicenseWorkflowInput>(),
                Today);

        [Fact]
        public void NothingDue_NoAlerts_AndWhatsAppSaysSo()
        {
            var alerts = Build(
                clients: new() { new(1, "عميل تجريبي", 5000m, Today.AddDays(-2)) },
                supervision: new() { new(1, "LIC-T-1", "عميل تجريبي", 0m, 0m) },
                contracts: new() { new("عقد ترخيص", 1, "LIC-T-1", "عميل تجريبي", Today.AddDays(90)) },
                licenses: new()
                {
                    new(1, "ترخيص تجريبي", "عميل تجريبي", "نشطة", 68m,
                        "المجمعة العشرية", "استلام المستند", "قيد التنفيذ",
                        Today.AddDays(5), Today.AddDays(-3))
                });

            Assert.Empty(alerts);
            var summary = SmartAlertsBuilder.BuildWhatsAppSummary(alerts, Today);
            Assert.Contains("لا توجد تنبيهات حاليًا", summary);
        }

        [Fact]
        public void NegativeClientBalance_IsReceivable_WithLastActivityDate()
        {
            var alerts = Build(clients: new()
            {
                new(7, "عميل مدين تجريبي", -12500m, new DateTime(2026, 12, 1)),
                new(8, "عميل صغير تجريبي", -300m, new DateTime(2026, 12, 10)),
                new(9, "عميل دائن تجريبي", 2000m, Today)
            });

            Assert.Equal(2, alerts.Count);
            var big = alerts.Single(a => a.Title.Contains("مدين"));
            Assert.Equal(SmartAlertKind.Receivable, big.Kind);
            Assert.Equal("مستحق", big.KindLabel);
            Assert.Equal(12500m, big.Amount);
            Assert.Equal(NotificationPriority.High, big.Priority); // ≥ 10,000
            Assert.Equal(new DateTime(2026, 12, 1), big.DueDate);
            Assert.Equal("آخر حركة", big.DueLabel);
            var small = alerts.Single(a => a.Title.Contains("صغير"));
            Assert.Equal(NotificationPriority.Medium, small.Priority);
        }

        [Fact]
        public void SupervisionRemainingFeesAndRecoverable_CombinedReceivable_NoInventedDueDate()
        {
            var alerts = Build(supervision: new()
            {
                new(3, "SUP-T-3", "عميل إشراف تجريبي", 8000m, 1500m),
                new(4, "SUP-T-4", "عميل محصّل تجريبي", -500m, 0m) // محصّل زيادة: لا تنبيه
            });

            var alert = Assert.Single(alerts);
            Assert.Equal(9500m, alert.Amount);
            Assert.Contains("أتعاب مستحقة غير محصّلة 8,000.00 ج.م", alert.Detail);
            Assert.Contains("مدفوع نيابةً عنه غير مسترد 1,500.00 ج.م", alert.Detail);
            Assert.Null(alert.DueDate); // لا تاريخ استحقاق مسجل — لا يُخترع
            Assert.Contains("—", alert.DueText);
        }

        [Fact]
        public void ContractExpiringSoon_AndRecentlyExpired_PrioritiesAndDueDate()
        {
            var alerts = Build(contracts: new()
            {
                new("عقد إشراف", 1, "SUP-T-1", "عميل تجريبي", Today.AddDays(5)),
                new("عقد ترخيص", 2, "LIC-T-2", "عميل تجريبي", Today.AddDays(25)),
                new("عقد", 3, "", "عميل تجريبي", Today.AddDays(-4)),
                new("عقد ترخيص", 4, "LIC-T-4", "عميل تجريبي", Today.AddDays(-60)), // خارج النافذة
                new("عقد ترخيص", 5, "LIC-T-5", "عميل تجريبي", Today.AddDays(31))   // خارج النافذة
            });

            Assert.Equal(3, alerts.Count);
            var expired = alerts.Single(a => a.Title.Contains("انتهى"));
            // المنتهي فعلًا تذكير متوسط بالتجديد/الإغلاق، لا
            // «عاجل جدًا» يتصدر الإشعارات ولوحة الصباح
            Assert.Equal(NotificationPriority.Medium, expired.Priority);
            Assert.Equal("متوسط", expired.PriorityLabel);
            Assert.Equal(Today.AddDays(-4), expired.DueDate);
            Assert.Contains("منذ 4 يوم", expired.Detail);
            var soon = alerts.Single(a => a.Title.Contains("SUP-T-1"));
            Assert.Equal(NotificationPriority.High, soon.Priority);
            Assert.Contains("يتبقى 5 يوم", soon.Detail);
            var later = alerts.Single(a => a.Title.Contains("LIC-T-2"));
            Assert.Equal(NotificationPriority.Medium, later.Priority);
            // الترتيب: العاجل (قرب ينتهي) قبل المتوسطين
            Assert.Equal(soon, alerts[0]);
            Assert.DoesNotContain(alerts,
                a => a.Priority == NotificationPriority.Critical);
        }

        [Fact]
        public void LicenseStalled_NoActivity_ShowsStageStepAndProgress()
        {
            var alerts = Build(licenses: new()
            {
                new(11, "ترخيص قطعة تجريبية", "عميل تجريبي", "نشطة", 68m,
                    "المجمعة العشرية", "استلام المستند", "قيد المراجعة",
                    null, Today.AddDays(-20)),
                new(12, "ترخيص حديث تجريبي", "عميل تجريبي", "نشطة", 10m,
                    "التجهيز", "الرسومات", "قيد التنفيذ", null, Today.AddDays(-2)),
                new(13, "ترخيص مكتمل تجريبي", "عميل تجريبي", "نشطة", 100m,
                    "الأخيرة", "الاستلام", "مكتملة", null, Today.AddDays(-90)),
                new(14, "ترخيص مغلق تجريبي", "عميل تجريبي", "مكتملة", 40m,
                    "التجهيز", "الرسومات", "قيد التنفيذ", null, Today.AddDays(-90))
            });

            var alert = Assert.Single(alerts);
            Assert.Equal(SmartAlertKind.LicenseStalled, alert.Kind);
            Assert.Equal("ترخيص واقف", alert.KindLabel);
            Assert.Equal(NotificationPriority.Medium, alert.Priority); // 20 يوم < 30
            Assert.Contains("المرحلة: المجمعة العشرية", alert.Detail);
            Assert.Contains("الخطوة الحالية: استلام المستند (قيد المراجعة)", alert.Detail);
            Assert.Contains("نسبة الإنجاز 68%", alert.Detail);
            Assert.Contains("آخر حركة منذ 20 يوم", alert.Detail);
            Assert.Equal(Today.AddDays(-20), alert.DueDate);
            Assert.Equal("آخر حركة", alert.DueLabel);
        }

        [Fact]
        public void LicenseStalled_OverdueStepOrCorrection_IsUrgentEvenWithRecentActivity()
        {
            var alerts = Build(licenses: new()
            {
                new(21, "ترخيص متأخر تجريبي", "عميل تجريبي", "نشطة", 50m,
                    "الفحص", "المعاينة", "قيد التنفيذ", Today.AddDays(-3), Today.AddDays(-1)),
                new(22, "ترخيص استيفاء تجريبي", "عميل تجريبي", "نشطة", 50m,
                    "الفحص", "الملاحظات", "مطلوب استيفاء", null, Today),
                new(23, "ترخيص واقف طويلًا تجريبي", "عميل تجريبي", "نشطة", 50m,
                    "الفحص", "المعاينة", "قيد التنفيذ", null, Today.AddDays(-45))
            });

            Assert.Equal(3, alerts.Count);
            Assert.All(alerts, a => Assert.Equal(NotificationPriority.High, a.Priority));
            var overdue = alerts.Single(a => a.Title.Contains("متأخر"));
            Assert.Equal("استحقاق الخطوة", overdue.DueLabel);
            Assert.Equal(Today.AddDays(-3), overdue.DueDate);
            Assert.Contains("تجاوزت الخطوة تاريخها المستحق منذ 3 يوم", overdue.Detail);
        }

        [Fact]
        public void WhatsAppSummary_GroupsTotalsAndNoPhoneNumbers()
        {
            var alerts = Build(
                clients: new() { new(7, "عميل مدين تجريبي", -12500m, new DateTime(2026, 12, 1)) },
                supervision: new() { new(3, "SUP-T-3", "عميل إشراف تجريبي", 8000m, 1500m) },
                contracts: new() { new("عقد إشراف", 1, "SUP-T-1", "عميل تجريبي", Today.AddDays(5)) },
                licenses: new()
                {
                    new(11, "ترخيص قطعة تجريبية", "عميل تجريبي", "نشطة", 68m,
                        "المجمعة العشرية", "استلام المستند", "قيد المراجعة",
                        null, Today.AddDays(-20))
                });

            var summary = SmartAlertsBuilder.BuildWhatsAppSummary(alerts, Today);

            Assert.Contains("ملخص تنبيهات المكتب — 2026-12-14", summary);
            Assert.Contains("مستحقات على العملاء (2):", summary);
            // الإجمالي بتعريف لوحة الصباح: رصيد العميل السالب فقط
            // (12500)، وباقي عقد الإشراف (9500) تفصيل لا يُضاف فوقه
            Assert.Contains("إجمالي المستحقات (أرصدة العملاء السالبة بتعريف لوحة الصباح، بلا إضافة باقي عقود الإشراف فوقها): 12,500.00 ج.م", summary);
            Assert.Contains("عقود قربت تخلص (1):", summary);
            Assert.Contains("تراخيص واقفة (1):", summary);
            // ملخص مجمّع لطرف ثالث: لا أسماء ولا أكواد ولا مبالغ فردية
            Assert.DoesNotContain("عميل مدين تجريبي", summary);
            Assert.DoesNotContain("SUP-T-3", summary);
            Assert.Contains("العدد: 2", summary);
            Assert.Contains("التفصيل بالأسماء في صفحة الإشعارات بالبرنامج.", summary);
            // لا أرقام هواتف: المدخلات لا تحملها، ولا نمط هاتف مصري في النص
            Assert.DoesNotContain("01", summary.Replace("2026-12-14", "").Replace("2026-12-01", "")
                .Replace("2026-12-19", "").Replace("2026-11-24", ""));
        }
    }
}

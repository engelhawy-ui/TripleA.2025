using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات البندين 15 و17 — منطق نقي ببيانات اصطناعية:
    /// سقف حجم النافذة على منطقة العمل، التأكيد الآمن (Enter =
    /// لا)، رسالة الخطأ العربية، وجهة الإشعار وإلغاء ازدواج
    /// انتهاء العقد مع التنبيه الحي، وتكرار المهمة وربطها.
    /// </summary>
    public class UiPackAndNotificationActionsTests
    {
        // ===== بند 15: سقف النافذة =====

        [Fact]
        public void CapSize_1600x950_OnLaptopWorkArea_IsCapped()
        {
            // لابتوب عادي: منطقة عمل 1366×728 تقريبًا
            var workArea = new WindowBounds(0, 0, 1366, 728);
            var (width, height) =
                WindowPlacementLogic.CapSizeToWorkArea(1600, 950, workArea);
            Assert.Equal(1366, width);
            Assert.Equal(728, height);
        }

        [Fact]
        public void CapSize_SmallerThanWorkArea_Unchanged()
        {
            var workArea = new WindowBounds(0, 0, 1920, 1040);
            var (width, height) =
                WindowPlacementLogic.CapSizeToWorkArea(1200, 800, workArea);
            Assert.Equal(1200, width);
            Assert.Equal(800, height);
        }

        [Fact]
        public void CapBounds_OffscreenWindow_PulledInsideWorkArea()
        {
            var workArea = new WindowBounds(0, 0, 1366, 728);
            var capped = WindowPlacementLogic.CapBoundsToWorkArea(
                new WindowBounds(900, 500, 1600, 950), workArea);
            Assert.Equal(1366, capped.Width);
            Assert.Equal(728, capped.Height);
            Assert.Equal(0, capped.Left);
            Assert.Equal(0, capped.Top);
        }

        [Fact]
        public void CapBounds_SecondMonitorWorkArea_KeepsLargeWindow()
        {
            // شاشة ثانية كبيرة يسار الرئيسية: حدودها سالبة البداية
            var workArea = new WindowBounds(-1920, 0, 1920, 1040);
            var bounds = new WindowBounds(-1800, 50, 1600, 950);
            var capped = WindowPlacementLogic.CapBoundsToWorkArea(bounds, workArea);
            Assert.Equal(bounds, capped);
        }

        [Fact]
        public void CapSize_InvalidWorkArea_LeavesSize()
        {
            var (width, height) = WindowPlacementLogic.CapSizeToWorkArea(
                1600, 950, new WindowBounds(0, 0, 0, 0));
            Assert.Equal(1600, width);
            Assert.Equal(950, height);
        }

        // ===== بند 15: التأكيد الآمن والخطأ العربي والتاريخ =====

        [Fact]
        public void SafeConfirm_EnterAndEscapeMeanNo()
        {
            Assert.False(SafeConfirmLogic.EnterMeansYes);
            Assert.False(SafeConfirmLogic.EscapeMeansYes);
            Assert.False(SafeConfirmLogic.DefaultIsYes);
            // لا نعم إلا بضغط زر نعم صراحة
            Assert.False(SafeConfirmLogic.IsAffirmative(true, yesClicked: false));
            Assert.False(SafeConfirmLogic.IsAffirmative(false, yesClicked: true));
            Assert.False(SafeConfirmLogic.IsAffirmative(null, yesClicked: false));
            Assert.True(SafeConfirmLogic.IsAffirmative(true, yesClicked: true));
        }

        [Fact]
        public void ArabicError_SaysWhatHappenedAndWhatToDo()
        {
            string message = ArabicError.Format(
                "حذف الإشعار", new InvalidOperationException("boom"));
            Assert.Contains("ما حدث: تعذّر حذف الإشعار.", message);
            Assert.Contains("ما تفعل:", message);
            Assert.Contains("boom", message); // التفاصيل لا تضيع
        }

        [Fact]
        public void ArabicDate_IsUnambiguousYearFirst()
        {
            Assert.Equal("2026-04-03", ArabicDate.Format(new DateTime(2026, 4, 3)));
            Assert.Equal("2026-04-03 14:30",
                ArabicDate.FormatWithTime(new DateTime(2026, 4, 3, 14, 30, 0)));
            Assert.Equal("—", ArabicDate.Format((DateTime?)null));
        }

        // ===== بند 17: وجهة الإشعار =====

        [Theory]
        [InlineData("Client", NotificationTargetKind.Client)]
        [InlineData("LicenseContract", NotificationTargetKind.LicenseContract)]
        [InlineData("SupervisionContract", NotificationTargetKind.SupervisionContract)]
        [InlineData("Contract", NotificationTargetKind.LegacyContract)]
        [InlineData("Employee", NotificationTargetKind.Employee)]
        [InlineData("SiteProject", NotificationTargetKind.SiteProject)]
        [InlineData("SupplierBalance", NotificationTargetKind.Supplier)]
        public void StoredNotification_TargetFromRelatedEntity(
            string relatedType, NotificationTargetKind expected)
        {
            var notification = new Notification
            {
                Title = "تجريبي",
                RelatedEntityType = relatedType,
                RelatedEntityId = 42
            };
            var target = NotificationTarget.FromStored(notification);
            Assert.NotNull(target);
            Assert.Equal(expected, target!.Kind);
            Assert.Equal(42, target.Id);
            Assert.True(target.OpensExactItem);
        }

        [Fact]
        public void StoredNotification_StageUsesProjectIdFromActionUrl()
        {
            // RelatedEntityId هنا رقم المرحلة، والمشروع في الرابط
            var notification = new Notification
            {
                Title = "تأخر مرحلة",
                Type = NotificationType.SiteStageDelayed,
                RelatedEntityType = "SiteProjectStage",
                RelatedEntityId = 99,
                ActionUrl = "ProjectDetails?id=7",
                ActionButtonText = "رؤية المشروع"
            };
            var target = NotificationTarget.FromStored(notification);
            Assert.Equal(NotificationTargetKind.SiteProject, target!.Kind);
            Assert.Equal(7, target.Id);
        }

        [Fact]
        public void StoredNotification_GeneralReminder_HasNoTarget()
        {
            var notification = new Notification
            {
                Title = "تذكير يدوي",
                Type = NotificationType.General
            };
            Assert.Null(NotificationTarget.FromStored(notification));
        }

        [Fact]
        public void StoredNotification_TreasuryShortage_OpensTreasury()
        {
            var notification = new Notification
            {
                Title = "عجز خزينة",
                Type = NotificationType.TreasuryShortage
            };
            var target = NotificationTarget.FromStored(notification);
            Assert.Equal(NotificationTargetKind.Treasury, target!.Kind);
        }

        [Fact]
        public void SmartAlert_CarriesTarget()
        {
            var today = new DateTime(2026, 12, 14);
            var alerts = SmartAlertsBuilder.Build(
                new List<ClientBalanceInput> { new(5, "عميل تجريبي", -100m, today) },
                new List<SupervisionReceivableInput>(),
                new List<ContractExpiryInput>
                {
                    new("عقد ترخيص", 9, "LIC-T-9", "عميل تجريبي", today.AddDays(3),
                        NotificationTargetKind.LicenseContract)
                },
                new List<LicenseWorkflowInput>
                {
                    new(11, "ترخيص تجريبي", "عميل تجريبي", "نشطة", 50m,
                        null, null, null, null, today.AddDays(-40))
                },
                today);

            Assert.Equal(3, alerts.Count);
            Assert.All(alerts, a => Assert.NotNull(a.Target));
            Assert.Contains(alerts, a =>
                a.Target!.Kind == NotificationTargetKind.Client && a.Target.Id == 5);
            Assert.Contains(alerts, a =>
                a.Target!.Kind == NotificationTargetKind.LicenseContract && a.Target.Id == 9);
            Assert.Contains(alerts, a =>
                a.Target!.Kind == NotificationTargetKind.LicenseWorkflow && a.Target.Id == 11);
        }

        // ===== بند 17: إلغاء ازدواج انتهاء العقد =====

        private static SmartAlert LiveContractAlert(int contractId) =>
            new(SmartAlertKind.ContractExpiring, NotificationPriority.High,
                "عقد ترخيص قرب ينتهي", "تفاصيل", null,
                new DateTime(2026, 12, 20), "تاريخ الانتهاء")
            {
                Target = new NotificationTarget(
                    NotificationTargetKind.LicenseContract, contractId, "فتح العقد")
            };

        [Fact]
        public void UnreadStoredContractExpiry_DuplicateOfLive_IsHiddenNotDeleted()
        {
            var duplicate = new Notification
            {
                Id = 1, Title = "انتهاء عقد ترخيص",
                Type = NotificationType.ContractExpiring,
                RelatedEntityType = "LicenseContract", RelatedEntityId = 9,
                IsRead = false
            };
            var other = new Notification
            {
                Id = 2, Title = "انتهاء رصيد",
                Type = NotificationType.BalanceExhausted,
                RelatedEntityType = "Client", RelatedEntityId = 5,
                IsRead = false
            };

            var (visible, hidden) = NotificationTarget.HideLiveDuplicates(
                new[] { duplicate, other }, new[] { LiveContractAlert(9) });

            Assert.Equal(1, hidden);
            Assert.Single(visible);
            Assert.Equal(2, visible[0].Id);
        }

        [Fact]
        public void ReadStoredContractExpiry_IsHistory_KeptVisible()
        {
            var read = new Notification
            {
                Id = 1, Title = "انتهاء عقد ترخيص",
                Type = NotificationType.ContractExpiring,
                RelatedEntityType = "LicenseContract", RelatedEntityId = 9,
                IsRead = true
            };
            Assert.False(NotificationTarget.IsSupersededByLiveAlert(
                read, new[] { LiveContractAlert(9) }));
        }

        [Fact]
        public void StoredContractExpiry_OtherContract_NotHidden()
        {
            var stored = new Notification
            {
                Id = 1, Title = "انتهاء عقد ترخيص",
                Type = NotificationType.ContractExpiring,
                RelatedEntityType = "LicenseContract", RelatedEntityId = 10,
                IsRead = false
            };
            Assert.False(NotificationTarget.IsSupersededByLiveAlert(
                stored, new[] { LiveContractAlert(9) }));
        }

        // ===== بند 17: تكرار المهمة وربطها =====

        [Theory]
        [InlineData(TodoRecurrence.Daily, "2026-12-15")]
        [InlineData(TodoRecurrence.Weekly, "2026-12-21")]
        [InlineData(TodoRecurrence.Monthly, "2027-01-14")]
        public void NextDueDate_FromDueDate(TodoRecurrence recurrence, string expected)
        {
            var due = new DateTime(2026, 12, 14);
            var next = TodoRecurrenceLogic.NextDueDate(due, recurrence, due);
            Assert.Equal(expected, ArabicDate.Format(next!.Value));
        }

        [Fact]
        public void NextDueDate_LateCompletion_SkipsPastOccurrences()
        {
            // يومية استحقت 10 وأُكملت 14: التالية 15 لا 11 الماضية
            var next = TodoRecurrenceLogic.NextDueDate(
                new DateTime(2026, 12, 10), TodoRecurrence.Daily,
                new DateTime(2026, 12, 14));
            Assert.Equal(new DateTime(2026, 12, 15), next);
        }

        [Fact]
        public void NextDueDate_MonthlyEndOfMonth_Clamps()
        {
            var next = TodoRecurrenceLogic.NextDueDate(
                new DateTime(2026, 1, 31), TodoRecurrence.Monthly,
                new DateTime(2026, 1, 31));
            Assert.Equal(new DateTime(2026, 2, 28), next);
        }

        [Fact]
        public void BuildNext_KeepsLinkAndRecurrence_MarksSource()
        {
            var completed = new TodoItem
            {
                Id = 3,
                Title = "مراجعة أسبوعية تجريبية",
                DueDate = new DateTime(2026, 12, 14),
                ClientId = 5,
                SiteProjectId = 7,
                Recurrence = TodoRecurrence.Weekly,
                IsCompleted = true,
                RolloverCount = 2
            };
            var next = TodoRecurrenceLogic.BuildNext(completed, new DateTime(2026, 12, 14));

            Assert.NotNull(next);
            Assert.Equal(new DateTime(2026, 12, 21), next!.DueDate);
            Assert.Equal(5, next.ClientId);
            Assert.Equal(7, next.SiteProjectId);
            Assert.Equal(TodoRecurrence.Weekly, next.Recurrence);
            Assert.Equal(3, next.RecurrenceSourceId);
            Assert.False(next.IsCompleted);
            Assert.Equal(0, next.RolloverCount);
        }

        [Fact]
        public void BuildNext_NoRecurrence_NoNext()
        {
            var completed = new TodoItem
            {
                Id = 1, Title = "مرة واحدة",
                DueDate = new DateTime(2026, 12, 14),
                Recurrence = TodoRecurrence.None
            };
            Assert.Null(TodoRecurrenceLogic.BuildNext(
                completed, new DateTime(2026, 12, 14)));
        }

        [Fact]
        public void LinkLabel_ShowsClientProjectAndRecurrence()
        {
            var task = new TodoItem
            {
                Title = "تجريبية",
                ClientId = 5, ClientName = "عميل تجريبي",
                SiteProjectId = 7, SiteProjectName = "مشروع تجريبي",
                Recurrence = TodoRecurrence.Monthly
            };
            Assert.Contains("العميل: عميل تجريبي", task.LinkLabel);
            Assert.Contains("المشروع: مشروع تجريبي", task.LinkLabel);
            Assert.Contains("تتكرر شهريًا", task.LinkLabel);
            Assert.True(task.HasLinkLabel);
        }
    }
}

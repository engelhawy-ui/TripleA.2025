using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.PlatformReliability;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.WebApi;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// موثوقية المنصة والخزينة الموثقة — الأساس النقي للناقص فقط: عقد تحديث
    /// موقع ويب/موبايل، توثيق خزينة بمستند، حارس رفع نسخة
    /// سحابي، تدقيق مصفوفة مسار × دور، وتصنيف أعمدة decimal.
    /// الموجود أصلًا (تشفير نسخ/تجربة استعادة/سلسلة تجزئة
    /// تدقيق/مزامنة Drive) لا يُعاد اختباره هنا. بيانات
    /// اصطناعية فقط: لا قاعدة ولا شبكة ولا بيانات حية.
    /// </summary>
    public class PlatformReliabilityTests
    {
        private static readonly DateTime Today =
            new(2026, 12, 26);
        private static readonly DateTime NowUtc =
            new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        private static readonly string HashA = new('a', 64);
        private static readonly string HashB = new('b', 64);

        private static OfficeActorContext Actor(UserRole role) =>
            new(7, "tester", role, "triple-a", "corr-wave4");

        // ---------- ويب/موبايل: تحديث موقع ----------

        private static SubmitSiteUpdateCommand SiteUpdate(
            string? works = "صب أعمدة الدور الأرضي",
            IReadOnlyList<SiteUpdatePhotoMetadata>? photos = null,
            DateTime? logDate = null,
            decimal? progress = 40.50m) =>
            new("site-update-key-1", ProjectId: 12, StageId: 3,
                LogDate: logDate ?? Today,
                WorksCompleted: works, WorksInProgress: null,
                LaborTeams: null, Equipment: null, Materials: null,
                Problems: null, RequiredActions: null,
                ProgressPercent: progress,
                Photos: photos
                    ?? Array.Empty<SiteUpdatePhotoMetadata>(),
                ClientSentAtUtc: NowUtc);

        private static SiteUpdatePhotoMetadata Photo(
            string name = "columns.jpg", string hash = null!,
            long size = 2_000_000, string type = "image/jpeg") =>
            new(name, type, size, hash ?? HashA, NowUtc);

        [Fact]
        public void SiteUpdate_EmployeeAcceptedAsDraft()
        {
            Assert.Null(SiteUpdateGuard.Check(
                Actor(UserRole.Employee), SiteUpdate(), Today));
            SiteUpdateAcceptedDto accepted =
                SiteUpdateGuard.Accepted(SiteUpdate());
            Assert.Equal("مسودة بانتظار الاعتماد",
                accepted.StatusArabic);
        }

        [Fact]
        public void SiteUpdate_ViewerForbiddenBeforeValidation()
        {
            var failure = SiteUpdateGuard.Check(
                Actor(UserRole.Viewer),
                SiteUpdate(works: null), Today);
            Assert.NotNull(failure);
            Assert.Equal(OfficeServiceErrorCode.Forbidden,
                failure!.ErrorCode);
        }

        [Fact]
        public void SiteUpdate_EmptyOldAndFutureRejected()
        {
            Assert.Contains(SiteUpdateGuard.Validate(
                    SiteUpdate(works: "  "), Today),
                e => e.Contains("فارغ"));
            Assert.Contains(SiteUpdateGuard.Validate(
                    SiteUpdate(logDate: Today.AddDays(-30)), Today),
                e => e.Contains("أقدم"));
            Assert.Contains(SiteUpdateGuard.Validate(
                    SiteUpdate(logDate: Today.AddDays(5)), Today),
                e => e.Contains("المستقبل"));
        }

        [Fact]
        public void SiteUpdate_PhotoRulesAndDuplicateHash()
        {
            var photos = new[]
            {
                Photo(),
                Photo(name: "again.png", hash: HashA,
                    type: "image/png"),
                Photo(name: "evil.jpg.exe", hash: HashB),
                Photo(name: "../escape.jpg", hash: new string('c', 64))
            };
            IReadOnlyList<string> errors = SiteUpdateGuard.Validate(
                SiteUpdate(photos: photos), Today);
            Assert.Contains(errors, e => e.Contains("مكررة"));
            Assert.Contains(errors, e => e.Contains("اسم صورة"));
        }

        [Fact]
        public void SiteUpdate_ProgressDecimalBounds()
        {
            Assert.Contains(SiteUpdateGuard.Validate(
                    SiteUpdate(progress: 100.01m), Today),
                e => e.Contains("بين صفر و100"));
            Assert.Contains(SiteUpdateGuard.Validate(
                    SiteUpdate(progress: 33.333m), Today),
                e => e.Contains("منزلتين"));
            Assert.Empty(SiteUpdateGuard.Validate(
                SiteUpdate(progress: 100m), Today));
        }

        [Fact]
        public void SiteUpdate_ContractHasNoGpsFields()
        {
            string[] names = typeof(SubmitSiteUpdateCommand)
                .GetProperties().Select(p => p.Name)
                .Concat(typeof(SiteUpdatePhotoMetadata)
                    .GetProperties().Select(p => p.Name))
                .ToArray();
            Assert.DoesNotContain(names, n =>
                n.Contains("Gps", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Latitude",
                    StringComparison.OrdinalIgnoreCase)
                || n.Contains("Longitude",
                    StringComparison.OrdinalIgnoreCase)
                || n.Contains("Location",
                    StringComparison.OrdinalIgnoreCase));
        }

        // ---------- خزينة موثقة ----------

        private static TreasuryDocumentEvidence Evidence(
            string? reference = "١٢٣٤",
            decimal? amount = 5000m,
            string? attachment = null,
            string? attachmentHash = null) =>
            new(TreasuryDocumentKind.ReceiptVoucher, reference,
                "المكتب", Today, amount, attachment,
                attachmentHash);

        [Fact]
        public void TreasuryDocumented_CompleteEvidencePasses()
        {
            var verdict = TreasuryDocumentLogic.Evaluate(
                5000m, isInternalTransfer: false, Evidence(),
                TreasuryDocumentPolicy.DisplayDefault);
            Assert.Equal(TreasuryDocumentationStatus.Documented,
                verdict.Status);
            Assert.Empty(verdict.IssuesArabic);
        }

        [Fact]
        public void TreasuryDocumented_MissingAndMismatchFlagged()
        {
            var missing = TreasuryDocumentLogic.Evaluate(
                5000m, false, null,
                TreasuryDocumentPolicy.DisplayDefault);
            Assert.Equal(TreasuryDocumentationStatus.Undocumented,
                missing.Status);

            var mismatch = TreasuryDocumentLogic.Evaluate(
                5000m, false, Evidence(amount: 4990m),
                TreasuryDocumentPolicy.DisplayDefault);
            Assert.Equal(
                TreasuryDocumentationStatus.PartiallyDocumented,
                mismatch.Status);
            Assert.Contains(mismatch.IssuesArabic,
                i => i.Contains("لا يطابق"));
        }

        [Fact]
        public void TreasuryDocumented_DuplicateReferenceAcrossDigits()
        {
            // «١٢٣٤» و«1234» نفس رقم السند بعد التطبيع.
            var verdict = TreasuryDocumentLogic.Evaluate(
                5000m, false, Evidence(reference: "١٢٣٤"),
                TreasuryDocumentPolicy.DisplayDefault,
                existingReferences: new[] { "1234" });
            Assert.Contains(verdict.IssuesArabic,
                i => i.Contains("مستخدم في حركة أخرى"));
            Assert.Equal("0012",
                TreasuryDocumentLogic.NormalizeReference("٠٠١٢"));
            Assert.NotEqual(
                TreasuryDocumentLogic.NormalizeReference("٠٠١٢"),
                TreasuryDocumentLogic.NormalizeReference("12"));
        }

        [Fact]
        public void TreasuryDocumented_ThresholdAndInternalExempt()
        {
            var policy = new TreasuryDocumentPolicy(
                RequireDocumentAboveAmount: 1000m,
                RequireAttachment: false,
                InternalTransferExempt: true);
            Assert.Equal(TreasuryDocumentationStatus.NotRequired,
                TreasuryDocumentLogic.Evaluate(
                    500m, false, null, policy).Status);
            Assert.Equal(TreasuryDocumentationStatus.NotRequired,
                TreasuryDocumentLogic.Evaluate(
                    9000m, isInternalTransfer: true, null,
                    policy).Status);
            Assert.Equal(TreasuryDocumentationStatus.Undocumented,
                TreasuryDocumentLogic.Evaluate(
                    9000m, false, null, policy).Status);
        }

        [Fact]
        public void TreasuryDocumented_AttachmentPolicyAndSummary()
        {
            var policy = new TreasuryDocumentPolicy(
                0m, RequireAttachment: true,
                InternalTransferExempt: false);
            var noAttachment = TreasuryDocumentLogic.Evaluate(
                5000m, false, Evidence(), policy);
            Assert.Contains(noAttachment.IssuesArabic,
                i => i.Contains("تشترط صورة"));

            var withAttachment = TreasuryDocumentLogic.Evaluate(
                5000m, false,
                Evidence(attachment: "receipt.jpg",
                    attachmentHash: HashA),
                policy);
            Assert.True(withAttachment.IsDocumented);

            var summary = TreasuryDocumentLogic.Summarize(
                new[] { withAttachment, noAttachment });
            Assert.Equal(1, summary.Documented);
            Assert.Equal(1, summary.Partial);
        }

        // ---------- رفع سحابة للنسخ ----------

        private static CloudBackupCandidate Candidate(
            string name = "full-2026-12-26.zip.enc",
            bool encrypted = true,
            bool? trialPassed = true,
            DateTime? trialAt = null,
            string hash = null!) =>
            new(name, 50_000_000, hash ?? HashA, encrypted,
                NowUtc.AddDays(-1), trialPassed,
                trialAt ?? NowUtc.AddDays(-1));

        [Fact]
        public void CloudUpload_EncryptedVerifiedBackupUploads()
        {
            var verdict = CloudBackupUploadLogic.Evaluate(
                Candidate(), CloudBackupUploadPolicy.Default,
                NowUtc);
            Assert.Equal(CloudBackupUploadDecision.Upload,
                verdict.Decision);
            Assert.StartsWith("backups/2026/12/",
                verdict.ObjectKey);
            Assert.Contains(HashA[..16], verdict.ObjectKey);
        }

        [Fact]
        public void CloudUpload_PlainOrUnverifiedBlocked()
        {
            var plain = CloudBackupUploadLogic.Evaluate(
                Candidate(name: "full.zip", encrypted: false),
                CloudBackupUploadPolicy.Default, NowUtc);
            Assert.Equal(CloudBackupUploadDecision.Blocked,
                plain.Decision);

            var unverified = CloudBackupUploadLogic.Evaluate(
                Candidate(trialPassed: null),
                CloudBackupUploadPolicy.Default, NowUtc);
            Assert.Contains(unverified.ReasonsArabic,
                r => r.Contains("تجربة استعادة"));

            var staleTrial = CloudBackupUploadLogic.Evaluate(
                Candidate(trialAt: NowUtc.AddDays(-45)),
                CloudBackupUploadPolicy.Default, NowUtc);
            Assert.Contains(staleTrial.ReasonsArabic,
                r => r.Contains("قديمة"));
        }

        [Fact]
        public void CloudUpload_SameHashSkipsAndTempNamesBlocked()
        {
            var skip = CloudBackupUploadLogic.Evaluate(
                Candidate(), CloudBackupUploadPolicy.Default,
                NowUtc, alreadyUploadedHashes: new[] { HashA });
            Assert.Equal(
                CloudBackupUploadDecision.SkipAlreadyUploaded,
                skip.Decision);

            Assert.False(CloudBackupUploadLogic
                .IsCompleteBackupName("backup.tmp-123.db.enc"));
            Assert.False(CloudBackupUploadLogic
                .IsCompleteBackupName("database.db-wal"));
            Assert.True(CloudBackupUploadLogic
                .IsCompleteBackupName("daily.db.enc"));
        }

        [Fact]
        public void CloudUpload_RetentionKeepsNewestAndVerified()
        {
            var uploaded = Enumerable.Range(0, 10)
                .Select(i => new UploadedCloudBackup(
                    $"backups/key-{i}", new string('a', 64),
                    NowUtc.AddDays(-i), 1000,
                    IsLastVerifiedRestoreTrial: i == 9))
                .ToList();
            var deletions =
                CloudBackupUploadLogic.SelectRetentionDeletions(
                    uploaded,
                    new CloudBackupUploadPolicy(
                        true, true, 30, KeepNewestCount: 3));
            // أحدث 3 تبقى، وأقدم نسخة مجربة (key-9) محمية،
            // فيُحذف key-3..key-8 فقط.
            Assert.Equal(6, deletions.Count);
            Assert.DoesNotContain(deletions,
                d => d.ObjectKey == "backups/key-9");
            Assert.DoesNotContain(deletions,
                d => d.ObjectKey == "backups/key-0");
        }

        // ---------- صلاحيات مسار × دور ----------

        [Fact]
        public void RouteRoleMatrix_CurrentRegistryIsClean()
        {
            RouteRoleMatrixReport report =
                RouteRoleMatrixAudit.Audit();
            Assert.True(report.IsClean,
                string.Join("؛ ", report.Findings.Select(
                    f => f.RouteKey + ": " + f.ProblemArabic)));
            Assert.Equal(ShellRouteRegistry.All.Count,
                report.Rows.Count);
            Assert.All(report.Rows, row =>
                Assert.Contains(UserRole.Admin, row.AllowedRoles));
        }

        [Fact]
        public void RouteRoleMatrix_SensitiveRoutesByRole()
        {
            IReadOnlyList<RouteRoleRow> rows =
                RouteRoleMatrixAudit.BuildMatrix();
            RouteRoleRow users = rows.Single(
                r => r.RouteKey == ShellRoutes.Users);
            Assert.Equal(new[] { UserRole.Admin },
                users.AllowedRoles);

            RouteRoleRow treasury = rows.Single(
                r => r.RouteKey == ShellRoutes.Treasury);
            Assert.DoesNotContain(UserRole.Viewer,
                treasury.AllowedRoles);
            Assert.DoesNotContain(UserRole.Employee,
                treasury.AllowedRoles);
            Assert.Contains(UserRole.Accountant,
                treasury.AllowedRoles);

            RouteRoleRow backup = rows.Single(
                r => r.RouteKey == ShellRoutes.Backup);
            Assert.Equal(
                new[] { UserRole.Admin, UserRole.Manager },
                backup.AllowedRoles.OrderBy(r => (int)r).ToArray());
        }

        [Fact]
        public void RouteRoleMatrix_AuditCatchesPlantedHole()
        {
            var routes = new[]
            {
                new ShellRoute("planted-users", "مستخدمون",
                    ShellGroups.Admin, "x", AppPermission.View,
                    ShellRouteKind.Hosted, "", 1),
                new ShellRoute("planted-users", "مكرر",
                    ShellGroups.Admin, "x", AppPermission.View,
                    ShellRouteKind.Hosted, "", 2),
                new ShellRoute("planted-settings", "إعدادات",
                    ShellGroups.Settings, "x",
                    AppPermission.ManageSettings,
                    ShellRouteKind.Hosted, "", 3)
            };
            // مسار الإعدادات السليم لا يولّد شذوذًا؛ التكرار
            // وحده يُبلَّغ هنا لأن صلاحية View ليست حساسة.
            RouteRoleMatrixReport report =
                RouteRoleMatrixAudit.Audit(routes);
            Assert.Contains(report.Findings,
                f => f.ProblemArabic.Contains("مكرر"));
            Assert.DoesNotContain(report.Findings,
                f => f.RouteKey == "planted-settings");
        }

        // ---------- decimal ----------

        [Theory]
        [InlineData("TreasuryTransactions", "Amount",
            "decimal", "REAL",
            MoneyColumnStorageVerdict.DecimalStoredAsReal)]
        [InlineData("Employees", "BaseSalary",
            "decimal", "REAL",
            MoneyColumnStorageVerdict.DecimalStoredAsReal)]
        // decimal(18,2) المعلن في SQLite ألفته NUMERIC
        // فتخزينه REAL فعليًا — ليس مضبوطًا (مهمة 45).
        [InlineData("Transactions", "Amount",
            "decimal", "decimal(18, 2)",
            MoneyColumnStorageVerdict
                .DecimalStoredAsNumericAffinity)]
        [InlineData("Plan4GlJournalLines", "Debit",
            "decimal", "decimal(18,2)",
            MoneyColumnStorageVerdict
                .DecimalStoredAsNumericAffinity)]
        [InlineData("Transactions", "Amount",
            "decimal", "TEXT",
            MoneyColumnStorageVerdict.ExactDecimal)]
        [InlineData("SupplierPayments", "OfficeFeePercentage",
            "double", null,
            MoneyColumnStorageVerdict.PercentAsDouble)]
        [InlineData("Invoices", "Total",
            "double", null,
            MoneyColumnStorageVerdict.BinaryFloatingClr)]
        [InlineData("Clients", "Balance",
            "System.Decimal", null,
            MoneyColumnStorageVerdict.ExactDecimal)]
        [InlineData("TreasuryTransactions", "OriginalAmount",
            "Nullable<decimal>", "REAL",
            MoneyColumnStorageVerdict.DecimalStoredAsReal)]
        public void DecimalColumns_ClassifiedByStorage(
            string table, string column, string clr,
            string? store, MoneyColumnStorageVerdict expected)
        {
            MoneyColumnFinding finding =
                DecimalMoneyColumnLogic.Classify(
                    new MoneyColumnDescriptor(
                        table, column, clr, store, false));
            Assert.Equal(expected, finding.Verdict);
        }

        [Fact]
        public void DecimalColumns_MigrationNeedsSortedFirst()
        {
            IReadOnlyList<MoneyColumnFinding> findings =
                DecimalMoneyColumnLogic.ClassifyAll(new[]
                {
                    new MoneyColumnDescriptor(
                        "Transactions", "Amount", "decimal",
                        "TEXT", false),
                    new MoneyColumnDescriptor(
                        "TreasuryTransactions", "Amount",
                        "decimal", "REAL", false)
                });
            Assert.True(findings[0].NeedsMigration);
            Assert.False(findings[1].NeedsMigration);
        }
    }
}

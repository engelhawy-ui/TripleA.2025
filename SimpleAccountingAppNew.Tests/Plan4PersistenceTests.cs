using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using SimpleAccountingAppNew.Views.Plan4;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — خطة قاعدة البيانات: تعريفات نقية لكل الأساسات
    /// السبعة قابلة للترحيل لاحقًا. بلا Migration وبلا لمس
    /// AppDbContext وبلا بيانات حية؛ الاختبارات تتحقق من سلامة
    /// الخطة بنيويًا ومن قيودها الحرجة وترتيب إنشائها.
    /// </summary>
    public class Plan4PersistenceTests
    {
        private static Plan4PersistencePlanDefinition Plan =>
            Plan4PersistencePlan.Current;

        private static Plan4Table Table(string name) =>
            Plan.Table(name) ?? throw new InvalidOperationException(
                $"جدول مفقود من الخطة: {name}");

        private static Plan4Index UniqueIndex(string table, string name)
        {
            var index = Table(table).Indexes.SingleOrDefault(
                i => i.Name == name);
            Assert.NotNull(index);
            Assert.True(index!.IsUnique, $"{name} يجب أن يكون فريدًا.");
            return index;
        }

        // ---------- تغطية الأساسات السبعة ----------

        [Fact]
        public void Plan_CoversAllSevenFoundations_AndValidatesClean()
        {
            foreach (var module in new[]
                     {
                         Plan4Module.Gl, Plan4Module.OwnersUnion,
                         Plan4Module.Crm, Plan4Module.Eta,
                         Plan4Module.Hr, Plan4Module.SiteControl,
                         Plan4Module.Finance
                     })
                Assert.NotEmpty(Plan.OfModule(module));

            Assert.True(Plan.Tables.Count >= 50,
                $"الخطة {Plan.Tables.Count} جدولًا فقط.");
            Assert.Empty(Plan.Validate());
        }

        [Fact]
        public void Plan_KeyTablesOfEachFoundation_Exist()
        {
            // GL
            Assert.NotNull(Plan.Table("Plan4GlAccounts"));
            Assert.NotNull(Plan.Table("Plan4GlJournalEntries"));
            Assert.NotNull(Plan.Table("Plan4GlJournalLines"));
            // اتحاد: صناديق وحوكمة
            Assert.NotNull(Plan.Table("Plan4OwnersClaims"));
            Assert.NotNull(Plan.Table("Plan4OwnersReceipts"));
            Assert.NotNull(Plan.Table("Plan4OwnersReceiptAllocations"));
            Assert.NotNull(Plan.Table("Plan4OwnersMeetings"));
            Assert.NotNull(Plan.Table("Plan4OwnersResolutionBallots"));
            Assert.NotNull(Plan.Table("Plan4OwnersWorkOrders"));
            // CRM
            Assert.NotNull(Plan.Table("Plan4CrmOpportunities"));
            Assert.NotNull(Plan.Table("Plan4CrmOffers"));
            Assert.NotNull(Plan.Table("Plan4CrmOfferLines"));
            // ETA
            Assert.NotNull(Plan.Table("Plan4EtaDocuments"));
            Assert.NotNull(Plan.Table("Plan4EtaSubmissionReceipts"));
            // HR
            Assert.NotNull(Plan.Table("Plan4HrPayslips"));
            Assert.NotNull(Plan.Table("Plan4HrLeaveRequests"));
            Assert.NotNull(Plan.Table("Plan4HrTimesheetEntries"));
            // موقع
            Assert.NotNull(Plan.Table("Plan4SiteControlItems"));
            Assert.NotNull(Plan.Table("Plan4SiteControlEvidence"));
            Assert.NotNull(Plan.Table("Plan4SiteControlHistory"));
            // مالية
            Assert.NotNull(Plan.Table("Plan4FinanceCommitments"));
            Assert.NotNull(Plan.Table("Plan4FinanceOpenItems"));
            Assert.NotNull(Plan.Table("Plan4FinanceRetentions"));
            Assert.NotNull(Plan.Table("Plan4FinanceRetentionTranches"));
            // مشترك
            Assert.NotNull(Plan.Table("Plan4NumberSequences"));
            Assert.NotNull(Plan.Table("Plan4AuditEvents"));
        }

        [Fact]
        public void Plan_AllTablesPrefixedPlan4_WithPrimaryKeys()
        {
            foreach (var table in Plan.Tables)
            {
                Assert.StartsWith("Plan4", table.Name);
                Assert.NotEmpty(table.PrimaryKey);
                Assert.NotEmpty(table.Columns);
                Assert.False(string.IsNullOrWhiteSpace(table.PurposeAr));
                Assert.False(string.IsNullOrWhiteSpace(
                    table.SourceFoundation));
            }
            Assert.Equal(Plan.Tables.Count,
                Plan.Tables.Select(t => t.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        // ---------- ترتيب الإنشاء ----------

        [Fact]
        public void CreationOrder_ParentsBeforeChildren_SelfKeysAllowed()
        {
            Assert.True(Plan.TryGetCreationOrder(out var order,
                out var errors), string.Join("؛ ", errors));
            Assert.Equal(Plan.Tables.Count, order.Count);

            int Position(string name) =>
                order.Select((t, i) => (t.Name, i))
                    .Single(x => x.Name == name).i;

            Assert.True(Position("Plan4GlAccounts") <
                        Position("Plan4GlJournalLines"));
            Assert.True(Position("Plan4GlJournalEntries") <
                        Position("Plan4GlJournalLines"));
            Assert.True(Position("Plan4OwnersAssociations") <
                        Position("Plan4OwnersUnits"));
            Assert.True(Position("Plan4OwnersReceipts") <
                        Position("Plan4OwnersReceiptAllocations"));
            Assert.True(Position("Plan4OwnersClaims") <
                        Position("Plan4OwnersReceiptAllocations"));
            Assert.True(Position("Plan4OwnersResolutions") <
                        Position("Plan4OwnersResolutionBallots"));
            Assert.True(Position("Plan4CrmOffers") <
                        Position("Plan4CrmOfferLines"));
            Assert.True(Position("Plan4EtaDocuments") <
                        Position("Plan4EtaDocumentTransitions"));
            Assert.True(Position("Plan4HrPayslips") <
                        Position("Plan4HrPayslipLines"));
            Assert.True(Position("Plan4SiteControlItems") <
                        Position("Plan4SiteControlEvidence"));
            Assert.True(Position("Plan4FinanceRetentions") <
                        Position("Plan4FinanceRetentionTranches"));

            // مفاتيح ذاتية موجودة ولا تكسر الترتيب.
            Assert.Contains(Table("Plan4GlAccounts").ForeignKeys,
                fk => fk.ReferencedTable == "Plan4GlAccounts");
            Assert.Contains(Table("Plan4EtaDocuments").ForeignKeys,
                fk => fk.ReferencedTable == "Plan4EtaDocuments");
        }

        // ---------- مفاتيح فريدة حرجة ----------

        [Fact]
        public void UniqueKeys_NumberingAndIdempotency_AreEnforced()
        {
            Assert.Equal(new[] { "CompanyId", "Code" },
                UniqueIndex("Plan4GlAccounts",
                    "UX_Plan4GlAccounts_Company_Code").Columns);
            Assert.Equal(new[] { "CompanyId", "EntryNumber" },
                UniqueIndex("Plan4GlJournalEntries",
                    "UX_Plan4GlJournalEntries_Company_Number").Columns);

            // رقم الإيصال فريد ولا يُعاد، ومفتاح عدم التكرار مفلتر.
            UniqueIndex("Plan4OwnersReceipts",
                "UX_Plan4OwnersReceipts_Number");
            var receiptKey = UniqueIndex("Plan4OwnersReceipts",
                "UX_Plan4OwnersReceipts_Idempotency");
            Assert.Equal("\"IdempotencyKey\" IS NOT NULL", receiptKey.Filter);
            UniqueIndex("Plan4OwnersReceipts",
                "UX_Plan4OwnersReceipts_Association_Year_Sequence");

            // ETA: الرقم الداخلي لكل شركة، ومعرّف المنظومة فريد مفلتر.
            UniqueIndex("Plan4EtaDocuments",
                "UX_Plan4EtaDocuments_Company_InternalId");
            Assert.Equal("\"EtaUuid\" IS NOT NULL",
                UniqueIndex("Plan4EtaDocuments",
                    "UX_Plan4EtaDocuments_EtaUuid").Filter);
            UniqueIndex("Plan4EtaSubmissionReceipts",
                "UX_Plan4EtaSubmissionReceipts_IdempotencyKey");

            // كود بند الموقع لكل شركة ونوع.
            Assert.Equal(new[] { "CompanyId", "Kind", "Code" },
                UniqueIndex("Plan4SiteControlItems",
                    "UX_Plan4SiteControlItems_Company_Kind_Code").Columns);

            // المالية: الهوية داخل الاتجاه الواحد كما في الأساس.
            Assert.Equal(
                new[] { "CompanyId", "Direction", "CommitmentId" },
                UniqueIndex("Plan4FinanceCommitments",
                    "UX_Plan4FinanceCommitments_Company_Direction_Id")
                    .Columns);
            UniqueIndex("Plan4FinanceOpenItems",
                "UX_Plan4FinanceOpenItems_Company_Direction_Id");
            UniqueIndex("Plan4FinanceRetentions",
                "UX_Plan4FinanceRetentions_Company_Direction_Id");

            // الترقيم والتصويت والحضور.
            UniqueIndex("Plan4NumberSequences",
                "UX_Plan4NumberSequences_Company_Scope_Year");
            Assert.Equal(new[] { "ResolutionId", "UnitId" },
                Table("Plan4OwnersResolutionBallots").PrimaryKey);
            Assert.Equal(new[] { "MeetingId", "UnitId" },
                Table("Plan4OwnersMeetingAttendances").PrimaryKey);
            UniqueIndex("Plan4HrPayslips",
                "UX_Plan4HrPayslips_Run_Employee");
        }

        // ---------- سلوك الحذف والمراجع الخارجية ----------

        [Fact]
        public void DeleteBehavior_FinancialHistoryRestricts_ChildrenCascade()
        {
            Plan4ForeignKey Fk(string table, string name) =>
                Table(table).ForeignKeys.Single(fk => fk.Name == name);

            // سطر القيد يتبع قيده، لكن الحساب لا يُحذف وله أسطر.
            Assert.Equal(Plan4DeleteBehavior.Cascade,
                Fk("Plan4GlJournalLines",
                    "FK_Plan4GlJournalLines_Entry").OnDelete);
            Assert.Equal(Plan4DeleteBehavior.Restrict,
                Fk("Plan4GlJournalLines",
                    "FK_Plan4GlJournalLines_Account").OnDelete);
            // تخصيصات الإيصال والمطالبة تاريخ مالي لا يتسلسل حذفه.
            Assert.Equal(Plan4DeleteBehavior.Restrict,
                Fk("Plan4OwnersReceiptAllocations",
                    "FK_Plan4OwnersReceiptAllocations_Receipt").OnDelete);
            Assert.Equal(Plan4DeleteBehavior.Restrict,
                Fk("Plan4OwnersReceiptAllocations",
                    "FK_Plan4OwnersReceiptAllocations_Claim").OnDelete);
            Assert.Equal(Plan4DeleteBehavior.Restrict,
                Fk("Plan4SiteControlEvidence",
                    "FK_Plan4SiteControlEvidence_Item").OnDelete);
            Assert.Equal(Plan4DeleteBehavior.Cascade,
                Fk("Plan4HrPayslipLines",
                    "FK_Plan4HrPayslipLines_Payslip").OnDelete);
        }

        [Fact]
        public void CompanyScope_OnRootsOnly_AsDeferredExternalKey()
        {
            var roots = new[]
            {
                "Plan4GlAccounts", "Plan4GlJournalEntries",
                "Plan4OwnersAssociations", "Plan4CrmOpportunities",
                "Plan4CrmOffers", "Plan4EtaDocuments",
                "Plan4HrPayrollRuns", "Plan4HrLeaveRequests",
                "Plan4SiteControlItems", "Plan4FinanceCommitments",
                "Plan4FinanceOpenItems", "Plan4FinanceRetentions",
                "Plan4NumberSequences"
            };
            foreach (var root in roots)
            {
                var company = Table(root).Column("CompanyId");
                Assert.NotNull(company);
                Assert.False(company!.IsNullable);
                Assert.Contains(Table(root).ForeignKeys, fk =>
                    fk.IsDeferredExternal &&
                    fk.Columns.SequenceEqual(new[] { "CompanyId" }) &&
                    fk.OnDelete == Plan4DeleteBehavior.Restrict);
            }

            // الأبناء يرثون النطاق من آبائهم فلا CompanyId مكررة.
            foreach (var child in new[]
                     {
                         "Plan4GlJournalLines", "Plan4CrmOfferLines",
                         "Plan4HrPayslipLines",
                         "Plan4OwnersReceiptAllocations",
                         "Plan4FinanceRetentionTranches"
                     })
                Assert.Null(Table(child).Column("CompanyId"));

            // لا جدول شركات مخترع داخل الخطة.
            Assert.DoesNotContain(Plan.Tables,
                t => t.Name.Contains("Companies"));
        }

        // ---------- قيود فحص حرجة ----------

        [Fact]
        public void CheckConstraints_GuardRowLevelInvariants()
        {
            string Check(string table, string name) =>
                Table(table).Checks.Single(c => c.Name == name).Expression;

            Assert.Contains("Debit > 0",
                Check("Plan4GlJournalLines",
                    "CK_Plan4GlJournalLines_OneSide"));
            // معرفات مقتبسة وبوليان بلا = 1 في تعبير الخطة
            Assert.Contains("(NOT \"IsControl\"",
                Check("Plan4GlAccounts",
                    "CK_Plan4GlAccounts_ControlModule"));
            // الوديعة لا تُصرف ولا تُحوَّل.
            Assert.Equal("\"FundKind\" <> 3",
                Check("Plan4OwnersFundExpenses",
                    "CK_Plan4OwnersFundExpenses_NotDeposit"));
            Assert.Equal("\"FromFundKind\" <> 3",
                Check("Plan4OwnersFundTransfers",
                    "CK_Plan4OwnersFundTransfers_NotFromDeposit"));
            // احتمال CRM وقيمه الاختيارية.
            Assert.Contains("\"ProbabilityPercent\" <= 100",
                Check("Plan4CrmOpportunities",
                    "CK_Plan4CrmOpportunities_Probability"));
            // ETA: مقبول بمعرّف، وإشعار دائن بأصل.
            Assert.Contains("\"EtaUuid\" IS NOT NULL",
                Check("Plan4EtaDocuments",
                    "CK_Plan4EtaDocuments_AcceptedUuid"));
            Assert.Contains("\"OriginalDocumentId\" IS NOT NULL",
                Check("Plan4EtaDocuments",
                    "CK_Plan4EtaDocuments_CreditNoteOriginal"));
            // HR: بند ثابت أو نسبة، وساعات مفوترة بمشروع.
            Assert.Contains("\"FixedAmount\" IS NOT NULL",
                Check("Plan4HrPayslipLines",
                    "CK_Plan4HrPayslipLines_FixedXorPercent"));
            Assert.Contains("\"ProjectRef\" IS NOT NULL",
                Check("Plan4HrTimesheetEntries",
                    "CK_Plan4HrTimesheetEntries_BillableProject"));
            // موقع: المحقق غير المسؤول.
            Assert.Equal("Verifier <> Responsible",
                Check("Plan4SiteControlItems",
                    "CK_Plan4SiteControlItems_VerifierNotResponsible"));
            // مالية: لا مبالغ سالبة في الالتزامات والاحتجاز.
            Assert.Contains("\"CommittedAmount\" >= 0",
                Check("Plan4FinanceCommitments",
                    "CK_Plan4FinanceCommitments_Amounts"));
            Assert.Contains("\"WithheldAmount\" >= 0",
                Check("Plan4FinanceRetentions",
                    "CK_Plan4FinanceRetentions_Amounts"));
        }

        // ---------- أنواع الأعمدة والفهارس الساخنة ----------

        [Fact]
        public void MoneyColumns_AreDecimal18_2_AndTextHasLength()
        {
            foreach (var table in Plan.Tables)
            foreach (var column in table.Columns)
            {
                // استثناء دقيق واحد: AllowNegativeBalance ينتهي
                // بـBalance لكنه إذن بوليان لا مبلغ، في جدول
                // سياسات الإجازة وحده؛ أي عمود بالاسم نفسه في
                // جدول آخر يبقى خاضعًا لقاعدة الفلوس أدناه.
                if (table.Name == "Plan4HrLeavePolicies" &&
                    column.Name == "AllowNegativeBalance")
                {
                    Assert.Equal(Plan4ColumnType.Boolean,
                        column.Type);
                    Assert.Equal("boolean",
                        column.PostgresStoreType);
                }
                else if (column.Name.EndsWith("Amount",
                        StringComparison.Ordinal) ||
                    column.Name.EndsWith("Balance",
                        StringComparison.Ordinal) ||
                    column.Name is "Debit" or "Credit" or "NetPay" or
                        "GrossPay" or "BaseSalary" or "TotalAmount")
                {
                    Assert.Equal(Plan4ColumnType.DecimalMoney,
                        column.Type);
                    Assert.Equal("numeric(18,2)",
                        column.PostgresStoreType);
                }
                if (column.Type == Plan4ColumnType.Text)
                    Assert.True(column.MaxLength is > 0,
                        $"{table.Name}.{column.Name} بلا طول.");
            }
        }

        [Fact]
        public void HotQueryIndexes_ExistForEachFoundation()
        {
            bool HasIndex(string table, params string[] columns) =>
                Table(table).Indexes.Any(i =>
                    i.Columns.SequenceEqual(columns));

            Assert.True(HasIndex("Plan4GlJournalLines",
                "AccountId", "EntryId"));
            Assert.True(HasIndex("Plan4OwnersClaims",
                "UnitId", "FundKind", "DueDate"));
            Assert.True(HasIndex("Plan4CrmOpportunities",
                "CompanyId", "Stage", "NextFollowUpDate"));
            Assert.True(HasIndex("Plan4EtaDocuments",
                "CompanyId", "Status", "Kind"));
            Assert.True(HasIndex("Plan4HrTimesheetEntries",
                "CompanyId", "EmployeeRef", "EntryDate"));
            Assert.True(HasIndex("Plan4SiteControlItems",
                "Responsible", "Status", "DueDate"));
            Assert.True(HasIndex("Plan4FinanceOpenItems",
                "CompanyId", "Direction", "Currency", "DueDate"));
            Assert.True(HasIndex("Plan4FinanceRetentions",
                "CompanyId", "Direction", "Currency",
                "ReleaseDueDate"));
        }

        [Fact]
        public void DeferredInvariants_NameWhatSchemaAloneCannotEnforce()
        {
            var all = string.Join("\n",
                Plan4PersistencePlan.DeferredInvariants);
            Assert.Contains("توازن كل قيد", all);
            Assert.Contains("الصندوق المقيّد", all);
            Assert.Contains("سقف الإشعارات الدائنة التراكمي", all);
            Assert.Contains("مجموع نسب شرائح إفراج الاحتجاز = 100", all);
            Assert.Contains("Plan4NumberSequences", all);
            Assert.Contains("CompanyId", all);
        }

        // ---------- التحقق يرفض خطة مكسورة ----------

        private static Plan4Table MinimalTable(string name,
            Plan4Module module = Plan4Module.Gl,
            Plan4ForeignKey[]? foreignKeys = null,
            Plan4Index[]? indexes = null,
            string[]? primaryKey = null) =>
            new(name, module, "جدول اختبار", "اختبار",
                new[]
                {
                    new Plan4Column("Id", Plan4ColumnType.BigInteger,
                        IsIdentity: true),
                    new Plan4Column("RefId", Plan4ColumnType.BigInteger,
                        IsNullable: true)
                },
                primaryKey ?? new[] { "Id" },
                foreignKeys ?? Array.Empty<Plan4ForeignKey>(),
                indexes ?? Array.Empty<Plan4Index>(),
                Array.Empty<Plan4CheckConstraint>());

        [Fact]
        public void Validate_RejectsDuplicatesUnknownTargetsAndBadKeys()
        {
            var broken = new Plan4PersistencePlanDefinition(new[]
            {
                MinimalTable("Plan4Broken"),
                MinimalTable("Plan4Broken"),
                MinimalTable("NoPrefix"),
                MinimalTable("Plan4BadRefs",
                    foreignKeys: new[]
                    {
                        new Plan4ForeignKey("FK_Bad", new[] { "RefId" },
                            "Plan4Missing", new[] { "Id" })
                    },
                    indexes: new[]
                    {
                        new Plan4Index("IX_Bad", new[] { "Nope" })
                    },
                    primaryKey: new[] { "MissingKey" })
            });

            var errors = broken.Validate();
            Assert.Contains(errors, e => e.Contains("مكرر"));
            Assert.Contains(errors, e => e.Contains("بادئة Plan4"));
            Assert.Contains(errors, e => e.Contains("غير موجود"));
            // مجالات الأساسات الناقصة تُسمّى أيضًا.
            Assert.Contains(errors, e => e.Contains("OwnersUnion"));
        }

        [Fact]
        public void CreationOrder_RejectsForeignKeyCycle()
        {
            var cyclic = new Plan4PersistencePlanDefinition(new[]
            {
                MinimalTable("Plan4CycleA",
                    foreignKeys: new[]
                    {
                        new Plan4ForeignKey("FK_A_B", new[] { "RefId" },
                            "Plan4CycleB", new[] { "Id" })
                    }),
                MinimalTable("Plan4CycleB",
                    foreignKeys: new[]
                    {
                        new Plan4ForeignKey("FK_B_A", new[] { "RefId" },
                            "Plan4CycleA", new[] { "Id" })
                    })
            });

            Assert.False(cyclic.TryGetCreationOrder(out var order,
                out var errors));
            Assert.Empty(order);
            Assert.Contains(errors, e => e.Contains("دورة"));
        }

        [Fact]
        public void CreationOrder_RejectsDuplicateAndBlankNames()
        {
            // التكرار (ولو باختلاف حالة الأحرف) والفراغ يُكشفان
            // ويرجعان false بخطأ صريح، لا استثناء من قاموس
            // التبعيات.
            var duplicate = new Plan4PersistencePlanDefinition(new[]
            {
                MinimalTable("Plan4Dup"),
                MinimalTable("plan4dup")
            });
            Assert.False(duplicate.TryGetCreationOrder(
                out var duplicateOrder, out var duplicateErrors));
            Assert.Empty(duplicateOrder);
            Assert.Contains(duplicateErrors,
                e => e.Contains("مكرر"));

            var blank = new Plan4PersistencePlanDefinition(new[]
            {
                MinimalTable("Plan4Fine"),
                MinimalTable("  ")
            });
            Assert.False(blank.TryGetCreationOrder(
                out var blankOrder, out var blankErrors));
            Assert.Empty(blankOrder);
            Assert.Contains(blankErrors, e => e.Contains("فارغ"));
        }
    }
    /// <summary>
    /// خطة 4 (30/100) — بوابات الحفظ الدائم والحالة الصادقة:
    /// تفعيل المديولات محفوظ في AppMetaEntries القائم بلا
    /// Migration، ووصف PostgreSQL من نموذج EF الحقيقي،
    /// وDbSets كيانات Plan4 موجودة، وMigration الإضافية
    /// جداول جديدة وAddColumn آمن على جداول Plan4 فقط،
    /// وصفحات Plan4 بلا بيانات تجريبية
    /// افتراضية. بيانات اصطناعية مؤقتة فقط؛ لا قاعدة حقيقية.
    /// </summary>
    public class Plan4PersistenceGateTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-gate-" + Guid.NewGuid().ToString("N"));

        public Plan4PersistenceGateTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static ModuleRegistry RegistryWith(params string[] keys)
        {
            var registry = new ModuleRegistry();
            registry.Register(new ModuleDefinition(
                "shell", "النواة", isCore: true));
            foreach (var key in keys)
                registry.Register(new ModuleDefinition(
                    key, key, dependencies: new[] { "shell" }));
            return registry;
        }

        // ---------- تفعيل المديولات: حفظ دائم بلا Migration ----------

        [Fact]
        public void ModuleState_RoundTripsThroughAppMetaEntries()
        {
            using var db = NewContext("modules.db");
            var registry = RegistryWith("clients", "reports");
            Assert.True(registry.SetEnabled(
                "office-1", "reports", false).Success);
            Assert.True(registry.SetEnabled(
                "office-2", "clients", false).Success);

            ModuleStateStore.Save(db, "office-1", registry);
            ModuleStateStore.Save(db, "office-2", registry);
            Assert.All(db.AppMetaEntries.ToList(), row =>
            {
                Assert.StartsWith(
                    ModuleStateStore.KeyPrefix, row.Key);
                Assert.True(row.Key.Length <= 100, row.Key);
                Assert.True(row.Value.Length <= 500,
                    $"قيمة {row.Key} تتجاوز حدّ العمود");
            });

            // سجلّ جديد كليًا (كإعادة فتح البرنامج) يستعيد الحالة.
            var reopened = RegistryWith("clients", "reports");
            var loaded = ModuleStateStore.Load(
                db, "office-1", reopened);
            Assert.True(loaded.Found);
            Assert.Empty(loaded.Problems);
            Assert.False(reopened.IsEnabled("office-1", "reports"));
            Assert.True(reopened.IsEnabled("office-1", "clients"));
            // عزل المكاتب: حالة office-2 لم تتسرب إلى office-1.
            Assert.True(reopened.IsEnabled("office-2", "reports"));
            var loaded2 = ModuleStateStore.Load(
                db, "office-2", reopened);
            Assert.True(loaded2.Found);
            Assert.False(reopened.IsEnabled("office-2", "clients"));
        }

        [Fact]
        public void ModuleState_LongStateChunks_AndStaleChunksRemoved()
        {
            using var db = NewContext("modules-long.db");
            var keys = Enumerable.Range(0, 80)
                .Select(i => $"module-{i:00}").ToArray();
            var registry = RegistryWith(keys);
            foreach (var key in keys)
                Assert.True(registry.SetEnabled(
                    "office-1", key, false).Success);
            var chunks = ModuleStateStore.Save(
                db, "office-1", registry);
            Assert.True(chunks > 1, "حالة طويلة يجب أن تتقسم");
            Assert.Equal(chunks, db.AppMetaEntries.Count());
            Assert.All(db.AppMetaEntries.ToList(),
                row => Assert.True(row.Value.Length <= 500));

            var reopened = RegistryWith(keys);
            var loaded = ModuleStateStore.Load(
                db, "office-1", reopened);
            Assert.True(loaded.Found);
            Assert.Equal(keys.Length, loaded.Applied);
            Assert.All(keys, key => Assert.False(
                reopened.IsEnabled("office-1", key)));

            // حفظ أقصر لاحقًا يحذف الأجزاء الزائدة لا يتركها.
            var small = RegistryWith("clients");
            Assert.True(small.SetEnabled(
                "office-1", "clients", false).Success);
            ModuleStateStore.Save(db, "office-1", small);
            Assert.Equal(1, db.AppMetaEntries.Count());
        }

        [Fact]
        public void ModuleState_UnknownOrCoreDisabledStored_IsIgnoredNotFatal()
        {
            using var db = NewContext("modules-stale.db");
            var registry = RegistryWith("clients");
            var payload = ModuleStateStore.Encode(
                "office-1",
                new Dictionary<string, bool>
                {
                    ["clients"] = false,
                    ["removed-module"] = false,
                    ["shell"] = false
                });
            var keyBase = ModuleStateStore.KeyBase("office-1");
            for (var i = 0; i < payload.Count; i++)
                db.AppMetaEntries.Add(new AppMetaEntry
                {
                    Key = keyBase + i, Value = payload[i]
                });
            db.SaveChanges();

            var loaded = ModuleStateStore.Load(
                db, "office-1", registry);
            Assert.True(loaded.Found);
            Assert.Equal(1, loaded.Applied);
            Assert.Equal(2, loaded.Ignored);
            Assert.False(registry.IsEnabled("office-1", "clients"));
            Assert.True(registry.IsEnabled("office-1", "shell"));
        }

        // ---------- PostgreSQL: تدقيق النموذج الحقيقي ----------

        [Fact]
        public void PostgresDescriptors_ComeFromRealEfModel()
        {
            using var db = NewContext("model.db");
            var tables = PostgresContent.BuildDescriptorsFromModel(
                db.GetService<IDesignTimeModel>().Model);
            Assert.True(tables.Count >= 50,
                $"جداول النموذج الحقيقي {tables.Count} فقط");
            var names = tables.Select(t => t.Name).ToHashSet(
                StringComparer.OrdinalIgnoreCase);
            Assert.Contains("Clients", names);
            Assert.Contains("AppMetaEntries", names);
            Assert.All(tables, table =>
            {
                Assert.NotEmpty(table.Columns);
                Assert.Contains(table.Columns, c => c.IsPrimaryKey);
                Assert.All(table.Dependencies,
                    dep => Assert.Contains(dep, names));
            });

            var audit = PostgresModelAudit.Audit(tables);
            Assert.Equal(
                tables.Sum(t => t.Columns.Count),
                audit.Mappings.Count);
            // التدقيق صادق: لا «جاهز» مخترعًا — النتيجة كما
            // يقررها النموذج الفعلي بموانعه وتحذيراته.
            Assert.Equal(audit.Blockers == 0, audit.IsReady);
        }

        [Fact]
        public void PostgresMoneyAndDateHeuristics_AreExplicit()
        {
            Assert.True(PostgresContent.LooksLikeMoney(
                "TotalAmount", PgClrKind.Double));
            Assert.False(PostgresContent.LooksLikeMoney(
                "Latitude", PgClrKind.Double));
            Assert.True(PostgresContent.LooksLikeMoney(
                "AnyDecimal", PgClrKind.Decimal));
            Assert.Equal(PgDateSemantics.UtcInstant,
                PostgresContent.DateSemanticsFor(
                    "CreatedAtUtc", PgClrKind.DateTime));
            Assert.Equal(PgDateSemantics.Unknown,
                PostgresContent.DateSemanticsFor(
                    "ContractDate", PgClrKind.DateTime));
        }

        // ---------- بوابة: DbSets كيانات Plan4 موجودة ----------

        [Fact]
        public void Plan4Entities_AllHaveDbSetsOnAppDbContext()
        {
            var entityTypes = typeof(AppDbContext).Assembly.GetTypes()
                .Where(t => t.Namespace
                                == "SimpleAccountingAppNew.Models.Plan4"
                            && t.IsClass && !t.IsAbstract
                            // أصناف المترجم المولّدة (<>c من اللامبدات
                            // في تهيئات النموذج) ليست كيانات.
                            && !t.Name.StartsWith("<"))
                .OrderBy(t => t.Name, StringComparer.Ordinal)
                .ToList();
            Assert.NotEmpty(entityTypes);
            var dbSetTypes = typeof(AppDbContext)
                .GetProperties(BindingFlags.Public
                               | BindingFlags.Instance)
                .Where(p => p.PropertyType.IsGenericType
                            && p.PropertyType.GetGenericTypeDefinition()
                               == typeof(DbSet<>))
                .Select(p => p.PropertyType.GetGenericArguments()[0])
                .ToHashSet();
            var missing = entityTypes
                .Where(t => !dbSetTypes.Contains(t))
                .Select(t => t.Name).ToList();
            Assert.True(missing.Count == 0,
                "كيانات Plan4 بلا DbSet في AppDbContext: "
                + string.Join(", ", missing));
        }

        // ---------- بوابة: Migration إضافية على Plan4 فقط ----------

        [Fact]
        public void Plan4Migration_Exists_AndCreatesNewTablesOnly()
        {
            var migrationsDir = Path.Combine(
                FindRepoRoot(), "Migrations");
            var plan4Migrations = Directory
                .EnumerateFiles(migrationsDir, "*.cs")
                .Where(f => !f.EndsWith(".Designer.cs",
                                StringComparison.OrdinalIgnoreCase)
                            && !Path.GetFileName(f).Equals(
                                "AppDbContextModelSnapshot.cs",
                                StringComparison.OrdinalIgnoreCase))
                .Select(f => (File: Path.GetFileName(f),
                              Text: File.ReadAllText(f)))
                .Where(m => m.Text.Contains("CreateTable")
                            && Regex.IsMatch(m.Text,
                                "name:\\s*\"Plan4"))
                .ToList();
            Assert.True(plan4Migrations.Count > 0,
                "لا Migration تنشئ جداول Plan4 بعد");

            foreach (var migration in plan4Migrations)
            {
                // البوابة على Up فقط: Down يحذف جداول Plan4
                // نفسها (DropTable) وهو التراجع الصحيح، فلا
                // يُحسب تعديلًا على قائم.
                var upMatch = Regex.Match(migration.Text,
                    @"protected override void Up\s*\([^)]*\)\s*\{");
                Assert.True(upMatch.Success,
                    $"{migration.File}: لا Up في Migration Plan4");
                var upBody = ExtractBody(
                    migration.Text, upMatch.Index);
                // تحليل العمليات نفسها ووسائطها المسماة، لا
                // بحث نصي أعمى: اسم العملية وجدولها يقرران.
                var operations = ParseMigrationOperations(upBody);
                var created = operations
                    .Where(o => o.Name == "CreateTable")
                    .Select(o => StringLiteralValue(
                        Argument(o, "name")))
                    .ToList();
                Assert.NotEmpty(created);
                Assert.All(created, table =>
                {
                    Assert.NotNull(table);
                    Assert.StartsWith("Plan4", table!);
                });
                // لا تعديل/حذف/إعادة تسمية لما هو قائم في نفس
                // الـMigration؛ المحظورات كما هي عدا AddColumn
                // المفحوصة عمليةً عمليةً أدناه.
                foreach (var forbidden in new[]
                         {
                             "DropTable", "AlterColumn",
                             "DropColumn", "RenameTable",
                             "RenameColumn", "DropIndex",
                             "AlterTable"
                         })
                    Assert.False(
                        operations.Any(o => o.Name == forbidden),
                        $"{migration.File}: عملية {forbidden} "
                        + "على قائم داخل Up في Migration جداول Plan4");
                // AddColumn مسموحة فقط على جدول Plan4 وبشرط
                // أمان الإضافة على صفوف قائمة: nullable أو
                // defaultValue صريحة غير null. جدول غير حرفي
                // (متغير) لا يثبت أنه Plan4 فيُرفض إغلاقًا.
                foreach (var addColumn in operations
                             .Where(o => o.Name == "AddColumn"))
                {
                    var table = StringLiteralValue(
                        Argument(addColumn, "table"));
                    var nullable = Argument(addColumn, "nullable")
                        ?.Trim() == "true";
                    var defaultValue = Argument(
                        addColumn, "defaultValue")?.Trim();
                    var hasDefault = defaultValue is not null &&
                                     defaultValue != "null";
                    Assert.True(
                        table is not null &&
                        table.StartsWith("Plan4",
                            StringComparison.Ordinal) &&
                        (nullable || hasDefault),
                        $"{migration.File}: AddColumn على "
                        + $"«{table ?? "<جدول غير حرفي>"}» "
                        + $"(nullable: {nullable}، "
                        + $"defaultValue: {defaultValue ?? "<لا>"}) "
                        + "— مسموحة فقط على جدول Plan4 وبـnullable "
                        + "أو defaultValue");
                }
            }
        }

        // ---------- تحليل عمليات Migration ----------

        private sealed record MigrationOperation(
            string Name,
            IReadOnlyDictionary<string, string> Arguments);

        private static string? Argument(
            MigrationOperation operation, string name) =>
            operation.Arguments.TryGetValue(name, out var value)
                ? value : null;

        /// <summary>
        /// عمليات migrationBuilder في جسم Up بوسائطها المسماة:
        /// يمسح النص متخطيًا التعليقات والنصوص الحرفية، وعند
        /// كل عملية يقرأ اسمها (ومعاملها النوعي إن وجد) ثم
        /// وسائطها بين قوسين متوازنين. محلل خفيف لصيغة
        /// Migrations المولّدة؛ ما لا يُفهم يبقى بلا وسائط
        /// مثبتة فترفضه البوابة إغلاقًا بدل السماح به.
        /// </summary>
        private static List<MigrationOperation> ParseMigrationOperations(
            string body)
        {
            var operations = new List<MigrationOperation>();
            var i = 0;
            while (i < body.Length)
            {
                if (TrySkipCommentOrLiteral(body, ref i))
                    continue;
                if (!IsIdentifierStart(body[i]))
                {
                    i++;
                    continue;
                }
                var start = i;
                while (i < body.Length && IsIdentifierPart(body[i]))
                    i++;
                if (body.Substring(start, i - start) !=
                        "migrationBuilder")
                    continue;
                SkipWhitespace(body, ref i);
                if (i >= body.Length || body[i] != '.')
                    continue;
                i++;
                SkipWhitespace(body, ref i);
                var nameStart = i;
                while (i < body.Length && IsIdentifierPart(body[i]))
                    i++;
                if (i == nameStart)
                    continue;
                var name = body.Substring(nameStart, i - nameStart);
                SkipWhitespace(body, ref i);
                if (i < body.Length && body[i] == '<')
                    SkipGenericArguments(body, ref i);
                SkipWhitespace(body, ref i);
                if (i >= body.Length || body[i] != '(')
                {
                    operations.Add(new MigrationOperation(name,
                        new Dictionary<string, string>()));
                    continue;
                }
                var arguments = ExtractBalanced(body, ref i);
                operations.Add(new MigrationOperation(name,
                    ParseNamedArguments(arguments)));
            }
            return operations;
        }

        /// <summary>
        /// وسائط مسماة من نص بين قوسي العملية: تقسيم عند
        /// الفواصل العليا فقط (لا داخل أقواس/مصفوفات/كتل
        /// لامبدا أو نصوص)، وكل مقطع «اسم: قيمة».
        /// </summary>
        private static Dictionary<string, string> ParseNamedArguments(
            string arguments)
        {
            var named = new Dictionary<string, string>(
                StringComparer.Ordinal);
            foreach (var segment in SplitTopLevel(arguments))
            {
                var colon = TopLevelColon(segment);
                if (colon < 0)
                    continue;
                var name = segment.Substring(0, colon).Trim();
                if (name.Length == 0 ||
                    !IsIdentifierStart(name[0]) ||
                    !name.All(IsIdentifierPart))
                    continue;
                if (!named.ContainsKey(name))
                    named[name] = segment.Substring(colon + 1).Trim();
            }
            return named;
        }

        private static IEnumerable<string> SplitTopLevel(string text)
        {
            var segments = new List<string>();
            var depth = 0;
            var start = 0;
            var i = 0;
            while (i < text.Length)
            {
                if (TrySkipCommentOrLiteral(text, ref i))
                    continue;
                switch (text[i])
                {
                    case '(':
                    case '[':
                    case '{':
                        depth++;
                        i++;
                        break;
                    case ')':
                    case ']':
                    case '}':
                        depth--;
                        i++;
                        break;
                    case ',' when depth == 0:
                        segments.Add(text.Substring(
                            start, i - start));
                        i++;
                        start = i;
                        break;
                    default:
                        i++;
                        break;
                }
            }
            segments.Add(text.Substring(start));
            return segments;
        }

        private static int TopLevelColon(string segment)
        {
            var depth = 0;
            var i = 0;
            while (i < segment.Length)
            {
                if (TrySkipCommentOrLiteral(segment, ref i))
                    continue;
                switch (segment[i])
                {
                    case '(':
                    case '[':
                    case '{':
                        depth++;
                        i++;
                        break;
                    case ')':
                    case ']':
                    case '}':
                        depth--;
                        i++;
                        break;
                    case ':' when depth == 0:
                        // «::» تأهيل اسم لا وسيط مسمى.
                        if (i + 1 < segment.Length &&
                            segment[i + 1] == ':')
                        {
                            i += 2;
                            break;
                        }
                        return i;
                    default:
                        i++;
                        break;
                }
            }
            return -1;
        }

        /// <summary>
        /// قيمة نص حرفي عادي أو verbatim مفكوكة الهروب، أو
        /// null إن لم تكن القيمة نصًا حرفيًا خالصًا (متغير/
        /// تعبير/مدمج) فلا تثبت البوابة بها شيئًا.
        /// </summary>
        private static string? StringLiteralValue(string? raw)
        {
            if (raw is null)
                return null;
            var text = raw.Trim();
            if (text.StartsWith("@\"", StringComparison.Ordinal))
            {
                if (text.Length < 3 || !text.EndsWith("\"",
                        StringComparison.Ordinal))
                    return null;
                return text.Substring(2, text.Length - 3)
                    .Replace("\"\"", "\"");
            }
            if (text.Length < 2 || text[0] != '"' ||
                text[text.Length - 1] != '"')
                return null;
            var value = new System.Text.StringBuilder();
            for (var i = 1; i < text.Length - 1; i++)
            {
                if (text[i] == '"')
                    return null;
                if (text[i] != '\\')
                {
                    value.Append(text[i]);
                    continue;
                }
                if (++i >= text.Length - 1)
                    return null;
                value.Append(text[i] switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '0' => '\0',
                    var escaped => escaped
                });
            }
            return value.ToString();
        }

        private static bool IsIdentifierStart(char ch) =>
            char.IsLetter(ch) || ch == '_';

        private static bool IsIdentifierPart(char ch) =>
            char.IsLetterOrDigit(ch) || ch == '_';

        private static void SkipWhitespace(string text, ref int i)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
        }

        private static void SkipGenericArguments(
            string text, ref int i)
        {
            var depth = 0;
            while (i < text.Length)
            {
                if (TrySkipCommentOrLiteral(text, ref i))
                    continue;
                if (text[i] == '<')
                    depth++;
                else if (text[i] == '>' && --depth == 0)
                {
                    i++;
                    return;
                }
                i++;
            }
        }

        /// <summary>
        /// نص الوسائط داخل قوسين متوازنين بدءًا من '(' عند
        /// <paramref name="i"/>، مع تقدم المؤشر لما بعد ')'.
        /// غير المنتهي يرجع ما تبقى فترفضه البوابة إغلاقًا.
        /// </summary>
        private static string ExtractBalanced(string text, ref int i)
        {
            var open = i;
            var depth = 0;
            while (i < text.Length)
            {
                if (TrySkipCommentOrLiteral(text, ref i))
                    continue;
                if (text[i] == '(')
                    depth++;
                else if (text[i] == ')' && --depth == 0)
                {
                    var inner = text.Substring(
                        open + 1, i - open - 1);
                    i++;
                    return inner;
                }
                i++;
            }
            return text.Substring(open + 1);
        }

        /// <summary>
        /// تخطي تعليق أو نص/حرف حرفي عند المؤشر إن وجد، حتى
        /// لا تُقرأ عملية مذكورة داخل تعليق/نص عمليةً فعلية
        /// ولا تكسر أقواس داخلها التوازن.
        /// </summary>
        private static bool TrySkipCommentOrLiteral(
            string text, ref int i)
        {
            if (i + 1 < text.Length && text[i] == '/' &&
                text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                    i++;
                return true;
            }
            if (i + 1 < text.Length && text[i] == '/' &&
                text[i + 1] == '*')
            {
                var end = text.IndexOf("*/", i + 2,
                    StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
                return true;
            }
            var verbatim = i + 1 < text.Length &&
                           text[i] == '@' && text[i + 1] == '"';
            if (verbatim || text[i] == '"')
            {
                i += verbatim ? 2 : 1;
                while (i < text.Length)
                {
                    if (!verbatim && text[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }
                    if (text[i] == '"')
                    {
                        if (verbatim && i + 1 < text.Length &&
                            text[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }
                        i++;
                        return true;
                    }
                    i++;
                }
                return true;
            }
            if (text[i] == '\'')
            {
                i++;
                while (i < text.Length)
                {
                    if (text[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }
                    if (text[i] == '\'')
                    {
                        i++;
                        return true;
                    }
                    i++;
                }
                return true;
            }
            return false;
        }

        // ---------- بوابة: صفحات Plan4 بلا تجريبي افتراضي ----------

        [Fact]
        public void Plan4Pages_ConstructorsLoadNoSampleDataByDefault()
        {
            var pagesDir = Path.Combine(
                FindRepoRoot(), "Views", "Plan4");
            var offenders = new List<string>();
            foreach (var file in Directory.EnumerateFiles(
                         pagesDir, "*.xaml.cs"))
            {
                var text = File.ReadAllText(file);
                foreach (Match ctor in Regex.Matches(text,
                             @"public\s+(\w+Content)\s*\(\s*\)\s*\{"))
                {
                    var body = ExtractBody(text, ctor.Index);
                    if (Regex.IsMatch(body,
                            @"\b(LoadDemo|LoadSample|BuildSample"
                            + @"|CreateDemo|LoadDemoData)\w*\s*\("))
                        offenders.Add(
                            $"{Path.GetFileName(file)}: "
                            + ctor.Groups[1].Value);
                }
            }
            Assert.True(offenders.Count == 0,
                "صفحات تفتح على بيانات تجريبية افتراضيًا: "
                + string.Join(", ", offenders));
        }

        private static string ExtractBody(string text, int start)
        {
            var open = text.IndexOf('{', start);
            if (open < 0) return string.Empty;
            var depth = 0;
            var i = open;
            while (i < text.Length)
            {
                // أقواس داخل تعليق/نص حرفي لا تدخل التوازن.
                if (TrySkipCommentOrLiteral(text, ref i))
                    continue;
                if (text[i] == '{')
                    depth++;
                else if (text[i] == '}' && --depth == 0)
                    return text.Substring(open, i - open + 1);
                i++;
            }
            return text.Substring(open);
        }
    }

}

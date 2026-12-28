using System;
using System.Collections.Generic;
using System.Linq;
using Plan4BoundaryFixtures.Billing;
using Plan4BoundaryFixtures.Clients;
using Plan4BoundaryFixtures.Reports;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 3 (مديولات): حدود المديولات وعقود الواجهات بينها
    /// وكشف الاعتماد الدائري على مستوى الأنواع. أنواع اصطناعية في
    /// namespaces مستقلة أسفل الملف؛ لا قاعدة بيانات ولا ملفات قائمة.
    /// </summary>
    public class Plan4ModuleBoundaryTests
    {
        private static ModuleBoundary ClientsBoundary(params string[] allowed) =>
            ModuleBoundary.FromTypes(
                "clients",
                new[] { "Plan4BoundaryFixtures.Clients" },
                new[] { typeof(IClientDirectory) },
                allowed);

        private static ModuleBoundary BillingBoundary(params string[] allowed) =>
            ModuleBoundary.FromTypes(
                "billing",
                new[] { "Plan4BoundaryFixtures.Billing" },
                new[] { typeof(IInvoiceLedger) },
                allowed);

        private static ModuleBoundary ReportsBoundary() => new(
            "reports", new[] { "Plan4BoundaryFixtures.Reports" });

        [Fact]
        public void ContractOnlyCrossing_IsClean_EvenWhenModulesUseEachOther()
        {
            // كل مديول يستعمل عقد الآخر فقط: اعتماد متبادل على مستوى
            // المديولات، لكن لا دورة على مستوى الأنواع لأن الواجهة
            // لا تعتمد على تنفيذ الطرف الآخر.
            var edges = TypeDependencyScanner.ExtractEdges(new[]
            {
                typeof(ClientStore), typeof(ClientBillingLink),
                typeof(InvoiceLedger),
            });

            var report = ModuleBoundaryAnalyzer.Analyze(
                new[] { ClientsBoundary("billing"), BillingBoundary("clients") },
                edges);

            Assert.True(report.IsClean, string.Join(" | ", report.Violations));
            Assert.Empty(report.Cycles);
            Assert.Contains(report.CrossModuleContractEdges, e =>
                e.FromType.EndsWith(".ClientBillingLink", StringComparison.Ordinal)
                && e.ToType.EndsWith(".IInvoiceLedger", StringComparison.Ordinal));
            Assert.Contains(report.CrossModuleContractEdges, e =>
                e.FromType.EndsWith(".InvoiceLedger", StringComparison.Ordinal)
                && e.ToType.EndsWith(".IClientDirectory", StringComparison.Ordinal));
        }

        [Fact]
        public void CrossModuleReferenceToInternalType_IsViolation()
        {
            // التقارير تمسك تنفيذ العملاء الداخلي مباشرة بدل عقده.
            var edges = TypeDependencyScanner.ExtractEdges(
                new[] { typeof(ClientReportBuilder) });

            var report = ModuleBoundaryAnalyzer.Analyze(
                new[] { ClientsBoundary(), ReportsBoundary() }, edges);

            Assert.False(report.IsClean);
            var violation = Assert.Single(report.Violations);
            Assert.Equal(
                ModuleBoundaryViolationKind.CrossModuleInternalAccess, violation.Kind);
            Assert.Equal("reports", violation.FromModuleKey);
            Assert.Equal("clients", violation.ToModuleKey);
            Assert.EndsWith(".ClientStore", violation.ToType!);
        }

        [Fact]
        public void ContractUseWithoutDeclaredDependency_IsViolation()
        {
            var edges = new[]
            {
                new TypeDependencyEdge(
                    "Plan4BoundaryFixtures.Clients.ClientBillingLink",
                    "Plan4BoundaryFixtures.Billing.IInvoiceLedger",
                    "Constructor"),
            };

            // العقد مُصدَّر فعلًا، لكن حدّ العملاء لم يعلن الاعتماد على الفوترة.
            var undeclared = ModuleBoundaryAnalyzer.Analyze(
                new[] { ClientsBoundary(), BillingBoundary() }, edges);
            var violation = Assert.Single(undeclared.Violations);
            Assert.Equal(
                ModuleBoundaryViolationKind.UndeclaredModuleDependency, violation.Kind);
            Assert.Empty(undeclared.CrossModuleContractEdges);

            var declared = ModuleBoundaryAnalyzer.Analyze(
                new[] { ClientsBoundary("billing"), BillingBoundary() }, edges);
            Assert.True(declared.IsClean);
            Assert.Single(declared.CrossModuleContractEdges);
        }

        [Fact]
        public void TypeCycle_IsDetectedWithConcretePath_InternalAccessAside()
        {
            // دورة أنواع داخل مديول واحد: لا مخالفة حدود، لكنها دورة.
            var boundary = new ModuleBoundary("app", new[] { "App" });
            var edges = new[]
            {
                new TypeDependencyEdge("App.Alpha", "App.Beta"),
                new TypeDependencyEdge("App.Beta", "App.Gamma"),
                new TypeDependencyEdge("App.Gamma", "App.Alpha"),
                new TypeDependencyEdge("App.Delta", "App.Alpha"), // ذيل لا دورة
            };

            var report = ModuleBoundaryAnalyzer.Analyze(new[] { boundary }, edges);

            Assert.Empty(report.Violations);
            Assert.False(report.IsClean);
            var cycle = Assert.Single(report.Cycles);
            Assert.False(cycle.IsSelfLoop);
            Assert.Equal(new[] { "App.Alpha", "App.Beta", "App.Gamma" }, cycle.Types);
            Assert.Equal(
                new[] { "App.Alpha", "App.Beta", "App.Gamma", "App.Alpha" },
                cycle.Path);
        }

        [Fact]
        public void FindTypeCycles_ReportsSelfLoopAndIgnoresAcyclicChains()
        {
            var cycles = ModuleBoundaryAnalyzer.FindTypeCycles(new[]
            {
                new TypeDependencyEdge("App.One", "App.Two"),
                new TypeDependencyEdge("App.Two", "App.Three"),
                new TypeDependencyEdge("App.Selfish", "App.Selfish"),
                // تكرار الحافة لا يضاعف الدورة
                new TypeDependencyEdge("App.Selfish", "App.Selfish", "Method:Again"),
            });

            var cycle = Assert.Single(cycles);
            Assert.True(cycle.IsSelfLoop);
            Assert.Equal(new[] { "App.Selfish" }, cycle.Types);
            Assert.Equal(new[] { "App.Selfish", "App.Selfish" }, cycle.Path);
            Assert.Empty(ModuleBoundaryAnalyzer.FindTypeCycles(
                Array.Empty<TypeDependencyEdge>()));
        }

        [Fact]
        public void OverlappingPrefixesAndUnknownDependency_AreViolations()
        {
            var alpha = new ModuleBoundary(
                "alpha", new[] { "App.Alpha" },
                allowedDependencies: new[] { "ghost" });
            var nested = new ModuleBoundary("nested", new[] { "App.Alpha.Sub" });

            var report = ModuleBoundaryAnalyzer.Analyze(
                new[] { nested, alpha }, Array.Empty<TypeDependencyEdge>());

            Assert.Contains(report.Violations, v =>
                v.Kind == ModuleBoundaryViolationKind.OverlappingNamespace
                && v.FromModuleKey == "alpha" && v.ToModuleKey == "nested");
            Assert.Contains(report.Violations, v =>
                v.Kind == ModuleBoundaryViolationKind.UnknownAllowedDependency
                && v.ToModuleKey == "ghost");
            Assert.False(report.IsClean);
        }

        [Fact]
        public void Scanner_UnwrapsGenericsAndExcludesSelfReference()
        {
            var linkEdges = TypeDependencyScanner.ExtractEdges(
                new[] { typeof(ClientBillingLink) });
            // الخاصية IReadOnlyList<IInvoiceLedger> حافة إلى العقد نفسه.
            Assert.Contains(linkEdges, e =>
                e.ToType == "Plan4BoundaryFixtures.Billing.IInvoiceLedger"
                && e.Member == "Property:Ledgers");

            var storeEdges = TypeDependencyScanner.ExtractEdges(
                new[] { typeof(ClientStore) });
            Assert.Contains(storeEdges, e =>
                e.ToType == "Plan4BoundaryFixtures.Clients.IClientDirectory"
                && e.Member == "Interface");
            // Refresh تعيد النوع نفسه: إشارة ذاتية ليست اعتمادًا.
            Assert.DoesNotContain(storeEdges, e => e.FromType == e.ToType);
        }

        [Fact]
        public void ExternalTypesAreIgnored_AndResultIsDeterministic()
        {
            var boundaries = new[] { ClientsBoundary(), ReportsBoundary() };
            var edges = new[]
            {
                new TypeDependencyEdge(
                    "Plan4BoundaryFixtures.Reports.ClientReportBuilder",
                    "System.DateTime"),
                new TypeDependencyEdge(
                    "Outside.SomeTool",
                    "Plan4BoundaryFixtures.Clients.ClientStore"),
                new TypeDependencyEdge(
                    "Plan4BoundaryFixtures.Reports.ClientReportBuilder",
                    "Plan4BoundaryFixtures.Clients.ClientStore", "Field:_store"),
                // نفس الحافة بعضو آخر: تُدمج فلا تتكرر المخالفة
                new TypeDependencyEdge(
                    "Plan4BoundaryFixtures.Reports.ClientReportBuilder",
                    "Plan4BoundaryFixtures.Clients.ClientStore", "Constructor"),
            };

            var first = ModuleBoundaryAnalyzer.Analyze(boundaries, edges);
            var shuffled = ModuleBoundaryAnalyzer.Analyze(
                boundaries.Reverse().ToArray(), edges.Reverse().ToArray());

            var violation = Assert.Single(first.Violations);
            Assert.Equal("Constructor", violation.Member); // أصغر اسم عضو بعد الدمج
            Assert.Equal(
                first.Violations.Select(v => v.ToString()).ToArray(),
                shuffled.Violations.Select(v => v.ToString()).ToArray());
            Assert.Equal(3, first.ExaminedEdgeCount);
        }

        [Fact]
        public void BoundaryDefinition_RejectsInvalidContractsAndShapes()
        {
            // عقد ليس واجهة، وعقد خارج بادئات مديوله، واعتماد على النفس.
            Assert.Throws<ArgumentException>(() => ModuleBoundary.FromTypes(
                "clients", new[] { "Plan4BoundaryFixtures.Clients" },
                new[] { typeof(ClientStore) }));
            Assert.Throws<ArgumentException>(() => ModuleBoundary.FromTypes(
                "clients", new[] { "Plan4BoundaryFixtures.Clients" },
                new[] { typeof(IInvoiceLedger) }));
            Assert.Throws<ArgumentException>(() => ClientsBoundary("clients"));
            Assert.Throws<ArgumentException>(() =>
                new ModuleBoundary("bad", new[] { "App..Clients" }));
            Assert.Throws<ArgumentException>(() =>
                new ModuleBoundary("bad", Array.Empty<string>()));
            Assert.Throws<ArgumentException>(() =>
                new TypeDependencyEdge("App.Alpha", " "));

            // حدّان لنفس المديول خطأ تعريف لا مخالفة تقرير.
            Assert.Throws<ArgumentException>(() => ModuleBoundaryAnalyzer.Analyze(
                new[] { ClientsBoundary(), ClientsBoundary() },
                Array.Empty<TypeDependencyEdge>()));

            var boundary = ClientsBoundary("billing");
            Assert.True(boundary.OwnsType(typeof(ClientStore)));
            Assert.True(boundary.IsContract(typeof(IClientDirectory)));
            Assert.False(boundary.IsContract(typeof(ClientStore)));
            Assert.True(boundary.AllowsDependencyOn(" Billing "));
        }
    }
}

namespace Plan4BoundaryFixtures.Clients
{
    /// <summary>عقد العملاء المُصدَّر لغيرهم.</summary>
    public interface IClientDirectory
    {
        string? FindName(int clientId);
    }

    /// <summary>تنفيذ داخلي: مرجعه من مديول آخر مخالفة حدّ.</summary>
    internal sealed class ClientStore : IClientDirectory
    {
        public string? FindName(int clientId) => null;
        public ClientStore Refresh() => this;
    }

    /// <summary>يستعمل عقد الفوترة منشئًا وخاصية عامة الوسائط.</summary>
    public sealed class ClientBillingLink
    {
        public ClientBillingLink(
            Plan4BoundaryFixtures.Billing.IInvoiceLedger ledger) =>
            Ledger = ledger;

        public Plan4BoundaryFixtures.Billing.IInvoiceLedger Ledger { get; }

        public IReadOnlyList<Plan4BoundaryFixtures.Billing.IInvoiceLedger>
            Ledgers { get; } =
            Array.Empty<Plan4BoundaryFixtures.Billing.IInvoiceLedger>();
    }
}

namespace Plan4BoundaryFixtures.Billing
{
    /// <summary>عقد الفوترة المُصدَّر لغيرها.</summary>
    public interface IInvoiceLedger
    {
        decimal BalanceFor(int clientId);
    }

    /// <summary>تنفيذ داخلي يعتمد على عقد العملاء لا تنفيذه.</summary>
    internal sealed class InvoiceLedger : IInvoiceLedger
    {
        public InvoiceLedger(IClientDirectory directory) => Directory = directory;

        public IClientDirectory Directory { get; }

        public decimal BalanceFor(int clientId) =>
            Directory.FindName(clientId) is null ? 0m : 1m;
    }
}

namespace Plan4BoundaryFixtures.Reports
{
    /// <summary>يكسر الحدّ: يمسك تنفيذ العملاء الداخلي مباشرة.</summary>
    internal sealed class ClientReportBuilder
    {
        private readonly ClientStore _store;

        public ClientReportBuilder(ClientStore store) => _store = store;

        public string? Title(int clientId) => _store.FindName(clientId);
    }
}

using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Composition;
using SimpleAccountingAppNew.Services.Contracts;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// جذر التركيب الواحد: عقود النواة المختارة مسجلة
    /// بأعمارها، تنفيذات المضيف تمرَّر من الخارج، وتجاوزات
    /// الاختبار تغلب تسجيلات النواة (TryAdd) فلا تُلمس
    /// قاعدة حقيقية أبدًا — مصنع السياق هنا InMemory.
    /// </summary>
    public class AppCompositionRootTests
    {
        private sealed class FakeNotifier : IUserNotifier
        {
            public void Warning(string title, string message) { }
            public void Toast(string title, string message) { }
        }

        private sealed class FakeAuditSink : IExportAuditSink
        {
            public void Record(ExportAuditEntry entry) { }
        }

        private static IServiceProvider BuildForTests(
            FakeNotifier notifier, FakeAuditSink sink) =>
            AppCompositionRoot.Build(services =>
            {
                services.AddSingleton<IUserNotifier>(notifier);
                services.AddSingleton<IExportAuditSink>(sink);
                services.AddSingleton<IDbContextFactory<AppDbContext>>(
                    new AppDbContextFactory(
                        new DbContextOptionsBuilder<AppDbContext>()
                            .UseInMemoryDatabase(
                                Guid.NewGuid().ToString())
                            .Options));
            }, validateOnBuild: true);

        [Fact]
        public void CoreContracts_ResolveWithDeclaredLifetimes()
        {
            var notifier = new FakeNotifier();
            var sink = new FakeAuditSink();
            using var provider = (ServiceProvider)BuildForTests(notifier, sink);

            // تنفيذات المضيف/التجاوزات هي نفسها المحلولة.
            Assert.Same(notifier,
                provider.GetRequiredService<IUserNotifier>());
            Assert.Same(sink,
                provider.GetRequiredService<IExportAuditSink>());

            // مفردات النواة: نسخة واحدة للعملية.
            Assert.Same(
                provider.GetRequiredService<IAppLogger>(),
                provider.GetRequiredService<IAppLogger>());
            Assert.Same(
                provider.GetRequiredService<IPermissionChecker>(),
                provider.GetRequiredService<IPermissionChecker>());
            Assert.Same(
                provider.GetRequiredService<
                    IDbContextFactory<AppDbContext>>(),
                provider.GetRequiredService<
                    IDbContextFactory<AppDbContext>>());

            // التصدير عابر وبصيغه القائمة كما هي.
            var first = provider.GetRequiredService<IExportService>();
            var second = provider.GetRequiredService<IExportService>();
            Assert.NotSame(first, second);
            Assert.True(first.Supports(ExportFormat.Excel));
            Assert.True(first.Supports(ExportFormat.Pdf));
            Assert.False(first.Supports(ExportFormat.Word));
        }

        [Fact]
        public void TodoService_IsScoped_NeverFromRoot()
        {
            using var provider = (ServiceProvider)BuildForTests(
                new FakeNotifier(), new FakeAuditSink());

            Assert.Throws<InvalidOperationException>(
                () => provider.GetRequiredService<ITodoService>());

            using var scopeA = provider.CreateScope();
            using var scopeB = provider.CreateScope();
            Assert.Same(
                scopeA.ServiceProvider
                    .GetRequiredService<ITodoService>(),
                scopeA.ServiceProvider
                    .GetRequiredService<ITodoService>());
            Assert.NotSame(
                scopeA.ServiceProvider
                    .GetRequiredService<ITodoService>(),
                scopeB.ServiceProvider
                    .GetRequiredService<ITodoService>());
        }

        [Fact]
        public void PermissionChecker_DelegatesToSingleMatrix()
        {
            using var provider = (ServiceProvider)BuildForTests(
                new FakeNotifier(), new FakeAuditSink());
            var checker = provider
                .GetRequiredService<IPermissionChecker>();

            foreach (var role in new[]
                     {
                         UserRole.Admin, UserRole.Manager,
                         UserRole.Accountant, UserRole.Employee,
                         UserRole.Viewer,
                     })
            foreach (var permission in new[]
                     {
                         AppPermission.View, AppPermission.Create,
                         AppPermission.Delete, AppPermission.Export,
                         AppPermission.ManageSettings,
                     })
                Assert.Equal(
                    PermissionService.Can(role, permission),
                    checker.Can(role, permission));
            Assert.False(checker.Can(null, AppPermission.View));
        }

        [Fact]
        public void Initialize_IsOnce_AndResetClears()
        {
            AppCompositionRoot.ResetForTests();
            try
            {
                var first = AppCompositionRoot.Initialize(services =>
                    services.AddSingleton<IUserNotifier>(
                        new FakeNotifier()));
                var second = AppCompositionRoot.Initialize();
                Assert.Same(first, second);
                Assert.Same(first, AppCompositionRoot.Current);
            }
            finally
            {
                AppCompositionRoot.ResetForTests();
            }
            Assert.Null(AppCompositionRoot.Current);
        }
    }
}

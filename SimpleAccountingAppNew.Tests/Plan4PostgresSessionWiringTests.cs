using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// توصيل سياق جلسة RLS فعليًا (نقطة 5): هوية المستخدم
    /// المسجل تصل معترض الاتصال في مسار إنشاء DbContext
    /// للإنتاج، بلا سيرفر PostgreSQL فعلي (اتصال وهمي
    /// يلتقط أمر set_config ومعاملاته). التطبيق على سيرفر
    /// وبوابات ما قبل الدخول والوسيط:
    /// docs/CLAUDE-FIX-5-SERVER-SECURITY.md.
    /// </summary>
    public class Plan4PostgresSessionWiringTests
    {
        // ---------- مصنع الهوية: فشل مغلق بلا استثناء ----------

        [Theory]
        [InlineData(UserRole.Admin, "Admin")]
        [InlineData(UserRole.Manager, "Manager")]
        [InlineData(UserRole.Accountant, "Accountant")]
        [InlineData(UserRole.Employee, "Employee")]
        [InlineData(UserRole.Viewer, "Viewer")]
        public void Factory_OfficeRolesMapToRlsRoleNames(
            UserRole role, string expected)
        {
            var identity = PostgresSessionIdentityFactory
                .FromAppUser(7, role, null, true, "device-1");
            Assert.NotNull(identity);
            Assert.Equal(7, identity!.UserId);
            Assert.Equal(expected, identity.AppRole);
            Assert.Null(identity.AssociationId);
            Assert.Equal("device-1", identity.DeviceId);
        }

        [Fact]
        public void Factory_BoardMemberCarriesAssociationOnly()
        {
            var board = PostgresSessionIdentityFactory
                .FromAppUser(
                    9, UserRole.BoardMember, 3, true, "device-1");
            Assert.NotNull(board);
            Assert.Equal("BoardMember", board!.AppRole);
            Assert.Equal(3, board.AssociationId);

            // ربط اتحاد قديم على دور مكتبي لا يُعلن في الجلسة.
            var office = PostgresSessionIdentityFactory
                .FromAppUser(
                    9, UserRole.Accountant, 3, true, "device-1");
            Assert.NotNull(office);
            Assert.Null(office!.AssociationId);
        }

        [Fact]
        public void Factory_InvalidSessionIsNoIdentityNotThrow()
        {
            // لا مستخدم/دور، معرّف فاسد، حساب معطَّل، دور
            // خارج التعداد، مجلس بلا اتحاد: كلها «لا هوية»
            // (قيم فارغة، صفر صفوف بعد RLS) لا انهيار اتصال.
            Assert.Null(PostgresSessionIdentityFactory
                .FromAppUser(null, UserRole.Admin, null, true, "d"));
            Assert.Null(PostgresSessionIdentityFactory
                .FromAppUser(7, null, null, true, "d"));
            Assert.Null(PostgresSessionIdentityFactory
                .FromAppUser(0, UserRole.Admin, null, true, "d"));
            Assert.Null(PostgresSessionIdentityFactory
                .FromAppUser(-1, UserRole.Admin, null, true, "d"));
            Assert.Null(PostgresSessionIdentityFactory
                .FromAppUser(7, UserRole.Admin, null, false, "d"));
            Assert.Null(PostgresSessionIdentityFactory
                .FromAppUser(
                    7, (UserRole)999, null, true, "d"));
            Assert.Null(PostgresSessionIdentityFactory
                .FromAppUser(
                    7, UserRole.BoardMember, null, true, "d"));
            Assert.Null(PostgresSessionIdentityFactory
                .FromAppUser(
                    7, UserRole.BoardMember, 0, true, "d"));
        }

        [Fact]
        public void Factory_BlankDeviceFallsBackNeverEmpty()
        {
            var identity = PostgresSessionIdentityFactory
                .FromAppUser(7, UserRole.Viewer, null, true, "  ");
            Assert.NotNull(identity);
            Assert.False(string.IsNullOrWhiteSpace(
                identity!.DeviceId));
        }

        // ---------- جسر سطح المكتب: من المستخدم المسجل ----------

        [Fact]
        public void Bridge_ReadsLoggedInUserAndLogoutClears()
        {
            var previous = CurrentUser.LoggedInUser;
            try
            {
                CurrentUser.LoggedInUser = null;
                Assert.Null(CurrentUserSessionIdentity.Current());

                CurrentUser.LoggedInUser = new User
                {
                    Id = 42,
                    Username = "acct",
                    Role = UserRole.Accountant,
                    IsActive = true
                };
                var identity = CurrentUserSessionIdentity.Current();
                Assert.NotNull(identity);
                Assert.Equal(42, identity!.UserId);
                Assert.Equal("Accountant", identity.AppRole);
                Assert.False(string.IsNullOrWhiteSpace(
                    identity.DeviceId));

                // خروج: الهوية التالية فارغة، فلا يرث اتصال
                // مجمّع هوية المستخدم السابق.
                CurrentUser.LoggedInUser = null;
                Assert.Null(CurrentUserSessionIdentity.Current());
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
            }
        }

        // ---------- المعترض: app.* بمعاملات مربوطة ----------

        [Fact]
        public void Interceptor_WritesIdentityAsBoundParameters()
        {
            var connection = new FakeConnection();
            var interceptor = new PostgresSessionContextInterceptor(
                () => new PostgresSessionIdentity(
                    7, "BoardMember", 3, "device-1"));
            interceptor.ConnectionOpened(connection, null!);

            var command = Assert.Single(connection.Commands);
            Assert.Contains(
                "set_config('app.user_id', @user_id, false)",
                command.CommandText);
            Assert.Contains(
                "set_config('app.user_role', @user_role, false)",
                command.CommandText);
            Assert.Contains(
                "set_config('app.association_id', "
                + "@association_id, false)",
                command.CommandText);
            Assert.Contains(
                "set_config('triplea.actor', @user_id, false)",
                command.CommandText);
            Assert.Contains(
                "set_config('triplea.device_id', @device_id, "
                + "false)",
                command.CommandText);
            // قيم مربوطة لا مبنية في النص: لا حقن ولا اقتباس.
            Assert.DoesNotContain("'7'", command.CommandText);
            Assert.Equal("7", command.ParameterValue("@user_id"));
            Assert.Equal(
                "BoardMember", command.ParameterValue("@user_role"));
            Assert.Equal(
                "3", command.ParameterValue("@association_id"));
            Assert.Equal(
                "device-1", command.ParameterValue("@device_id"));
            Assert.Equal(1, command.ExecuteCount);
        }

        [Fact]
        public void Interceptor_NoIdentityWritesEmptyExplicitly()
        {
            // قبل الدخول/بعد الخروج: فارغ صراحة حتى لا يرث
            // اتصال مجمّع هوية سابقة، وRLS ترى «لا هوية».
            var connection = new FakeConnection();
            var interceptor = new PostgresSessionContextInterceptor(
                () => null);
            interceptor.ConnectionOpened(connection, null!);

            var command = Assert.Single(connection.Commands);
            Assert.Equal("", command.ParameterValue("@user_id"));
            Assert.Equal("", command.ParameterValue("@user_role"));
            Assert.Equal(
                "", command.ParameterValue("@association_id"));
            Assert.Equal("", command.ParameterValue("@device_id"));
        }

        [Fact]
        public async Task Interceptor_AsyncPathWritesIdentity()
        {
            var connection = new FakeConnection();
            var interceptor = new PostgresSessionContextInterceptor(
                () => new PostgresSessionIdentity(
                    5, "Manager", null, "device-2"));
            await interceptor.ConnectionOpenedAsync(
                connection, null!);

            var command = Assert.Single(connection.Commands);
            Assert.Equal("5", command.ParameterValue("@user_id"));
            Assert.Equal(
                "Manager", command.ParameterValue("@user_role"));
            Assert.Equal(
                "", command.ParameterValue("@association_id"));
        }

        // ---------- التوصيل في مسار إنشاء السياق ----------

        private static PostgresDeviceSettings Settings() => new(
            Host: "localhost",
            Database: "triplea",
            Username: "triplea_app_rw");

        [Fact]
        public void Configure_AddsSessionInterceptorOnceAndReusesIt()
        {
            Func<PostgresSessionIdentity?> provider =
                CurrentUserSessionIdentity.Current;

            var first = new DbContextOptionsBuilder();
            PostgresRuntimeProvider.Configure(
                first, Settings(), "test-secret", provider);
            var second = new DbContextOptionsBuilder();
            PostgresRuntimeProvider.Configure(
                second, Settings(), "test-secret", provider);

            var firstInterceptor = Assert.Single(
                InterceptorsOf(first.Options)
                    .OfType<PostgresSessionContextInterceptor>());
            var secondInterceptor = Assert.Single(
                InterceptorsOf(second.Options)
                    .OfType<PostgresSessionContextInterceptor>());
            // نفس النسخة: OnConfiguring يعمل مع كل سياق،
            // ومعترض جديد كل مرة يكاثر مزوّد خدمة EF.
            Assert.Same(firstInterceptor, secondInterceptor);
        }

        [Fact]
        public void Configure_WithoutIdentityAddsNoInterceptor()
        {
            // نداءات التصميم/الترحيل وحدها بلا هوية جلسة.
            var builder = new DbContextOptionsBuilder();
            PostgresRuntimeProvider.Configure(
                builder, Settings(), "test-secret");
            Assert.Empty(InterceptorsOf(builder.Options)
                .OfType<PostgresSessionContextInterceptor>());
        }

        private static IEnumerable<object> InterceptorsOf(
            DbContextOptions options) =>
            options.FindExtension<CoreOptionsExtension>()
                ?.Interceptors ?? Enumerable.Empty<object>();

        [Fact]
        public void ProductionPath_PassesCurrentUserIdentity()
        {
            // حارس توصيل: مسار الإنتاج في AppDbContext يمرر
            // مزوّد هوية المستخدم المسجل فعليًا، لا يكتفي
            // بوجود المعترض في المكتبة.
            string root = FindRepoRoot();
            string code = File.ReadAllText(Path.Combine(
                root, "AppDbContext.02DbSets.cs"));
            Assert.Contains(
                "CurrentUserSessionIdentity.Current", code);
            Assert.Contains(
                "PostgresRuntimeProvider.Configure(", code);
        }

        [Fact]
        public void BrokerHost_WiresAmbientInterceptorOnNpgsqlOnly()
        {
            string root = FindRepoRoot();
            string program = File.ReadAllText(Path.Combine(
                root, "PortalHost", "Program.cs"));
            Assert.Contains(
                "PostgresSessionAmbient.Provider", program);
            Assert.Contains(
                "PostgresSessionContextInterceptor", program);
            // المعترض بعد UseNpgsql لا في فرع SQLite التجريبي:
            // set_config لغة PostgreSQL وحدها.
            Assert.True(
                program.IndexOf("UseNpgsql", StringComparison.Ordinal)
                < program.IndexOf(
                    "PostgresSessionAmbient.Provider",
                    StringComparison.Ordinal));
            string csproj = File.ReadAllText(Path.Combine(
                root, "PortalHost", "TripleA.PortalHost.csproj"));
            Assert.Contains(
                "PostgresSessionIdentityFactory.cs", csproj);
            Assert.Contains(
                "PostgresSessionContextInterceptor.cs", csproj);
        }

        // ---------- هيكل الوسيط: ambient لكل طلب ----------

        [Fact]
        public void Ambient_ScopeRestoresPreviousIdentity()
        {
            Assert.Null(PostgresSessionAmbient.Current);
            var outer = new PostgresSessionIdentity(
                1, "Admin", null, "broker");
            var inner = new PostgresSessionIdentity(
                2, "Viewer", null, "broker");
            using (PostgresSessionAmbient.Begin(outer))
            {
                Assert.Same(outer, PostgresSessionAmbient.Current);
                using (PostgresSessionAmbient.Begin(inner))
                    Assert.Same(
                        inner, PostgresSessionAmbient.Current);
                Assert.Same(outer, PostgresSessionAmbient.Current);
            }
            Assert.Null(PostgresSessionAmbient.Current);
            Assert.Null(PostgresSessionAmbient.Provider());
        }

        [Fact]
        public async Task Ambient_ParallelRequestsDoNotLeak()
        {
            async Task<long?> Run(long userId)
            {
                using (PostgresSessionAmbient.Begin(
                           new PostgresSessionIdentity(
                               userId, "Accountant", null,
                               "broker")))
                {
                    await Task.Delay(20);
                    return PostgresSessionAmbient.Current?.UserId;
                }
            }

            var results = await Task.WhenAll(Run(11), Run(22));
            Assert.Equal(new long?[] { 11, 22 }, results);
            Assert.Null(PostgresSessionAmbient.Current);
        }

        [Fact]
        public void Ambient_InvalidIdentityRejectedExplicitly()
        {
            // الوسيط يبني الهوية من رمز متحقق منه؛ فسادها
            // خطأ برمجي يُعلن عند الضبط لا صفر صفوف صامت.
            Assert.Throws<ArgumentException>(() =>
                PostgresSessionAmbient.Begin(
                    new PostgresSessionIdentity(
                        1, "BoardMember", null, "broker")));
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        // ---------- اتصال وهمي يلتقط أمر السياق ----------

        private sealed class FakeConnection : DbConnection
        {
            public List<FakeCommand> Commands { get; } = new();

            [AllowNull]
            public override string ConnectionString { get; set; }
                = string.Empty;
            public override string Database => "triplea";
            public override string DataSource => "fake";
            public override string ServerVersion => "16.0";
            public override ConnectionState State =>
                ConnectionState.Open;

            public override void ChangeDatabase(string databaseName)
            {
            }

            public override void Close()
            {
            }

            public override void Open()
            {
            }

            protected override DbTransaction BeginDbTransaction(
                IsolationLevel isolationLevel) =>
                throw new NotSupportedException();

            protected override DbCommand CreateDbCommand()
            {
                var command = new FakeCommand(this);
                Commands.Add(command);
                return command;
            }
        }

        private sealed class FakeCommand : DbCommand
        {
            private readonly FakeConnection _connection;
            private readonly FakeParameterCollection _parameters =
                new();

            public FakeCommand(FakeConnection connection) =>
                _connection = connection;

            public int ExecuteCount { get; private set; }

            public string? ParameterValue(string name) =>
                _parameters.Items
                    .First(p => p.ParameterName == name)
                    .Value as string;

            [AllowNull]
            public override string CommandText { get; set; }
                = string.Empty;
            public override int CommandTimeout { get; set; }
            public override CommandType CommandType { get; set; }
            public override bool DesignTimeVisible { get; set; }
            public override UpdateRowSource UpdatedRowSource
            {
                get;
                set;
            }

            protected override DbConnection? DbConnection
            {
                get => _connection;
                set => throw new NotSupportedException();
            }

            protected override DbParameterCollection
                DbParameterCollection => _parameters;

            protected override DbTransaction? DbTransaction
            {
                get => null;
                set => throw new NotSupportedException();
            }

            public override void Cancel()
            {
            }

            public override int ExecuteNonQuery()
            {
                ExecuteCount++;
                return 1;
            }

            public override object? ExecuteScalar() => null;

            public override void Prepare()
            {
            }

            protected override DbParameter CreateDbParameter() =>
                new FakeParameter();

            protected override DbDataReader ExecuteDbDataReader(
                CommandBehavior behavior) =>
                throw new NotSupportedException();
        }

        private sealed class FakeParameter : DbParameter
        {
            public override DbType DbType { get; set; }
            public override ParameterDirection Direction
            {
                get;
                set;
            }
            public override bool IsNullable { get; set; }
            [AllowNull]
            public override string ParameterName { get; set; }
                = string.Empty;
            public override int Size { get; set; }
            [AllowNull]
            public override string SourceColumn { get; set; }
                = string.Empty;
            public override bool SourceColumnNullMapping
            {
                get;
                set;
            }
            public override object? Value { get; set; }

            public override void ResetDbType()
            {
            }
        }

        private sealed class FakeParameterCollection
            : DbParameterCollection
        {
            public List<FakeParameter> Items { get; } = new();

            public override int Count => Items.Count;
            public override object SyncRoot => this;

            public override int Add(object? value)
            {
                Items.Add((FakeParameter)value!);
                return Items.Count - 1;
            }

            public override void AddRange(Array values)
            {
                foreach (var value in values)
                    Add(value);
            }

            public override void Clear() => Items.Clear();

            public override bool Contains(object? value) =>
                Items.Contains((FakeParameter)value!);

            public override bool Contains(string value) =>
                Items.Any(p => p.ParameterName == value);

            public override void CopyTo(Array array, int index) =>
                ((ICollection)Items).CopyTo(array, index);

            public override IEnumerator GetEnumerator() =>
                Items.GetEnumerator();

            protected override DbParameter GetParameter(int index) =>
                Items[index];

            protected override DbParameter GetParameter(string name) =>
                Items.First(p => p.ParameterName == name);

            public override int IndexOf(object? value) =>
                Items.IndexOf((FakeParameter)value!);

            public override int IndexOf(string parameterName) =>
                Items.FindIndex(
                    p => p.ParameterName == parameterName);

            public override void Insert(int index, object? value) =>
                Items.Insert(index, (FakeParameter)value!);

            public override void Remove(object? value) =>
                Items.Remove((FakeParameter)value!);

            public override void RemoveAt(int index) =>
                Items.RemoveAt(index);

            public override void RemoveAt(string parameterName) =>
                Items.RemoveAll(
                    p => p.ParameterName == parameterName);

            protected override void SetParameter(
                int index, DbParameter value) =>
                Items[index] = (FakeParameter)value!;

            protected override void SetParameter(
                string parameterName, DbParameter value)
            {
                int index = IndexOf(parameterName);
                if (index >= 0)
                    Items[index] = (FakeParameter)value!;
                else
                    Items.Add((FakeParameter)value!);
            }
        }
    }
}

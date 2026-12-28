using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// هوية جلسة نقطة 5 كما يعلنها التطبيق (أو وسيط API لاحقًا
    /// من رمز مصادقته): مستخدم ودوره واتحاده إن كان عضو مجلس
    /// ومعرّف الجهاز. تُكتب في سياق اتصال PostgreSQL عند كل
    /// فتح اتصال فتقرأها سياسات RLS (app.*) وtrigger التدقيق
    /// (triplea.actor/device_id) معًا.
    /// </summary>
    public sealed record PostgresSessionIdentity(
        long UserId,
        string AppRole,
        long? AssociationId,
        string DeviceId)
    {
        public void Validate()
        {
            if (UserId <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(UserId), "معرّف مستخدم الجلسة موجب.");
            if (!PostgresRlsHardening.IsKnownAppRole(AppRole))
                throw new ArgumentException(
                    "دور تطبيق غير معروف: " + AppRole,
                    nameof(AppRole));
            if (AppRole == "BoardMember" && AssociationId is null)
                throw new ArgumentException(
                    "عضو مجلس بلا اتحاد مرتبط: جلسة مرفوضة "
                    + "(فشل مغلق).",
                    nameof(AssociationId));
            if (AssociationId is <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(AssociationId));
            if (string.IsNullOrWhiteSpace(DeviceId))
                throw new ArgumentException(
                    "معرّف جهاز فارغ.", nameof(DeviceId));
        }
    }

    /// <summary>
    /// يكتب هوية الجلسة في كل اتصال يُفتح، بمعاملات مربوطة لا
    /// ببناء نص. غياب الهوية (قبل تسجيل الدخول/تهيئة) يكتب
    /// قيمًا فارغة صراحة: لا يرث اتصال مجمّع هوية مستخدم
    /// سابق، وسياسات RLS ترى «لا هوية» فتغلق (صفر صفوف).
    /// الكتابة عند الفتح لا عند كل استعلام: هوية واحدة لكل
    /// اتصال، وتغيّر المستخدم يفتح سياقات/اتصالات جديدة في
    /// التطبيق؛ من يبدّل مستخدمًا على اتصال مفتوح نفسه ملزم
    /// بإعادة ضبط السياق أو إغلاق الاتصال.
    /// حدّ صريح: القيم إعلان من العميل ما دام الجهاز عميل
    /// PostgreSQL مباشرًا؛ تصبح موثوقة حين يضبطها وسيط API
    /// وحده من رمز مصادقة (docs/CLAUDE-FIX-5-SERVER-SECURITY.md).
    /// </summary>
    public sealed class PostgresSessionContextInterceptor
        : DbConnectionInterceptor
    {
        private readonly Func<PostgresSessionIdentity?> _identity;

        public PostgresSessionContextInterceptor(
            Func<PostgresSessionIdentity?> identity)
        {
            _identity = identity
                ?? throw new ArgumentNullException(nameof(identity));
        }

        private const string SetContextSql =
            "SELECT set_config('app.user_id', @user_id, false), "
            + "set_config('app.user_role', @user_role, false), "
            + "set_config('app.association_id', @association_id, "
            + "false), "
            + "set_config('triplea.actor', @user_id, false), "
            + "set_config('triplea.device_id', @device_id, false)";

        private DbCommand BuildCommand(DbConnection connection)
        {
            var identity = _identity();
            identity?.Validate();
            var command = connection.CreateCommand();
            command.CommandText = SetContextSql;
            AddParameter(command, "@user_id",
                identity?.UserId.ToString() ?? string.Empty);
            AddParameter(command, "@user_role",
                identity?.AppRole ?? string.Empty);
            AddParameter(command, "@association_id",
                identity?.AssociationId?.ToString()
                ?? string.Empty);
            AddParameter(command, "@device_id",
                identity?.DeviceId ?? string.Empty);
            return command;
        }

        private static void AddParameter(
            DbCommand command, string name, string value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        public override void ConnectionOpened(
            DbConnection connection, ConnectionEndEventData eventData)
        {
            using var command = BuildCommand(connection);
            command.ExecuteNonQuery();
            base.ConnectionOpened(connection, eventData);
        }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            await using var command = BuildCommand(connection);
            await command.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
            await base.ConnectionOpenedAsync(
                    connection, eventData, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}

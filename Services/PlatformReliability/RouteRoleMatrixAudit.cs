// RouteRoleMatrixAudit.cs — تدقيق «صلاحيات مسار × دور»
// (2026-12-26).
//
// ما كان موجودًا قبل هذا الملف ولا يُكرَّر هنا:
// - مصفوفة دور × صلاحية واحدة (PermissionService.Matrix) —
//   Admin كل شيء، وManager الكل عدا إدارة المستخدمين
//   والاستعادة، والمحاسب/الموظف/المشاهد بحدودهم الموثقة.
// - سجل مسارات Shell المركزي بصلاحية كل وجهة وفحص فتحها
//   وسبب رفضها (ShellRouteRegistry.CanAccess/DeniedReason)،
//   يستهلكه الشريط الجانبي والقوائم والبحث.
// الناقص: لا صورة شاملة واحدة «كل مسار × كل دور» تُراجَع
// دفعة واحدة، فثغرة كمسار حساس يفتحه دور منخفض لا تظهر إلا
// بفحص كل مسار يدويًا. هذا الملف يشتق المصفوفة من السجل
// والمصفوفة القائمين (لا مصدر صلاحية ثانٍ) ويبلّغ عن
// الشذوذ بقواعد صريحة، لمراجعة سند/المنسق ولاختبار انحدار:
// أي مسار جديد بصلاحية خاطئة يفشل الاختبار لا يصل المستخدم.
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Services.PlatformReliability
{
    /// <summary>سطر مصفوفة: مسار واحد والأدوار التي تفتحه فعلًا.</summary>
    public sealed record RouteRoleRow(
        string RouteKey,
        string TitleArabic,
        AppPermission Permission,
        AppPermission? AdditionalPermission,
        IReadOnlyList<UserRole> AllowedRoles);

    /// <summary>شذوذ صلاحية واحد في المصفوفة مع سببه العربي.</summary>
    public sealed record RouteRoleFinding(
        string RouteKey,
        string ProblemArabic);

    /// <summary>المصفوفة الكاملة ونتائج تدقيقها.</summary>
    public sealed record RouteRoleMatrixReport(
        IReadOnlyList<RouteRoleRow> Rows,
        IReadOnlyList<RouteRoleFinding> Findings)
    {
        public bool IsClean => Findings.Count == 0;
    }

    /// <summary>
    /// بناء مصفوفة مسار × دور من السجل المركزي وتدقيقها.
    /// القواعد هنا حراس انحدار لا سياسة جديدة: كلها مشتقة من
    /// قرارات الأدوار الموثقة في PermissionService نفسه.
    /// </summary>
    public static class RouteRoleMatrixAudit
    {
        /// <summary>
        /// صلاحيات لا تفتح مسارًا إلا للمسؤول والمدير: إعدادات
        /// ونسخ وشركاء وسجل تدقيق. (إدارة المستخدمين والاستعادة
        /// أضيق: للمسؤول وحده عبر AdminOnlyPermissions القائمة.)
        /// </summary>
        private static readonly HashSet<AppPermission>
            ManagerAndAbovePermissions = new()
            {
                AppPermission.ManageSettings,
                AppPermission.Backup,
                AppPermission.ManagePartners,
                AppPermission.ViewExportAudit,
                AppPermission.ManageEmployees
            };

        /// <summary>كل الأدوار بترتيبها المعلن في UserRole.</summary>
        public static IReadOnlyList<UserRole> AllRoles =>
            Enum.GetValues<UserRole>();

        /// <summary>مصفوفة السجل الحالي كما هي، بلا حكم عليها.</summary>
        public static IReadOnlyList<RouteRoleRow> BuildMatrix(
            IEnumerable<ShellRoute>? routes = null) =>
            (routes ?? ShellRouteRegistry.All)
            .Where(r => r != null)
            .Select(route => new RouteRoleRow(
                route.Key,
                route.Title,
                route.Permission,
                route.AdditionalPermission,
                AllRoles
                    .Where(role =>
                        ShellRouteRegistry.CanAccess(role, route))
                    .ToList()))
            .ToList();

        /// <summary>
        /// تدقيق مصفوفة مسارات: مفاتيح مكررة، مسار لا يفتحه
        /// أحد أو لا يفتحه المسؤول، ومسار حساس يفتحه دور أدنى
        /// مما تقرره مصفوفة الأدوار الموثقة.
        /// </summary>
        public static RouteRoleMatrixReport Audit(
            IEnumerable<ShellRoute>? routes = null)
        {
            var routeList = (routes ?? ShellRouteRegistry.All)
                .Where(r => r != null).ToList();
            IReadOnlyList<RouteRoleRow> rows =
                BuildMatrix(routeList);
            var findings = new List<RouteRoleFinding>();

            foreach (var duplicate in routeList
                         .GroupBy(r => r.Key, StringComparer.Ordinal)
                         .Where(g => g.Count() > 1))
                findings.Add(new RouteRoleFinding(
                    duplicate.Key,
                    "مفتاح مسار مكرر في السجل المركزي؛ " +
                    "الفتح والبحث سيختاران أولهما بصمت."));

            foreach (RouteRoleRow row in rows)
            {
                if (row.AllowedRoles.Count == 0)
                    findings.Add(new RouteRoleFinding(
                        row.RouteKey,
                        "مسار لا يفتحه أي دور؛ وجهة ميتة في " +
                        "الشريط والقوائم."));
                if (!row.AllowedRoles.Contains(UserRole.Admin))
                    findings.Add(new RouteRoleFinding(
                        row.RouteKey,
                        "المسؤول لا يفتح هذا المسار؛ المسؤول " +
                        "يملك كل الصلاحيات في المصفوفة القائمة."));

                foreach (AppPermission permission in
                         PermissionsOf(row))
                {
                    if (PermissionService
                            .IsAdminOnlyPermission(permission))
                    {
                        foreach (UserRole role in row.AllowedRoles
                                     .Where(r => r != UserRole.Admin))
                            findings.Add(new RouteRoleFinding(
                                row.RouteKey,
                                $"صلاحية «{PermissionService.PermissionDisplayName(permission)}» " +
                                "للمسؤول وحده، لكن دور " +
                                $"{PermissionService.RoleDisplayName(role)} " +
                                "يفتح المسار."));
                    }
                    else if (ManagerAndAbovePermissions
                                 .Contains(permission))
                    {
                        foreach (UserRole role in row.AllowedRoles
                                     .Where(r => r is not
                                         (UserRole.Admin
                                          or UserRole.Manager)))
                            findings.Add(new RouteRoleFinding(
                                row.RouteKey,
                                $"صلاحية «{PermissionService.PermissionDisplayName(permission)}» " +
                                "للمسؤول والمدير فقط، لكن دور " +
                                $"{PermissionService.RoleDisplayName(role)} " +
                                "يفتح المسار."));
                    }
                    else if (permission
                             == AppPermission.ViewFinancialRecords)
                    {
                        foreach (UserRole role in row.AllowedRoles
                                     .Where(r => r is
                                         UserRole.Employee
                                         or UserRole.Viewer))
                            findings.Add(new RouteRoleFinding(
                                row.RouteKey,
                                "سجلات مالية تشغيلية يفتحها دور " +
                                $"{PermissionService.RoleDisplayName(role)} " +
                                "خلافًا لمصفوفة الأدوار الموثقة."));
                    }
                }
            }

            return new RouteRoleMatrixReport(rows, findings);
        }

        private static IEnumerable<AppPermission> PermissionsOf(
            RouteRoleRow row)
        {
            yield return row.Permission;
            if (row.AdditionalPermission.HasValue)
                yield return row.AdditionalPermission.Value;
        }
    }
}

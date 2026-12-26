using System;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات توصيف لموجة توحيد البحث/الفلترة وصلاحيات الأزرار
    /// (ci/layers-dedup): الخوارزمية القديمة منسوخة هنا كمرجع مستقل
    /// (oracle) كما كانت حرفيًا في الكتالوجات الثلاثة قبل التوحيد،
    /// وأي انحراف في النتائج بعد نقلها لخدمة مشتركة يُسقط الاختبار.
    /// </summary>
    public class CatalogSearchDedupTests
    {
        // ---------- المرجع: الخوارزمية قبل التوحيد حرفيًا ----------

        private static bool OldMatches(string haystack, string? query)
        {
            string normalized = ArabicTextNormalizer.Normalize(
                query,
                ArabicNormalizeOptions.Search
                | ArabicNormalizeOptions.StripDefiniteArticle);
            if (normalized.Length == 0) return true;
            string[] terms = normalized.Split(
                ' ', StringSplitOptions.RemoveEmptyEntries);
            string normalizedHaystack = ArabicTextNormalizer.Normalize(
                haystack,
                ArabicNormalizeOptions.Search
                | ArabicNormalizeOptions.StripDefiniteArticle);
            return terms.All(term => normalizedHaystack.Contains(
                term, StringComparison.Ordinal));
        }

        public static TheoryData<string?> Queries => new()
        {
            null, "", "   ", "عملاء", "العملاء", "عَمَلاء", "قطعة",
            "قطعه ٢٩٧", "باك اب", "استرجاع نسخة", "DWG", "dwg",
            "كشف حساب", "غيرموجودأبدًا", "ال", "إعدادات القوالب",
            "موردين سداد", "تنبيهات اليوم",
        };

        [Theory]
        [MemberData(nameof(Queries))]
        public void HelpSearch_MatchesPreDedupAlgorithm(string? query)
        {
            foreach (UserRole? role in new UserRole?[]
                     { null, UserRole.Admin, UserRole.Manager,
                       UserRole.Employee, UserRole.Viewer })
            {
                var expected = HelpCatalog.All
                    .Where(t => OldMatches(
                        $"{t.Title} {t.Summary} {t.Steps} {t.Keywords}",
                        query))
                    .Where(t => HomeNavigationCatalog.CanAccess(
                        role, t.ScreenKey))
                    .Select(t => t.ScreenKey)
                    .OrderBy(k => k, StringComparer.Ordinal);
                var actual = HelpCatalog.Search(role, query)
                    .Select(t => t.ScreenKey)
                    .OrderBy(k => k, StringComparer.Ordinal);
                Assert.Equal(expected, actual);
            }
        }

        [Theory]
        [MemberData(nameof(Queries))]
        public void HomeSearch_MatchesPreDedupAlgorithm(string? query)
        {
            foreach (UserRole? role in new UserRole?[]
                     { null, UserRole.Admin, UserRole.Manager,
                       UserRole.Employee, UserRole.Viewer })
            foreach (bool showAdvanced in new[] { false, true })
            {
                string normalized = ArabicTextNormalizer.Normalize(
                    query,
                    ArabicNormalizeOptions.Search
                    | ArabicNormalizeOptions.StripDefiniteArticle);
                var expected = HomeNavigationCatalog.All
                    .Where(d => normalized.Length > 0
                        ? OldMatches(
                            $"{d.Title} {d.Group} {d.Keywords}", query)
                        : showAdvanced || !d.Advanced)
                    .Where(d => PermissionService.Can(role, d.Permission))
                    .Select(d => d.Key)
                    .OrderBy(k => k, StringComparer.Ordinal);
                var actual = HomeNavigationCatalog
                    .Search(role, query, showAdvanced)
                    .Select(d => d.Key)
                    .OrderBy(k => k, StringComparer.Ordinal);
                Assert.Equal(expected, actual);
            }
        }

        [Theory]
        [MemberData(nameof(Queries))]
        public void ShellRouteSearch_MatchesPreDedupAlgorithm(string? query)
        {
            foreach (UserRole? role in new UserRole?[]
                     { null, UserRole.Admin, UserRole.Manager,
                       UserRole.Employee, UserRole.Viewer })
            {
                var expected = ShellRouteRegistry.All
                    .Where(r => r.Kind is ShellRouteKind.Hosted
                        or ShellRouteKind.LegacyWindow)
                    .Where(r => OldMatches(
                        $"{r.Title} " +
                        $"{ShellRouteRegistry.FindGroup(r.GroupKey)?.Title} " +
                        $"{r.Keywords}",
                        query))
                    .Where(r => ShellRouteRegistry.CanAccess(role, r))
                    .Select(r => r.Key)
                    .OrderBy(k => k, StringComparer.Ordinal);
                var actual = ShellRouteRegistry.Search(role, query)
                    .Select(r => r.Key)
                    .OrderBy(k => k, StringComparer.Ordinal);
                Assert.Equal(expected, actual);
            }
        }

        // ---------- الخدمة المشتركة نفسها ----------

        [Fact]
        public void SearchFilterLogic_TermsAndMatching()
        {
            Assert.Empty(SearchFilterLogic.TermsOf(null));
            Assert.Empty(SearchFilterLogic.TermsOf("   "));
            Assert.Equal(
                new[] { "عملاء" },
                SearchFilterLogic.TermsOf("العملاء"));
            Assert.True(SearchFilterLogic.MatchesAllTerms(
                "إدارة العملاء والعقود",
                SearchFilterLogic.TermsOf("عملاء عقود")));
            Assert.False(SearchFilterLogic.MatchesAllTerms(
                "إدارة العملاء",
                SearchFilterLogic.TermsOf("عملاء موردين")));
            // بلا كلمات بحث: يطابق كل شيء (سلوك ما قبل التوحيد)
            Assert.True(SearchFilterLogic.MatchesAllTerms(
                "أي نص", SearchFilterLogic.TermsOf("")));
        }

        // ---------- صلاحية إدارة الإعدادات ----------

        [Fact]
        public void CanManageSettings_MatchesPermissionMatrix()
        {
            foreach (UserRole? role in new UserRole?[]
                     { null, UserRole.Admin, UserRole.Manager,
                       UserRole.Employee, UserRole.Viewer })
            {
                Assert.Equal(
                    PermissionService.Can(
                        role, AppPermission.ManageSettings),
                    PermissionService.CanManageSettings(role));
            }
            // الدلالة القائمة: Admin/Manager فقط
            Assert.True(PermissionService.CanManageSettings(
                UserRole.Admin));
            Assert.True(PermissionService.CanManageSettings(
                UserRole.Manager));
            Assert.False(PermissionService.CanManageSettings(
                UserRole.Employee));
            Assert.False(PermissionService.CanManageSettings(
                UserRole.Viewer));
            Assert.False(PermissionService.CanManageSettings(null));
        }
    }
}

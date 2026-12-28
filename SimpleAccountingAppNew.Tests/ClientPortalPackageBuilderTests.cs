using System;
using System.Linq;
using System.Reflection;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات مُنشئ صفحة بوابة العميل النقي: أقسام كاملة عند
    /// وجود البيانات، غياب الأقسام عند فراغها، ترميز HTML لكل
    /// نص، وعدم وجود أي حقل داخلي في أنواع البيانات أصلًا.
    /// </summary>
    public class ClientPortalPackageBuilderTests
    {
        private static ClientPortalPackageData FullData() => new()
        {
            OfficeName = "مكتب تريبل إيه للاستشارات الهندسية",
            ClientName = "عميل تجريبي",
            Balance = 12345.5m,
            BalanceCaption = "رصيد لصالحك",
            IssuedAt = new DateTime(2026, 12, 26),
            LinkExpiresAt = new DateTime(2027, 1, 2),
            Contracts = new[]
            {
                new ClientPortalContract
                {
                    Title = "عقد إشراف على التنفيذ",
                    Reference = "SUP-2026-001",
                    Status = "جارٍ",
                    TotalAmount = 100000m,
                    PaidAmount = 40000m,
                    RemainingAmount = 60000m,
                    Stages = new[]
                    {
                        new ClientPortalStage
                        {
                            Name = "الأساسات",
                            Status = "مكتملة",
                            ProgressPercent = 100m
                        },
                        new ClientPortalStage
                        {
                            Name = "الأعمدة",
                            Status = "جارية",
                            ProgressPercent = 62.5m
                        }
                    }
                }
            },
            RecentPayments = new[]
            {
                new ClientPortalPayment
                {
                    Date = new DateTime(2026, 12, 1),
                    Description = "دفعة أولى",
                    Method = "تحويل بنكي",
                    Amount = 20000m
                },
                new ClientPortalPayment
                {
                    Date = new DateTime(2026, 12, 20),
                    Description = "دفعة ثانية",
                    Method = "نقدًا",
                    Amount = 20000m
                }
            }
        };

        [Fact]
        public void BuildHtml_FullData_RendersAllSectionsRtl()
        {
            string html = ClientPortalPackageBuilder.BuildHtml(FullData());

            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.Contains("<html lang=\"ar\" dir=\"rtl\">", html);
            Assert.Contains("noindex", html);
            Assert.Contains("مكتب تريبل إيه للاستشارات الهندسية", html);
            Assert.Contains("عميل تجريبي", html);
            Assert.Contains("الرصيد الحالي", html);
            Assert.Contains("12,345.50 ج.م", html);
            Assert.Contains("رصيد لصالحك", html);
            Assert.Contains("العقود والمراحل", html);
            Assert.Contains("عقد إشراف على التنفيذ", html);
            Assert.Contains("SUP-2026-001", html);
            Assert.Contains("100,000.00 ج.م", html);
            Assert.Contains("الأساسات", html);
            Assert.Contains("62.5%", html);
            Assert.Contains("width:62.5%", html);
            Assert.Contains("آخر الدفعات", html);
            Assert.Contains("ينتهي هذا الرابط في 2027-01-02", html);
        }

        [Fact]
        public void BuildHtml_PaymentsSortedNewestFirst()
        {
            string html = ClientPortalPackageBuilder.BuildHtml(FullData());

            Assert.True(html.IndexOf("دفعة ثانية", StringComparison.Ordinal)
                < html.IndexOf("دفعة أولى", StringComparison.Ordinal));
        }

        [Fact]
        public void BuildHtml_EveryTextIsHtmlEncoded()
        {
            const string attack = "<script>alert(\"x\")</script><img src=x onerror=alert(1)>";
            var data = new ClientPortalPackageData
            {
                OfficeName = attack,
                ClientName = "عميل & <b>شريك</b>",
                Balance = -1000m,
                BalanceCaption = attack,
                CurrencyLabel = "<ج.م>",
                Contracts = new[]
                {
                    new ClientPortalContract
                    {
                        Title = attack,
                        Reference = "\"><svg onload=alert(1)>",
                        Status = attack,
                        Stages = new[]
                        {
                            new ClientPortalStage
                            {
                                Name = attack,
                                Status = attack,
                                ProgressPercent = 10m
                            }
                        }
                    }
                },
                RecentPayments = new[]
                {
                    new ClientPortalPayment
                    {
                        Date = new DateTime(2026, 12, 20),
                        Description = attack,
                        Method = attack,
                        Amount = 500m
                    }
                }
            };

            string html = ClientPortalPackageBuilder.BuildHtml(data);

            Assert.DoesNotContain("<script>", html);
            Assert.DoesNotContain("<img", html);
            Assert.DoesNotContain("<svg", html);
            Assert.DoesNotContain("<b>شريك</b>", html);
            Assert.Contains("&lt;script&gt;", html);
            Assert.Contains("&amp;", html);
            Assert.Contains("-1,000.00 &lt;ج.م&gt;", html);
        }

        [Fact]
        public void BuildHtml_NoExternalResourcesOrScripts()
        {
            string html = ClientPortalPackageBuilder.BuildHtml(FullData());

            Assert.DoesNotContain("<script", html);
            Assert.DoesNotContain("<link", html);
            Assert.DoesNotContain("http://", html);
            Assert.DoesNotContain("https://", html);
            Assert.DoesNotContain("src=", html);
        }

        [Fact]
        public void BuildHtml_EmptyData_OmitsEmptySections()
        {
            string html = ClientPortalPackageBuilder.BuildHtml(
                new ClientPortalPackageData());

            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.Contains("بوابة العميل", html);
            Assert.DoesNotContain("الرصيد الحالي", html);
            Assert.DoesNotContain("العقود والمراحل", html);
            Assert.DoesNotContain("آخر الدفعات", html);
            Assert.DoesNotContain("ينتهي هذا الرابط", html);
            Assert.DoesNotContain("آخر تحديث", html);
        }

        [Fact]
        public void BuildHtml_NullCollectionsTreatedAsEmpty()
        {
            var data = new ClientPortalPackageData
            {
                ClientName = "عميل تجريبي",
                Contracts = null!,
                RecentPayments = null!
            };

            string html = ClientPortalPackageBuilder.BuildHtml(data);

            Assert.Contains("عميل تجريبي", html);
            Assert.DoesNotContain("العقود والمراحل", html);
            Assert.DoesNotContain("آخر الدفعات", html);
        }

        [Fact]
        public void BuildHtml_ContractWithoutAmountsOrStages_ShowsTitleOnly()
        {
            var data = new ClientPortalPackageData
            {
                Contracts = new[]
                {
                    new ClientPortalContract { Title = "عقد ترخيص", Stages = null! }
                }
            };

            string html = ClientPortalPackageBuilder.BuildHtml(data);

            Assert.Contains("عقد ترخيص", html);
            Assert.DoesNotContain("قيمة العقد", html);
            Assert.DoesNotContain("المتبقي", html);
            Assert.DoesNotContain("class=\"stages\"", html);
        }

        [Fact]
        public void BuildHtml_ProgressPercentClampedToZeroAndHundred()
        {
            var data = new ClientPortalPackageData
            {
                Contracts = new[]
                {
                    new ClientPortalContract
                    {
                        Title = "عقد",
                        Stages = new[]
                        {
                            new ClientPortalStage
                                { Name = "زائدة", ProgressPercent = 140m },
                            new ClientPortalStage
                                { Name = "سالبة", ProgressPercent = -5m },
                            new ClientPortalStage { Name = "بلا نسبة" }
                        }
                    }
                }
            };

            string html = ClientPortalPackageBuilder.BuildHtml(data);

            Assert.Contains("width:100%", html);
            Assert.Contains("width:0%", html);
            Assert.DoesNotContain("140%", html);
            Assert.DoesNotContain("-5%", html);
            Assert.Contains("بلا نسبة", html);
        }

        [Fact]
        public void BuildHtml_NullDataThrows()
            => Assert.Throws<ArgumentNullException>(
                () => ClientPortalPackageBuilder.BuildHtml(null!));

        [Fact]
        public void DataTypes_CarryNoInternalFieldsByConstruction()
        {
            // بوابة العميل قائمة بيضاء: لا هاتف ولا ملاحظات داخلية
            // ولا أسرار في الأنواع نفسها، فلا سبيل لتسربها بالخطأ.
            string[] forbidden =
                { "Phone", "Note", "Internal", "Secret", "Password", "Cost" };
            Type[] types =
            {
                typeof(ClientPortalPackageData),
                typeof(ClientPortalContract),
                typeof(ClientPortalStage),
                typeof(ClientPortalPayment)
            };

            var offenders = types
                .SelectMany(t => t.GetProperties(
                    BindingFlags.Public | BindingFlags.Instance))
                .Where(p => forbidden.Any(f => p.Name.Contains(
                    f, StringComparison.OrdinalIgnoreCase)))
                .Select(p => p.DeclaringType!.Name + "." + p.Name)
                .ToList();

            Assert.Empty(offenders);
        }
    }
}

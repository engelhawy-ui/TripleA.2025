using System.Globalization;

namespace SimpleAccountingAppNew.Services.Plan4.Reports
{
    /// <summary>
    /// خطة 4 — مهمة 37: كتالوج مقاييس لوحة الصباح/اليوم فوق
    /// MorningBoardSnapshot القائمة. لا حساب موازٍ: كل قيمة
    /// منقولة حرفيًا من اللقطة التي تحسبها
    /// MorningBoardService بتعريفاتها الموثقة، والتعريف هنا
    /// يوثّق الصيغة والمصدر لكل رقم حتى تقرأه الأسطح كلها
    /// من مكان واحد. الاستثناء الوحيد «النقد المتاح» وهو
    /// كاش+بنك+محفظة — نفس رقم بطاقة «الخزينة والبنوك» في
    /// الرئيسية اليوم (HomeDashboardBuilder) — و«حصة العهد»
    /// نسبة مشتقة معلنة الصيغة.
    /// </summary>
    public static class MorningMetricCatalog
    {
        public const string TreasuryTotal = "treasury.total";
        public const string TreasuryAvailable = "treasury.available";
        public const string TreasuryCustody = "treasury.custody";
        public const string TreasuryCustodyShare = "treasury.custody-share";
        public const string ClientsReceivables = "clients.receivables";
        public const string SuppliersDue = "suppliers.due";
        public const string CustodyOpenCount = "custody.open-count";
        public const string LicensesStalled = "licenses.stalled";
        public const string ContractsExpiring = "contracts.expiring";
        public const string DocumentsExpiring = "documents.expiring";

        public static IReadOnlyList<MetricDefinition> Definitions { get; } =
            new List<MetricDefinition>
            {
                new(TreasuryTotal, "رصيد الخزينة الرسمي", MetricKind.Money,
                    "ج.م", "كاش + بنك + محفظة + عهد لدى الأفراد",
                    "TreasuryBalanceService.GetBreakdown عبر MorningBoardService",
                    HomeRouteKeys.Treasury, order: 10, higherIsBetter: true),
                new(TreasuryAvailable, "الخزينة والبنوك (متاح الآن)",
                    MetricKind.Money, "ج.م",
                    "كاش + بنك + محفظة (العهد خارج الرقم)",
                    "MorningBoardSnapshot.Treasury — نفس بطاقة الرئيسية",
                    HomeRouteKeys.Treasury, order: 11, higherIsBetter: true),
                new(TreasuryCustody, "عهد لدى الأفراد", MetricKind.Money,
                    "ج.م", "مكوّن من الرصيد الرسمي لا مبلغ فوقه",
                    "MorningBoardSnapshot.Treasury.Custody",
                    HomeRouteKeys.Treasury, order: 12),
                new(TreasuryCustodyShare, "حصة العهد من الخزينة",
                    MetricKind.Percent, "%",
                    "العهد ÷ الرصيد الرسمي (بلا أساس إن كان الرصيد صفرًا)",
                    "مشتقة معلنة من treasury.custody وtreasury.total",
                    HomeRouteKeys.Treasury, order: 13),
                new(ClientsReceivables, "مستحقات العملاء", MetricKind.Money,
                    "ج.م",
                    "مجموع أرصدة العملاء السالبة بتعريف ملخص الأرصدة " +
                    "(تشمل مرآة أتعاب الإشراف، لا تُضاف ثانية)",
                    "MorningBoardSnapshot.ClientReceivablesTotal",
                    HomeRouteKeys.ClientsSummary, order: 20,
                    higherIsBetter: false),
                new(SuppliersDue, "مستحق الموردين", MetricKind.Money, "ج.م",
                    "مجموع أرصدة الموردين الموجبة كلٌّ على حدة بلا مقاصة",
                    "MorningBoardSnapshot.SupplierDueTotal",
                    HomeRouteKeys.Suppliers, order: 21,
                    higherIsBetter: false),
                new(CustodyOpenCount, "عهد غير مصفاة", MetricKind.Count,
                    "عهدة", "عدد صفوف أعمار العهد المفتوحة (مصدر العدّ والتصدير واحد)",
                    "MorningBoardSnapshot.OpenCustodyCount",
                    HomeRouteKeys.Treasury, order: 22,
                    higherIsBetter: false),
                new(LicensesStalled, "تراخيص متوقفة", MetricKind.Count,
                    "ترخيص",
                    "تنبيهات SmartAlertsService الحية بحدودها (واقف/متأخر/استيفاء)",
                    "MorningBoardSnapshot.StalledLicensesCount",
                    HomeRouteKeys.LicensesWorkflow, order: 30,
                    higherIsBetter: false),
                new(ContractsExpiring, "عقود تنتهي أو انتهت حديثًا",
                    MetricKind.Count, "عقد",
                    "تنبيهات العقود الحية داخل نافذتها المعلنة",
                    "MorningBoardSnapshot.ExpiringContractsCount",
                    HomeRouteKeys.Contracts, order: 31,
                    higherIsBetter: false),
                new(DocumentsExpiring, "مستندات قربت تنتهي أو منتهية",
                    MetricKind.Count, "مستند",
                    "تنبيهات المستندات الحية بحدودها",
                    "MorningBoardSnapshot.ExpiringDocumentsCount",
                    HomeRouteKeys.DocumentExpiries, order: 32,
                    higherIsBetter: false)
            };

        public static MetricRegistry CreateRegistry() =>
            new MetricRegistry().RegisterRange(Definitions);

        /// <summary>مزوّد يقرأ لقطة لوحة قائمة — لا يعيد أي حساب.</summary>
        public static IMetricProvider CreateProvider(
            MorningBoardSnapshot board) =>
            new MorningBoardMetricProvider(board);

        private sealed class MorningBoardMetricProvider : IMetricProvider
        {
            private readonly MorningBoardSnapshot _board;

            public MorningBoardMetricProvider(MorningBoardSnapshot board)
            {
                _board = board
                    ?? throw new ArgumentNullException(nameof(board));
            }

            public IReadOnlyCollection<string> Keys { get; } = new[]
            {
                TreasuryTotal, TreasuryAvailable, TreasuryCustody,
                TreasuryCustodyShare, ClientsReceivables, SuppliersDue,
                CustodyOpenCount, LicensesStalled, ContractsExpiring,
                DocumentsExpiring
            };

            public MetricValue Compute(string key, MetricContext context)
            {
                var t = _board.Treasury;
                switch (key)
                {
                    case TreasuryTotal:
                        return MetricValue.Ready(key, t.Total,
                            "كاش + بنك + محفظة + عهد");
                    case TreasuryAvailable:
                        return MetricValue.Ready(key,
                            t.Cash + t.Bank + t.Wallet,
                            t.Custody != 0m
                                ? "متاح الآن — عهد لدى الأفراد " +
                                  Money(t.Custody) + " خارج الرقم"
                                : "متاح الآن (كاش + بنك + محفظة)");
                    case TreasuryCustody:
                        return MetricValue.Ready(key, t.Custody,
                            "داخلة في الرصيد الرسمي لا فوقه");
                    case TreasuryCustodyShare:
                        if (t.Total == 0m)
                            return MetricValue.NoData(key,
                                "الرصيد الرسمي صفر فلا أساس للنسبة.");
                        return MetricValue.Ready(key, t.Custody / t.Total,
                            "من الرصيد الرسمي");
                    case ClientsReceivables:
                        return MetricValue.Ready(key,
                            _board.ClientReceivablesTotal,
                            _board.ClientReceivablesCount > 0
                                ? $"على {_board.ClientReceivablesCount} عميل"
                                : "لا مستحقات على العملاء حاليًا");
                    case SuppliersDue:
                        return MetricValue.Ready(key, _board.SupplierDueTotal,
                            _board.SupplierDueCount > 0
                                ? $"لـ{_board.SupplierDueCount} مورد"
                                : "لا مستحق موردين حاليًا");
                    case CustodyOpenCount:
                        return MetricValue.Ready(key, _board.OpenCustodyCount,
                            _board.CustodyCountText);
                    case LicensesStalled:
                        return MetricValue.Ready(key,
                            _board.StalledLicensesCount,
                            _board.UrgentStalledLicensesCount > 0
                                ? $"منها {_board.UrgentStalledLicensesCount} عاجلة"
                                : "لا تراخيص متوقفة عاجلة");
                    case ContractsExpiring:
                        return MetricValue.Ready(key,
                            _board.ExpiringContractsCount,
                            $"منتهية {_board.ExpiredContractsCount}، " +
                            $"قاربة {_board.UpcomingContractsCount}");
                    case DocumentsExpiring:
                        return MetricValue.Ready(key,
                            _board.ExpiringDocumentsCount,
                            $"منتهية {_board.ExpiredDocumentsCount}");
                    default:
                        return MetricValue.Error(key,
                            "مفتاح غير معروف لمزوّد لوحة الصباح.");
                }
            }

            private static string Money(decimal value) =>
                value.ToString("N0", CultureInfo.InvariantCulture) + " ج.م";
        }
    }
}

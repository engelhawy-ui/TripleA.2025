namespace SimpleAccountingAppNew
{
    /// <summary>
    /// مفاتيح مسارات W3 كما ثبتت في سجل W1 القانوني
    /// (ShellRoutes في Services/Navigation): ثوابت مطابقة حرفيًا
    /// للتوثيق والاختبار فقط، بلا سجل أو تنقّل موازٍ — المصدر
    /// الوحيد بعد الدمج هو سجل W1. الصلاحيات هي صلاحيات
    /// الوجهات القائمة نفسها: إدارة العملاء/العقود
    /// ViewFinancialRecords، ملخص الأرصدة ViewReports،
    /// النماذج/المهندسون/تكاليف التراخيص/الخامات
    /// ManageSettings، وAutoCAD بـCreate. مجموعة «العملاء»
    /// واحدة في السايدبار — لا باب عميل مكرر.
    /// </summary>
    public static class ClientsContractsRoutes
    {
        public const string Clients = "clients";
        public const string ClientBalances = "client-balances";
        public const string Contracts = "contracts";
        public const string ManageClientModels = "manage-client-models";
        public const string ManageEngineers = "manage-engineers";
        public const string ManageLicenseCosts = "manage-license-costs";
        public const string MaterialPrices = "material-prices";
        public const string AutoCadImport = "autocad-import";
    }
}

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// مفاتيح مسارات W3 المقترحة لسجل مسارات Shell المركزي (W1):
    /// ثوابت فقط، بلا تنقّل موازٍ. الـShell وحده يربط المفتاح
    /// بالمصنع والصلاحية والعنوان؛ الصلاحيات هي صلاحيات الوجهات
    /// القائمة نفسها (انظر docs/SHELL-W3-CLIENTS-CONTRACTS.md):
    /// إدارة العملاء/العقود ViewFinancialRecords، الملخص
    /// ViewReports، النماذج/المهندسون/تكاليف التراخيص/الخامات
    /// ManageSettings، وAutoCAD بـCreate. مجموعة «العملاء» واحدة
    /// في السايدبار (إدارة/ملخص/عقود تحتها) — لا باب عميل مكرر.
    /// </summary>
    public static class ClientsContractsRoutes
    {
        public const string Clients = "clients";
        public const string ClientsSummary = "clients.summary";
        public const string ProfessionalContracts = "contracts.professional";
        public const string ClientModels = "settings.client-models";
        public const string Engineers = "settings.engineers";
        public const string LicenseCosts = "settings.license-costs";
        public const string MaterialPrices = "materials.prices";
        public const string AutoCadImport = "autocad.import";
    }
}

using System;
using System.Collections.Generic;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Wrapper كلاسيكي رفيع حول AccountsContent: يحافظ على نقطة الدخول
    /// الحالية (AccountsForm) حتى يربط W1 مسارات Shell بالمحتوى مباشرة.
    /// </summary>
    public partial class AccountsForm : Window, ICompanyInfoContainer
    {
        public AccountsContent PageContent { get; }

        public AccountsForm(int? preselectedClientId = null)
        {
            InitializeComponent();
            PageContent = new AccountsContent(preselectedClientId);
            Content = PageContent;
        }

        public void RefreshCompanyInfo() => PageContent.RefreshCompanyInfo();

        // تمريرات رفيعة لأعضاء انتقلت إلى المحتوى، حتى تبقى
        // مراجع الاختبارات/المستدعين القائمة على الاسم الكلاسيكي
        internal const string ChooseClientPrompt =
            AccountsContent.ChooseClientPrompt;

        internal static AppDbContext CreatePageContext(
            Func<AppDbContext>? contextFactory = null) =>
            AccountsContent.CreatePageContext(contextFactory);

        internal static List<Client> LoadClientsForSearch(
            AppDbContext context) =>
            AccountsContent.LoadClientsForSearch(context);

        internal static List<Transaction> LoadClientTransactions(
            AppDbContext context, int clientId) =>
            AccountsContent.LoadClientTransactions(context, clientId);

        internal static Client? InitialClientSelection(
            IReadOnlyList<Client> clients, int? preselectedClientId) =>
            AccountsContent.InitialClientSelection(
                clients, preselectedClientId);

        internal static string CityDisplay(string? city) =>
            AccountsContent.CityDisplay(city);

        internal static Client? ResolveClientSelection(
            IReadOnlyList<Client> clients, Client? selected, string? text) =>
            AccountsContent.ResolveClientSelection(clients, selected, text);
    }
}

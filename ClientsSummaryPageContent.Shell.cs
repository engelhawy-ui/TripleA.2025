// ClientsSummaryPageContent.Shell.cs — وجه استضافة ملخص
// أرصدة العملاء في الـShell (W3-wire): عقد دورة الحياة
// الرسمي IShellPageLifecycle، تحميل async بدل منشئ متزامن،
// وتنفيذ clientId من الرابط العميق بتحديد صف العميل فعلًا
// بعد وصول بياناته. لا حارس تغييرات هنا: الشاشة قراءة/
// تصدير/طباعة، فلا IShellDirtySource زورًا.
//
// الاستعلام الأولي/التحديث بسياق جديد خاص به (لا السياق
// المشترك): السياق المشترك يبقى للقطة التصدير/الطباعة
// المتزامنة القائمة، وتشغيل استعلام async عليه بالتزامن
// معها غير آمن. التعريفات والأرقام نفس QueryAllSummaries.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    public partial class ClientsSummaryPageContent : IShellPageLifecycle
    {
        private bool _shellDisposed;
        private bool _dataLoaded;
        private bool _hostLeavingDone;
        private Task? _loadTask;
        private CancellationTokenSource? _loadCts;
        private int? _pendingClientId;
        private bool _refreshPending;

        /// <summary>هل بيانات الملخص محمّلة فعلًا؟</summary>
        public bool IsShellDataLoaded => _dataLoaded;

        /// <summary>العميل المحدد صفه حاليًا إن وُجد.</summary>
        public int? SelectedClientId =>
            (ClientsDataGrid.SelectedItem as ClientSummary)?.ClientId;

        public void OnShellInitialize(NavigationParameters parameters)
        {
            ApplyShellParameters(parameters);
            if (IsLoaded)
                _ = EnsureDataLoadedAsync(forceReload: false);
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            ApplyShellParameters(parameters);
            // تصدير/طباعة جارٍ يبني لقطته بنفسه؛ التحديث ينتظر
            // العودة التالية بدل سباق على الجدول أثناء اللقطة
            if (_exportOrPrintInProgress)
            {
                _refreshPending = true;
                return;
            }
            if (IsLoaded)
                _ = EnsureDataLoadedAsync(forceReload: true);
            else
                _refreshPending = true;
        }

        public void OnShellDispose()
        {
            if (_shellDisposed)
                return;
            _shellDisposed = true;
            _pendingClientId = null;
            CancelLoad();
            Loaded -= SummaryContent_Loaded;
            Unloaded -= SummaryContent_Unloaded;
            OnHostLeaving();
        }

        private void ApplyShellParameters(NavigationParameters parameters)
        {
            int? clientId = parameters.GetInt(ShellParameterKeys.ClientId);
            if (clientId.HasValue)
                _pendingClientId = clientId;
        }

        private void SummaryContent_Loaded(object sender, RoutedEventArgs e)
        {
            if (_shellDisposed)
                return;
            bool forceReload = _refreshPending;
            _refreshPending = false;
            _ = EnsureDataLoadedAsync(forceReload);
        }

        private void SummaryContent_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_loadTask is { IsCompleted: false })
            {
                CancelLoad();
                _refreshPending = _dataLoaded;
            }
        }

        internal Task EnsureDataLoadedAsync(bool forceReload)
        {
            if (_shellDisposed)
                return Task.CompletedTask;
            if (_loadTask is { IsCompleted: false })
                return _loadTask;
            if (_dataLoaded && !forceReload)
            {
                ApplyPendingSelection();
                return Task.CompletedTask;
            }
            _loadTask = LoadDataAsync();
            return _loadTask;
        }

        private async Task LoadDataAsync()
        {
            CancelLoad();
            var cts = new CancellationTokenSource();
            _loadCts = cts;
            CancellationToken token = cts.Token;
            int? previouslySelectedId = SelectedClientId;
            try
            {
                List<ClientSummary> summaries;
                using (var context = new AppDbContext())
                {
                    summaries = await QueryAllSummariesAsync(context, token);
                }
                token.ThrowIfCancellationRequested();
                if (_shellDisposed)
                    return;
                ReplaceSummaries(summaries);
                _dataLoaded = true;
                if (!_pendingClientId.HasValue
                    && previouslySelectedId.HasValue)
                    SelectClientRow(previouslySelectedId.Value);
                ApplyPendingSelection();
            }
            catch (OperationCanceledException)
            {
                // مغادرة مقصودة — لا رسالة
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && !_shellDisposed)
                    MessageBox.Show(
                        $"حدث خطأ أثناء تحميل البيانات: {ex.Message}",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (ReferenceEquals(_loadCts, cts))
                    _loadCts = null;
            }
        }

        // نفس تعريفات QueryAllSummaries القائمة حرفيًا، بصيغة
        // async وبسياق يملكه هذا التحميل وحده
        private static async Task<List<ClientSummary>> QueryAllSummariesAsync(
            AppDbContext context, CancellationToken token)
        {
            var clients = await context.Clients.AsNoTracking()
                .OrderBy(c => c.OwnerName).ToListAsync(token);
            var incomeByClient = (await context.Transactions
                .Where(t => t.ClientId != null
                            && t.Type == TransactionType.Income)
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToListAsync(token))
                .ToDictionary(x => x.ClientId, x => x.Total);
            var expenseByClient = (await context.Transactions
                .Where(t => t.ClientId != null &&
                            (t.Type == TransactionType.Expense
                             || t.Type == TransactionType.CostOfPurchase
                             || t.Type == TransactionType.SupervisionFeeAccrual))
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToListAsync(token))
                .ToDictionary(x => x.ClientId, x => x.Total);

            var summaries = new List<ClientSummary>(clients.Count);
            foreach (var client in clients)
            {
                decimal totalIncome = incomeByClient.TryGetValue(
                    client.ID, out var inc) ? inc : 0m;
                decimal totalExpense = expenseByClient.TryGetValue(
                    client.ID, out var exp) ? exp : 0m;
                summaries.Add(new ClientSummary
                {
                    ClientId = client.ID,
                    OwnerName = client.OwnerName ?? string.Empty,
                    ClientCode = client.ClientCode ?? string.Empty,
                    PieceNumber = client.PieceNumber ?? string.Empty,
                    NeighborhoodNumber = client.NeighborhoodNumber ?? string.Empty,
                    DistrictNumber = client.DistrictNumber ?? string.Empty,
                    TotalIncome = totalIncome,
                    TotalExpense = totalExpense,
                    Balance = totalIncome - totalExpense
                });
            }
            return summaries;
        }

        private void ApplyPendingSelection()
        {
            if (!_dataLoaded || _shellDisposed
                || !_pendingClientId.HasValue)
                return;
            SelectClientRow(_pendingClientId.Value);
            _pendingClientId = null;
        }

        private void SelectClientRow(int clientId)
        {
            ClientSummary? row = _filteredSummaries.FirstOrDefault(
                r => r.ClientId == clientId);
            ClientsDataGrid.SelectedItem = row;
            if (row != null)
                ClientsDataGrid.ScrollIntoView(row);
        }

        // تحديث أُجّل أثناء تصدير/طباعة يُنفَّذ فور انتهائهما
        private void OnExportOrPrintFinished()
        {
            if (!_refreshPending || _shellDisposed || !IsLoaded)
                return;
            _refreshPending = false;
            _ = EnsureDataLoadedAsync(forceReload: true);
        }

        private void CancelLoad()
        {
            _loadCts?.Cancel();
            _loadCts = null;
        }
    }
}

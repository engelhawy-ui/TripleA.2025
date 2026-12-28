using System.Collections;
using System.Globalization;
using System.Reflection;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خريطة مرآة الخزينة في ConditionalSoftLinks يجب أن تطابق قيم
    /// TransactionType الفعلية المخزنة، لا ترتيبًا مفترضًا.
    /// </summary>
    public class TreasuryMirrorSoftLinkMapTests
    {
        private static Dictionary<string, string> TreasuryTargets()
        {
            var field = typeof(ThreeWayMergeService).GetField(
                "ConditionalSoftLinks", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(field);
            var map = (IDictionary)field!.GetValue(null)!;
            var entry = map["TreasuryTransactions.RelatedAccountId"];
            Assert.NotNull(entry);
            var targets = entry!.GetType().GetField("Item2")!.GetValue(entry);
            return (Dictionary<string, string>)targets!;
        }

        private static string Key(TransactionType type) =>
            ((int)type).ToString(CultureInfo.InvariantCulture);

        [Fact]
        public void TreasuryMirrorMap_MatchesTransactionTypeEnumValues()
        {
            var targets = TreasuryTargets();

            Assert.Equal("Transactions", targets[Key(TransactionType.Income)]);
            Assert.Equal("Transactions", targets[Key(TransactionType.Expense)]);
            Assert.Equal("Transactions", targets[Key(TransactionType.CustomerPayment)]);
            Assert.Equal("SupplierPayments", targets[Key(TransactionType.PaySupplier)]);
            Assert.Equal("OfficeExpenses", targets[Key(TransactionType.OfficeExpense)]);

            // القيم الرقمية الفعلية المثبتة ضد الإزاحة
            Assert.Equal(9, (int)TransactionType.PaySupplier);
            Assert.Equal(10, (int)TransactionType.CustomerPayment);
            Assert.Equal(12, (int)TransactionType.OfficeExpense);
            Assert.Equal(5, targets.Count);
        }
    }
}

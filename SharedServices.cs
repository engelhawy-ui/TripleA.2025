namespace SimpleAccountingAppNew
{
    public static class SharedServices
    {
        public static class TreasuryEvents
        {
            public static event System.Action? TransactionUpdated;
            public static void RaiseTransactionUpdated() => TransactionUpdated?.Invoke();
        }
    }
}
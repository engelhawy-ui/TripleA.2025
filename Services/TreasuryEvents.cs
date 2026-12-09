// File: Services/TreasuryEvents.cs
using System;

namespace SimpleAccountingAppNew.Services
{
    // A class that defines the event and the method to trigger it.
    public class TreasuryEvents
    {
        // Define an event named 'TransactionUpdated'.
        public event Action? TransactionUpdated;

        // A public method to 'ring the bell' (trigger the event).
        public void OnTransactionUpdated()
        {
            TransactionUpdated?.Invoke();
        }
    }

    // A static class to provide a shared instance.
    public static class SharedServices
    {
        public static TreasuryEvents TreasuryEvents { get; } = new TreasuryEvents();
    }
}

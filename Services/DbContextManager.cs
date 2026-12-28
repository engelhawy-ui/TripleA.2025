using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Plan4.Postgres;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// Manages database context lifecycle to prevent memory leaks and locked database issues
    /// </summary>
    public static class DbContextManager
    {
        private static AppDbContext? _currentContext;
        private static bool _isDisposed = false;
        private static bool _legacyContractsConverted = false;
        private static readonly object _lock = new object();

        // تحويل عقود النظام القديم مرة واحدة عند أول إنشاء سياق في العملية.
        // أي فشل لا يمنع تشغيل البرنامج — تُعاد المحاولة في التشغيل التالي.
        private static void EnsureLegacyContractsConverted()
        {
            lock (_lock)
            {
                if (_legacyContractsConverted)
                    return;
                _legacyContractsConverted = true;
            }

            try
            {
                using var context = new PostgresAppDbContext();
                DataMigration.ConvertLegacyContracts(context);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Legacy contract conversion skipped: " + ex.Message);
            }
        }

        /// <summary>
        /// Gets a new database context instance
        /// Use this for short-lived operations (queries, single save operations)
        /// Remember to dispose the context after use
        /// </summary>
        public static AppDbContext CreateContext()
        {
            EnsureLegacyContractsConverted();
            return new PostgresAppDbContext();
        }

        /// <summary>
        /// Gets a shared context instance (for long-lived windows)
        /// Returns the same instance if already created and not disposed
        /// WARNING: You must call DisposeSharedContext() when the window closes
        /// </summary>
        public static AppDbContext GetSharedContext()
        {
            EnsureLegacyContractsConverted();
            lock (_lock)
            {
                if (_currentContext == null || _isDisposed)
                {
                    _currentContext = new PostgresAppDbContext();
                    _isDisposed = false;
                }
                return _currentContext;
            }
        }

        /// <summary>
        /// Disposes the shared context
        /// Call this when the window closes
        /// </summary>
        public static void DisposeSharedContext()
        {
            lock (_lock)
            {
                if (_currentContext != null)
                {
                    _currentContext.Dispose();
                    _currentContext = null;
                    _isDisposed = true;
                }
            }
        }

        /// <summary>
        /// Checks if there's an active shared context
        /// </summary>
     }
}

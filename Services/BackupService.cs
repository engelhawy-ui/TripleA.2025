using System;
using System.IO;
using System.IO.Compression;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Settings;

namespace SimpleAccountingAppNew.Services
{
    public class BackupService
    {
        private readonly AppDbContext _context;
        private readonly string _backupPath;

        public BackupService(AppDbContext context)
        {
            _context = context;
            _backupPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "Backup");

            if (!Directory.Exists(_backupPath))
            {
                Directory.CreateDirectory(_backupPath);
            }
        }

        public async Task<bool> CreateBackupAsync()
        {
            try
            {
                string backupFileName = $"Backup_{DateTime.Now:yyyyMMdd_HHmmss}.abk";
                string backupFilePath = Path.Combine(_backupPath, backupFileName);

                // Create backup including database and attachments
                using (var memoryStream = new MemoryStream())
                {
                    // Export database to memory
                    await ExportDatabaseAsync(memoryStream);

                    // Add attachments: EmployeePhotos, EmployeeFiles, Logos, Contracts, ClientFiles
                    await AddAttachmentsToBackupAsync(memoryStream);

                    // Compress and encrypt
                    using (var fileStream = File.Create(backupFilePath))
                    using (var gzipStream = new GZipStream(fileStream, CompressionMode.Compress))
                    {
                        memoryStream.Position = 0;
                        await memoryStream.CopyToAsync(gzipStream);
                    }
                }

                // Keep only last 7 backups
                await CleanupOldBackupsAsync();

                return true;
            }
            catch (Exception ex)
            {
                // Log error
                Console.WriteLine($"Backup failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Create a direct database file copy to a specific path
        /// Used for exit backup to ensure database locks are handled properly
        /// </summary>
        public async Task<bool> CreateDirectBackupAsync(string destinationPath)
        {
            try
            {
                // Ensure destination directory exists
                string? destDir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                // Get database path from SettingsManager (unified system)
                var settings = SimpleAccountingAppNew.Settings.SettingsManager.LoadSettings();
                string sourcePath = settings.DatabasePath;

                // Check if source file exists
                if (!File.Exists(sourcePath))
                {
                    Console.WriteLine($"Database file not found: {sourcePath}");
                    return false;
                }

                // Wait a bit to ensure all connections are closed
                await Task.Delay(100).ConfigureAwait(false);

                // Copy the database file directly
                File.Copy(sourcePath, destinationPath, true);

                Console.WriteLine($"Direct backup created: {destinationPath}");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Direct backup failed: {ex.Message}");
                return false;
            }
        }

        private async Task ExportDatabaseAsync(Stream stream)
        {
            // Export all data
            var clients = await _context.Clients.ToListAsync();
            var transactions = await _context.TreasuryTransactions.ToListAsync();
            var purchaseInvoices = await _context.PurchaseInvoices.ToListAsync();
            var contracts = await _context.NewContracts.ToListAsync();

            using (var writer = new StreamWriter(stream, System.Text.Encoding.UTF8))
            {
                // Write header
                await writer.WriteLineAsync("# AccountingApp Backup");
                await writer.WriteLineAsync($"# Date: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                await writer.WriteLineAsync("# Version: 1.0");
                await writer.WriteLineAsync();

                // Export clients
                await writer.WriteLineAsync("# CLIENTS");
                foreach (var client in clients)
                {
                    await writer.WriteLineAsync($"CLIENT|{client.ID}|{client.OwnerName}|{client.PhoneNumber}|{client.Address}");
                }
                await writer.WriteLineAsync();

                // Export transactions
                await writer.WriteLineAsync("# TRANSACTIONS");
                foreach (var transaction in transactions)
                {
                    await writer.WriteLineAsync($"TRANSACTION|{transaction.Id}|{transaction.Date:yyyy-MM-dd}|{transaction.Type}|{transaction.Amount}|{transaction.Description}|{transaction.RelatedAccountId}");
                }
                await writer.WriteLineAsync();

                // Export purchase invoices
                await writer.WriteLineAsync("# PURCHASE_INVOICES");
                foreach (var invoice in purchaseInvoices)
                {
                    await writer.WriteLineAsync($"INVOICE|{invoice.ID}|{invoice.InvoiceDate:yyyy-MM-dd}|{invoice.InvoiceNumber}|{invoice.TotalAmount}|{invoice.SupplierOrContractorId}");
                }
                await writer.WriteLineAsync();

                // Export contracts
                await writer.WriteLineAsync("# CONTRACTS");
                foreach (var contract in contracts)
                {
                    await writer.WriteLineAsync($"CONTRACT|{contract.ID}|{contract.ContractDate:yyyy-MM-dd}|{contract.ClientId}|{contract.TotalCost}|{contract.Notes}");
                }
            }
        }

        private async Task CleanupOldBackupsAsync()
        {
            var backupFiles = Directory.GetFiles(_backupPath, "*.abk")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.CreationTime)
                .ToList();

            // Keep only last 7 backups
            for (int i = 7; i < backupFiles.Count; i++)
            {
                try
                {
                    backupFiles[i].Delete();
                }
                catch
                {
                    // Ignore deletion errors
                }
            }
        }

        /// <summary>
        /// ضمان وجود نسخة احتياطية يومية كاملة من قاعدة البيانات لليوم الحالي.
        /// تُنشأ نسخة واحدة فقط كل يوم باسم DailyBackup_yyyyMMdd.db داخل مجلد النسخ الاحتياطية،
        /// ويُحتفظ بأحدث 14 نسخة يومية فقط عند التدوير.
        /// النسخ اليدوية (Backup_*.abk و backup_*.db) أسماؤها مختلفة ولا تُمس أبداً.
        /// تُستخدم واجهة SQLite Backup API لضمان سلامة النسخة مع وضع WAL
        /// (نفس أسلوب نسخ ما قبل الترحيل في App.xaml.cs).
        /// </summary>
        public async Task<bool> EnsureDailyBackupAsync()
        {
            try
            {
                string dailyFileName = $"DailyBackup_{DateTime.Now:yyyyMMdd}.db";
                string dailyFilePath = Path.Combine(_backupPath, dailyFileName);

                // توجد نسخة احتياطية لليوم بالفعل — لا حاجة لإعادة إنشائها
                if (File.Exists(dailyFilePath))
                {
                    return true;
                }

                // Get database path from SettingsManager (unified system)
                var settings = SimpleAccountingAppNew.Settings.SettingsManager.LoadSettings();
                string sourcePath = settings.DatabasePath;

                // Check if source file exists
                if (!File.Exists(sourcePath))
                {
                    Console.WriteLine($"Database file not found: {sourcePath}");
                    return false;
                }

                // إنشاء النسخة باستخدام SQLite Backup API (آمن مع WAL وقفل القاعدة)
                await Task.Run(() =>
                {
                    using (var sourceConnection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={sourcePath}"))
                    using (var backupConnection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dailyFilePath}"))
                    {
                        sourceConnection.Open();
                        backupConnection.Open();

                        sourceConnection.BackupDatabase(backupConnection);
                    }
                });

                // تدوير النسخ اليومية القديمة
                CleanupOldDailyBackups();

                Console.WriteLine($"Daily backup created: {dailyFilePath}");
                return true;
            }
            catch (Exception ex)
            {
                // Log error
                Console.WriteLine($"Daily backup failed: {ex.Message}");
                return false;
            }
        }

        private void CleanupOldDailyBackups()
        {
            try
            {
                // تدوير النسخ اليومية فقط — أي ملف لا يطابق النمط DailyBackup_*.db لا يُحذف
                var dailyFiles = Directory.GetFiles(_backupPath, "DailyBackup_*.db")
                    .Select(f => new FileInfo(f))
                    .OrderByDescending(f => f.CreationTime)
                    .ToList();

                // Keep only the most recent 14 daily backups
                for (int i = 14; i < dailyFiles.Count; i++)
                {
                    try
                    {
                        dailyFiles[i].Delete();
                    }
                    catch
                    {
                        // Ignore deletion errors
                    }
                }
            }
            catch
            {
                // Ignore cleanup errors
            }
        }

        public async Task<bool> RestoreBackupAsync(string backupFilePath)
        {
            try
            {
                // Check if it's a .db file (direct SQLite file)
                if (backupFilePath.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                {
                    return await RestoreFromDbFileAsync(backupFilePath);
                }
                // Otherwise, it's a .abk file (compressed backup)
                else if (backupFilePath.EndsWith(".abk", StringComparison.OrdinalIgnoreCase))
                {
                    using (var fileStream = File.OpenRead(backupFilePath))
                    using (var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress))
                    using (var memoryStream = new MemoryStream())
                    {
                        await gzipStream.CopyToAsync(memoryStream);
                        memoryStream.Position = 0;

                        await ImportDatabaseAsync(memoryStream);
                    }
                    return true;
                }
                else
                {
                    // Try to treat as .abk by default
                    using (var fileStream = File.OpenRead(backupFilePath))
                    using (var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress))
                    using (var memoryStream = new MemoryStream())
                    {
                        await gzipStream.CopyToAsync(memoryStream);
                        memoryStream.Position = 0;

                        await ImportDatabaseAsync(memoryStream);
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Restore failed: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> RestoreFromDbFileAsync(string dbFilePath)
        {
            try
            {
                // fix6 (🔴-3): تحقق من سلامة ملف النسخة قبل لمس القاعدة الحية.
                if (!GoogleDriveSyncService.ValidateDatabaseFile(dbFilePath, out string validationError))
                {
                    throw new Exception("ملف النسخة غير سليم، ولم يتم استبدال أي شيء: " + validationError);
                }

                // Get the current database path from settings
                string currentDbPath = SettingsManager.CurrentSettings?.DatabasePath ?? string.Empty;

                if (string.IsNullOrEmpty(currentDbPath))
                {
                    throw new Exception("مسار قاعدة البيانات الحالي غير محدد في الإعدادات");
                }

                // Dispose all contexts (including the shared one) to close all connections
                DbContextManager.DisposeSharedContext();
                _context.Dispose();

                // Wait a bit to ensure all connections are closed
                await Task.Delay(500).ConfigureAwait(false);

                // Safety backup of the live database before replacing it
                if (File.Exists(currentDbPath))
                {
                    string safetyBackupPath = currentDbPath + ".pre-restore-" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bak";
                    File.Copy(currentDbPath, safetyBackupPath, false);
                }

                // Delete stale WAL/SHM sidecars so old frames can never resurrect
                // over the restored file (the exact failure of the sync-apply saga).
                DeleteWalSidecars(currentDbPath);

                // Copy the restored database file to the current location
                File.Copy(dbFilePath, currentDbPath, true);

                // No need to update settings since we're copying to the current location
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Restore from DB file failed: {ex.Message}");
                throw;
            }
        }

        private static void DeleteWalSidecars(string dbPath)
        {
            foreach (string suffix in new[] { "-wal", "-shm" })
            {
                string sidecar = dbPath + suffix;
                if (File.Exists(sidecar))
                {
                    File.Delete(sidecar);
                }
            }
        }

        public async Task<bool> RestoreFromDbFileToCustomPathAsync(string dbFilePath, string targetPath)
        {
            try
            {
                // fix6 (🔴-3): تحقق من سلامة ملف النسخة قبل الكتابة على الهدف.
                if (!GoogleDriveSyncService.ValidateDatabaseFile(dbFilePath, out string validationError))
                {
                    throw new Exception("ملف النسخة غير سليم، ولم يتم استبدال أي شيء: " + validationError);
                }

                // Dispose all contexts (including the shared one) to close all connections
                DbContextManager.DisposeSharedContext();
                _context.Dispose();

                // Wait a bit to ensure all connections are closed
                await Task.Delay(500).ConfigureAwait(false);

                // Ensure target directory exists
                string? targetDirectory = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(targetDirectory) && !Directory.Exists(targetDirectory))
                {
                    Directory.CreateDirectory(targetDirectory);
                }

                // Delete stale WAL/SHM sidecars of the target before replacing it
                DeleteWalSidecars(targetPath);

                // Copy the restored database file to the target location
                File.Copy(dbFilePath, targetPath, true);

                // Update settings to use the new path
                SettingsManager.CurrentSettings.DatabasePath = targetPath;
                SettingsManager.SaveSettings();

                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Restore from DB file to custom path failed: {ex.Message}");
                throw;
            }
        }

        private async Task ImportDatabaseAsync(Stream stream)
        {
            using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
            {
                string line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    if (line.StartsWith("#")) continue; // Skip comments

                    var parts = line.Split('|');
                    if (parts.Length == 0) continue;

                    switch (parts[0])
                    {
                        case "CLIENT":
                            await ImportClientAsync(parts);
                            break;
                        case "TRANSACTION":
                            await ImportTransactionAsync(parts);
                            break;
                        case "INVOICE":
                            await ImportInvoiceAsync(parts);
                            break;
                        case "CONTRACT":
                            await ImportContractAsync(parts);
                            break;
                    }
                }

                await _context.SaveChangesAsync();
            }
        }

        private async Task ImportClientAsync(string[] parts)
        {
            if (parts.Length >= 5)
            {
                var client = new Client
                {
                    ID = int.Parse(parts[1]),
                    OwnerName = parts[2],
                    PhoneNumber = parts.Length > 3 ? parts[3] : "",
                    Address = parts.Length > 4 ? parts[4] : ""
                };
                _context.Clients.Update(client);
            }
        }

        private async Task ImportTransactionAsync(string[] parts)
        {
            if (parts.Length >= 6)
            {
                var transaction = new TreasuryTransaction
                {
                    Id = int.Parse(parts[1]),
                    Date = DateTime.Parse(parts[2]),
                    Type = Enum.Parse<TransactionType>(parts[3]),
                    Amount = decimal.Parse(parts[4]),
                    Description = parts[5],
                    RelatedAccountId = parts.Length > 6 && !string.IsNullOrEmpty(parts[6]) ? (int?)int.Parse(parts[6]) : null
                };
                _context.TreasuryTransactions.Update(transaction);
            }
        }

        private async Task ImportInvoiceAsync(string[] parts)
        {
            if (parts.Length >= 5)
            {
                var invoice = new PurchaseInvoice
                {
                    ID = int.Parse(parts[1]),
                    InvoiceDate = DateTime.Parse(parts[2]),
                    InvoiceNumber = parts[3],
                    TotalAmount = decimal.Parse(parts[4]),
                    SupplierOrContractorId = parts.Length > 5 && !string.IsNullOrEmpty(parts[5]) ? int.Parse(parts[5]) : 0
                };
                _context.PurchaseInvoices.Update(invoice);
            }
        }

        private async Task ImportContractAsync(string[] parts)
        {
            if (parts.Length >= 5)
            {
                var contract = new NewContract
                {
                    ID = int.Parse(parts[1]),
                    ContractDate = DateTime.Parse(parts[2]),
                    ClientId = int.Parse(parts[3]),
                    TotalCost = decimal.Parse(parts[4]),
                    Notes = parts.Length > 5 ? parts[5] : "Active"
                };
                _context.NewContracts.Update(contract);
            }
        }

        public List<string> GetBackupFiles()
        {
            return Directory.GetFiles(_backupPath, "*.abk")
                .Select(Path.GetFileName)
                .OrderByDescending(f => f)
                .ToList();
        }

        public string GetBackupPath()
        {
            return _backupPath;
        }

        private async Task AddAttachmentsToBackupAsync(MemoryStream memoryStream)
        {
            using (var archive = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
            {
                // EmployeePhotos
                string employeePhotosPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "EmployeePhotos");
                if (Directory.Exists(employeePhotosPath))
                {
                    foreach (var file in Directory.GetFiles(employeePhotosPath))
                    {
                        archive.CreateEntryFromFile(file, $"EmployeePhotos/{Path.GetFileName(file)}");
                    }
                }

                // EmployeeFiles
                string employeeFilesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", "EmployeeFiles");
                if (Directory.Exists(employeeFilesPath))
                {
                    foreach (var file in Directory.GetFiles(employeeFilesPath))
                    {
                        archive.CreateEntryFromFile(file, $"EmployeeFiles/{Path.GetFileName(file)}");
                    }
                }

                // Logos
                string logosPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingAppNew", "Logos");
                if (Directory.Exists(logosPath))
                {
                    foreach (var file in Directory.GetFiles(logosPath))
                    {
                        archive.CreateEntryFromFile(file, $"Logos/{Path.GetFileName(file)}");
                    }
                }

                // Contracts
                string contractsPath = SettingsManager.CurrentSettings?.ContractsPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SimpleAccountingApp", "Contracts");
                if (Directory.Exists(contractsPath))
                {
                    foreach (var file in Directory.GetFiles(contractsPath))
                    {
                        archive.CreateEntryFromFile(file, $"Contracts/{Path.GetFileName(file)}");
                    }
                }

                // ClientFiles
                string clientFilesPath = SettingsManager.CurrentSettings?.ClientFilesSavePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SimpleAccountingAppClientFiles");
                if (Directory.Exists(clientFilesPath))
                {
                    foreach (var file in Directory.GetFiles(clientFilesPath))
                    {
                        archive.CreateEntryFromFile(file, $"ClientFiles/{Path.GetFileName(file)}");
                    }
                }
            }
        }
    }
}

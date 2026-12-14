using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services
{
    public class CloudSyncService
    {
        private readonly ILogger<CloudSyncService> _logger;
        private readonly string _localBackupPath;
        private readonly string _cloudSyncPath;

        public CloudSyncService(ILogger<CloudSyncService>? logger = null)
        {
            _logger = logger;
            // مجلد النسخ الحقيقي من الإعدادات الموحدة (كان مجلد مستندات لا تصله النسخ أصلًا)
            _localBackupPath = SettingsManager.CurrentSettings?.BackupPath
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "Backup");
            _cloudSyncPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AccountingAppCloudSync");
            
            // Create cloud sync directory
            if (!Directory.Exists(_cloudSyncPath))
            {
                Directory.CreateDirectory(_cloudSyncPath);
            }
        }

        /// <summary>
        /// ملفات النسخ القابلة للمزامنة لمجلد سحابي محلي: الصريحة
        /// والمشفرة (.db.enc/.zip.enc) معًا — استبعاد المشفرة كان
        /// سيترك أحدث النسخ خارج المجلد السحابي بصمت بعد تفعيل
        /// التشفير. المحتوى يُنسخ كما هو؛ الفك عند الاستعادة فقط.
        /// </summary>
        private static string[] BackupFilesIn(string directory) =>
            Directory.Exists(directory)
                ? Directory.GetFiles(directory)
                    // .zip الصريحة لا تُنسخ كما كان السلوك؛ المشفرة
                    // الشاملة .zip.enc تُنسخ حتى لا تبقى خارج المجلد
                    .Where(f => f.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith(".db.enc", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith(".zip.enc", StringComparison.OrdinalIgnoreCase))
                    .ToArray()
                : Array.Empty<string>();

        public async Task<bool> SyncToCloudAsync()
        {
            try
            {
                _logger?.LogInformation("Starting cloud sync...");
                
                // Check if local backup directory exists
                if (!Directory.Exists(_localBackupPath))
                {
                    _logger?.LogWarning($"Local backup directory does not exist: {_localBackupPath}");
                    return false;
                }
                
                // Copy all backup files to cloud sync folder
                var backupFiles = BackupFilesIn(_localBackupPath);
                
                if (backupFiles.Length == 0)
                {
                    _logger?.LogWarning("No backup files found to sync");
                    return false;
                }
                
                foreach (var sourceFile in backupFiles)
                {
                    try
                    {
                        var fileName = Path.GetFileName(sourceFile);
                        var destinationFile = Path.Combine(_cloudSyncPath, fileName);
                        
                        // Check if source file exists and is not empty
                        if (!File.Exists(sourceFile))
                        {
                            _logger?.LogWarning($"Source file does not exist: {sourceFile}");
                            continue;
                        }
                        
                        var fileInfo = new FileInfo(sourceFile);
                        if (fileInfo.Length == 0)
                        {
                            _logger?.LogWarning($"Source file is empty: {sourceFile}");
                            continue;
                        }
                        
                        // Copy the file
                        File.Copy(sourceFile, destinationFile, true);
                        _logger?.LogInformation($"Synced {fileName} to cloud");
                    }
                    catch (Exception fileEx)
                    {
                        _logger?.LogError($"Error syncing file {sourceFile}: {fileEx.Message}");
                        // Continue with other files even if one fails
                    }
                }
                
                _logger?.LogInformation("Cloud sync completed successfully");
                return true;
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger?.LogError(ex, "Cloud sync failed - Access denied");
                return false;
            }
            catch (DirectoryNotFoundException ex)
            {
                _logger?.LogError(ex, "Cloud sync failed - Directory not found");
                return false;
            }
            catch (IOException ex)
            {
                _logger?.LogError(ex, "Cloud sync failed - IO error");
                return false;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Cloud sync failed");
                return false;
            }
        }

        public async Task<bool> SyncFromCloudAsync()
        {
            try
            {
                _logger?.LogInformation("Starting sync from cloud...");
                
                // Check if cloud sync directory exists
                if (!Directory.Exists(_cloudSyncPath))
                {
                    _logger?.LogWarning($"Cloud sync directory does not exist: {_cloudSyncPath}");
                    return false;
                }
                
                // Copy all cloud files to local backup folder
                var cloudFiles = BackupFilesIn(_cloudSyncPath);
                
                if (cloudFiles.Length == 0)
                {
                    _logger?.LogWarning("No cloud files found to sync");
                    return false;
                }
                
                foreach (var sourceFile in cloudFiles)
                {
                    try
                    {
                        var fileName = Path.GetFileName(sourceFile);
                        var destinationFile = Path.Combine(_localBackupPath, fileName);
                        
                        // Check if source file exists and is not empty
                        if (!File.Exists(sourceFile))
                        {
                            _logger?.LogWarning($"Cloud file does not exist: {sourceFile}");
                            continue;
                        }
                        
                        var fileInfo = new FileInfo(sourceFile);
                        if (fileInfo.Length == 0)
                        {
                            _logger?.LogWarning($"Cloud file is empty: {sourceFile}");
                            continue;
                        }
                        
                        // Copy the file
                        File.Copy(sourceFile, destinationFile, true);
                        _logger?.LogInformation($"Synced {fileName} from cloud");
                    }
                    catch (Exception fileEx)
                    {
                        _logger?.LogError($"Error syncing file {sourceFile}: {fileEx.Message}");
                        // Continue with other files even if one fails
                    }
                }
                
                _logger?.LogInformation("Sync from cloud completed successfully");
                return true;
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger?.LogError(ex, "Sync from cloud failed - Access denied");
                return false;
            }
            catch (DirectoryNotFoundException ex)
            {
                _logger?.LogError(ex, "Sync from cloud failed - Directory not found");
                return false;
            }
            catch (IOException ex)
            {
                _logger?.LogError(ex, "Sync from cloud failed - IO error");
                return false;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Sync from cloud failed");
                return false;
            }
        }

        public async Task<bool> SetupGoogleDriveSyncAsync()
        {
            try
            {
                _logger?.LogInformation("Setting up Google Drive sync...");
                
                // This would integrate with Google Drive API
                // For now, we'll use a simple folder that can be synced with Google Drive Desktop
                var googleDrivePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Google Drive", "AccountingAppBackups");
                
                if (!Directory.Exists(googleDrivePath))
                {
                    try
                    {
                        Directory.CreateDirectory(googleDrivePath);
                        _logger?.LogInformation($"Created Google Drive sync directory: {googleDrivePath}");
                    }
                    catch (Exception dirEx)
                    {
                        _logger?.LogError(dirEx, "Failed to create Google Drive sync directory");
                        return false;
                    }
                }
                
                // Create a symbolic link or copy files
                var backupFiles = BackupFilesIn(_localBackupPath);
                
                if (backupFiles.Length == 0)
                {
                    _logger?.LogWarning("No backup files found to sync with Google Drive");
                    return false;
                }
                
                foreach (var sourceFile in backupFiles)
                {
                    try
                    {
                        var fileName = Path.GetFileName(sourceFile);
                        var destinationFile = Path.Combine(googleDrivePath, fileName);
                        
                        // Check if source file exists and is not empty
                        if (!File.Exists(sourceFile))
                        {
                            _logger?.LogWarning($"Source file does not exist: {sourceFile}");
                            continue;
                        }
                        
                        var fileInfo = new FileInfo(sourceFile);
                        if (fileInfo.Length == 0)
                        {
                            _logger?.LogWarning($"Source file is empty: {sourceFile}");
                            continue;
                        }
                        
                        File.Copy(sourceFile, destinationFile, true);
                        _logger?.LogInformation($"Synced {fileName} to Google Drive");
                    }
                    catch (Exception fileEx)
                    {
                        _logger?.LogError($"Error syncing file {sourceFile} to Google Drive: {fileEx.Message}");
                        // Continue with other files even if one fails
                    }
                }
                
                _logger?.LogInformation("Google Drive sync setup completed");
                return true;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Google Drive sync setup failed");
                return false;
            }
        }

        public async Task<bool> SetupDropboxSyncAsync()
        {
            try
            {
                _logger?.LogInformation("Setting up Dropbox sync...");
                
                // This would integrate with Dropbox API
                // For now, we'll use a simple folder that can be synced with Dropbox Desktop
                var dropboxPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Dropbox", "AccountingAppBackups");
                
                if (!Directory.Exists(dropboxPath))
                {
                    try
                    {
                        Directory.CreateDirectory(dropboxPath);
                        _logger?.LogInformation($"Created Dropbox sync directory: {dropboxPath}");
                    }
                    catch (Exception dirEx)
                    {
                        _logger?.LogError(dirEx, "Failed to create Dropbox sync directory");
                        return false;
                    }
                }
                
                // Copy files to Dropbox folder
                var backupFiles = BackupFilesIn(_localBackupPath);
                
                if (backupFiles.Length == 0)
                {
                    _logger?.LogWarning("No backup files found to sync with Dropbox");
                    return false;
                }
                
                foreach (var sourceFile in backupFiles)
                {
                    try
                    {
                        var fileName = Path.GetFileName(sourceFile);
                        var destinationFile = Path.Combine(dropboxPath, fileName);
                        
                        // Check if source file exists and is not empty
                        if (!File.Exists(sourceFile))
                        {
                            _logger?.LogWarning($"Source file does not exist: {sourceFile}");
                            continue;
                        }
                        
                        var fileInfo = new FileInfo(sourceFile);
                        if (fileInfo.Length == 0)
                        {
                            _logger?.LogWarning($"Source file is empty: {sourceFile}");
                            continue;
                        }
                        
                        File.Copy(sourceFile, destinationFile, true);
                        _logger?.LogInformation($"Synced {fileName} to Dropbox");
                    }
                    catch (Exception fileEx)
                    {
                        _logger?.LogError($"Error syncing file {sourceFile} to Dropbox: {fileEx.Message}");
                        // Continue with other files even if one fails
                    }
                }
                
                _logger?.LogInformation("Dropbox sync setup completed");
                return true;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Dropbox sync setup failed");
                return false;
            }
        }

        public bool IsCloudSyncAvailable()
        {
            return BackupFilesIn(_cloudSyncPath).Length > 0;
        }

        public int GetCloudBackupCount()
        {
            if (!Directory.Exists(_cloudSyncPath))
                return 0;
                
            return BackupFilesIn(_cloudSyncPath).Length;
        }
    }
}

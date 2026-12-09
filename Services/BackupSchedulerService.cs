using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services
{
    public class BackupSchedulerService
    {
        private readonly ILogger<BackupSchedulerService> _logger;
        private readonly BackupService _backupService;
        private readonly System.Threading.Timer _timer;
        private readonly TimeSpan _backupInterval;

        public BackupSchedulerService(ILogger<BackupSchedulerService> logger, BackupService backupService)
        {
            _logger = logger;
            _backupService = backupService;
            _backupInterval = TimeSpan.FromHours(24); // Daily backup
            _timer = new System.Threading.Timer(PerformBackup, null, TimeSpan.Zero, _backupInterval);
        }

        private async void PerformBackup(object state)
        {
            try
            {
                _logger.LogInformation("Starting scheduled backup...");
                bool success = await _backupService.CreateBackupAsync();
                
                if (success)
                {
                    _logger.LogInformation("Scheduled backup completed successfully");
                }
                else
                {
                    _logger.LogError("Scheduled backup failed");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred during scheduled backup");
            }
        }

        public void Dispose()
        {
            _timer?.Dispose();
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class StatementLinkCleanupTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-stmt-cleanup-" + Guid.NewGuid().ToString("N"));
        private string Registry => Path.Combine(_dir, "statement-links.json");

        public StatementLinkCleanupTests() => Directory.CreateDirectory(_dir);
        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private void WriteRegistry(params string[] fileIds)
        {
            var entries = new List<StatementLinkCleanupService.RegistryEntry>();
            foreach (string id in fileIds)
                entries.Add(new()
                {
                    FileId = id,
                    ClientId = 7,
                    Url = "https://drive.google.com/file/d/" + id + "/view",
                    CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
                    ExpiresAtUtc = DateTime.UtcNow.AddDays(6)
                });
            File.WriteAllText(Registry, JsonSerializer.Serialize(entries));
        }

        [Fact]
        public void Preview_CountsWithoutDeleting()
        {
            WriteRegistry("a", "b", "a");
            int deletes = 0;
            var service = new StatementLinkCleanupService(Registry,
                verify: (_, _) => Task.FromResult(true),
                delete: (_, _) => { deletes++; return Task.CompletedTask; },
                audit: (_, _) => true);
            var preview = service.PreviewCleanup();
            Assert.Equal(2, preview.Count);
            Assert.Null(preview.Error);
            Assert.Equal(0, deletes);
            Assert.True(File.Exists(Registry));
        }

        [Fact]
        public async Task Cleanup_DeletesVerifiedOnly_AuditsAndRemovesRegistry()
        {
            WriteRegistry("good", "foreign");
            var deleted = new List<string>();
            (int, int)? audited = null;
            var service = new StatementLinkCleanupService(Registry,
                verify: (id, _) => Task.FromResult(id == "good"),
                delete: (id, _) => { deleted.Add(id); return Task.CompletedTask; },
                audit: (d, f) => { audited = (d, f); return true; });
            var result = await service.CleanupAsync();
            Assert.Equal(1, result.Deleted);
            Assert.Equal(1, result.Failed);
            Assert.Equal(new[] { "good" }, deleted);
            Assert.Equal((1, 1), audited);
            Assert.True(File.Exists(Registry));
            Assert.Contains("foreign", File.ReadAllText(Registry));
            Assert.DoesNotContain("good", File.ReadAllText(Registry));
        }

        [Fact]
        public async Task Cleanup_AllDeleted_RemovesRegistry()
        {
            WriteRegistry("x", "y");
            var service = new StatementLinkCleanupService(Registry,
                verify: (_, _) => Task.FromResult(true),
                delete: (_, _) => Task.CompletedTask,
                audit: (_, _) => true);
            var result = await service.CleanupAsync();
            Assert.Equal(2, result.Deleted);
            Assert.Equal(0, result.Failed);
            Assert.False(File.Exists(Registry));
        }

        [Fact]
        public async Task Cleanup_CorruptRegistry_DeletesNothing()
        {
            File.WriteAllText(Registry, "{not json");
            int deletes = 0;
            var service = new StatementLinkCleanupService(Registry,
                verify: (_, _) => Task.FromResult(true),
                delete: (_, _) => { deletes++; return Task.CompletedTask; },
                audit: (_, _) => true);
            Assert.NotNull(service.PreviewCleanup().Error);
            var result = await service.CleanupAsync();
            Assert.Equal(0, result.Deleted);
            Assert.NotNull(result.Error);
            Assert.Equal(0, deletes);
            Assert.True(File.Exists(Registry));
        }
    }
}

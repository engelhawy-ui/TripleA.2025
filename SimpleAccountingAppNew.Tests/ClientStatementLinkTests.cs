using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class ClientStatementLinkTests
    {
        [Fact]
        public void FileName_IsRandomAndCarriesNoClientData()
        {
            string a = ClientStatementLinkService.NewStatementFileName();
            string b = ClientStatementLinkService.NewStatementFileName();
            Assert.NotEqual(a, b);
            Assert.StartsWith("statement-", a);
            Assert.EndsWith(".html", a);
            Assert.Equal("statement-".Length + 32 + ".html".Length, a.Length);
        }

        [Fact]
        public void DefaultValidity_IsSevenDays()
            => Assert.Equal(TimeSpan.FromDays(7), ClientStatementLinkService.DefaultValidity);

        [Fact]
        public void Registry_MissingFileMeansNoActiveLinks()
        {
            string path = Path.Combine(Path.GetTempPath(),
                "statement-links-" + Guid.NewGuid().ToString("N") + ".json");
            var service = new ClientStatementLinkService(registryPath: path);
            Assert.Empty(service.ActiveLinksFor(1));
        }
    }
}

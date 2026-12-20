using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class SitePhotoStorageTests
    {
        [Fact]
        public void UnifiedPath_UsesClientProjectStageFolders()
        {
            string folder = SitePhotoStorageService.ProjectPhotosFolder(
                @"F:\server\agents", "سميره عبدالملاك غبريال سناده", "C-10",
                "SP-278-33", "قطعة 278");
            Assert.Contains("صور الموقع", folder);
            Assert.Contains("SP-278-33", folder);
            var stage = new SiteProjectStage { Id = 1, StageName = "الحفر وتمهيد الموقع", SortOrder = 1 };
            Assert.Equal("01-الحفر وتمهيد الموقع", SitePhotoStorageService.StageFolderName(stage));
            Assert.Equal("00-غير مصنفة", SitePhotoStorageService.StageFolderName(null));
            Assert.Equal("الحفر وتمهيد الموقع-2019-06-19-001.jpg",
                SitePhotoStorageService.UnifiedFileName(stage, new DateTime(2019, 6, 19), 1, ".JPG"));
        }

        [Fact]
        public void SuggestStage_InsideIntervalHighConfidence_OutsideFarNull()
        {
            var stages = new List<SiteProjectStage>
            {
                new() { Id = 1, StageName = "حفر", SortOrder = 1,
                    PlannedStartDate = new DateTime(2025,12,1), PlannedEndDate = new DateTime(2025,12,10) },
                new() { Id = 2, StageName = "قواعد", SortOrder = 2,
                    PlannedStartDate = new DateTime(2025,12,11), PlannedEndDate = new DateTime(2025,12,20) }
            };
            var inside = SitePhotoStorageService.SuggestStage(new DateTime(2025, 12, 5), stages);
            Assert.Equal(1, inside!.StageId);
            Assert.Equal(95, inside.Confidence);
            Assert.Null(SitePhotoStorageService.SuggestStage(new DateTime(2020, 1, 1), stages));
        }

        [Fact]
        public void PhotoDate_FromFileName_AndHashStable()
        {
            Assert.Equal(new DateTime(2026, 3, 2),
                SitePhotoStorageService.PhotoDate(new byte[] { 1, 2 }, "IMG_20260302_104438.jpg"));
            Assert.Equal(SitePhotoStorageService.Sha256Hex(new byte[] { 1 }),
                SitePhotoStorageService.Sha256Hex(new byte[] { 1 }));
        }

        [Fact]
        public void MobilePackage_ParsesContract()
        {
            var pkg = SitePhotoStorageService.ParseMobilePackage(
                "{\"projectCode\":\"SP-278-33\",\"items\":[{\"file\":\"a.jpg\",\"originalName\":\"IMG_20260302.jpg\",\"sha256\":\"abc\",\"stageName\":\"حفر\"}]}");
            Assert.Equal("SP-278-33", pkg.ProjectCode);
            Assert.Single(pkg.Items);
            Assert.Equal("a.jpg", pkg.Items[0].File);
        }
    }
}

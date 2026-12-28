// تكوين النموذج: بذر سير العمل والقوالب وبذر البيانات النموذجية.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Quantity;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew
{
    public partial class AppDbContext
    {
        /// <summary>
        /// القطعة الأخيرة المتتابعة من جسم OnModelCreating الأصلي:
        /// بذر أنواع سير العمل وقوالبه ومراحلها والسلطات.
        /// </summary>
        private void ConfigureModelSeed(ModelBuilder modelBuilder)
        {
            // Seed Workflow Types
            var seedDate = new DateTime(2024, 1, 1);
            modelBuilder.Entity<WorkflowType>().HasData(
                new WorkflowType { Id = 1, Name = "ترخيص", Description = "ترخيص البناء والهدم", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 2, Name = "تصالح", Description = "تقنين أوضاع المباني المخالفة", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 3, Name = "إعادة التغطية التأمينية", Description = "تغطية تأمينية للمباني", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 4, Name = "تصريح الحفر", Description = "تصريح حفر الأساسات", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 5, Name = "جواب التعدين", Description = "جواب رد من هيئة التعدين", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 6, Name = "تقديم الكهرباء", Description = "طلب تقدم كهرباء للعقار", IsActive = true, CreatedAt = seedDate },
                new WorkflowType { Id = 7, Name = "تقديم المياه", Description = "طلب تقدم مياه للعقار", IsActive = true, CreatedAt = seedDate }
            );

            // Seed License Template
            var licenseTemplate = new WorkflowTemplate
            {
                Id = 1,
                Name = "قالب الترخيص الافتراضي",
                Description = "قالب معياري لمعاملات الترخيص",
                WorkflowTypeId = 1,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(licenseTemplate);

            // Seed License Template Stages
            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 1, TemplateId = 1, Name = "التجهيز والتصميم الفني", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 2, TemplateId = 1, Name = "بيان الصلاحية", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 3, TemplateId = 1, Name = "المجمعه العشرية", SortOrder = 3, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 4, TemplateId = 1, Name = "تجهيز ملف الترخيص", SortOrder = 4, IsRequired = true, Weight = 1.0m }
            );

            // Seed License Template Steps
            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                // التجهيز والتصميم الفني
                new WorkflowTemplateStep { Id = 1, StageId = 1, Name = "التصميم المعماري", SortOrder = 1, IsRequired = true, Weight = 2.0m, ExpectedDays = 7 },
                new WorkflowTemplateStep { Id = 2, StageId = 1, Name = "التصميم الإنشائي", SortOrder = 2, IsRequired = true, Weight = 2.0m, ExpectedDays = 7 },
                new WorkflowTemplateStep { Id = 3, StageId = 1, Name = "جسات التربة", SortOrder = 3, IsRequired = true, Weight = 1.5m, ExpectedDays = 5 },
                new WorkflowTemplateStep { Id = 4, StageId = 1, Name = "طباعة اللوحات", SortOrder = 4, IsRequired = true, Weight = 0.5m, ExpectedDays = 2 },
                new WorkflowTemplateStep { Id = 5, StageId = 1, Name = "الموقف التنفيذي", SortOrder = 5, IsRequired = true, Weight = 0.5m, ExpectedDays = 3 },

                // بيان الصلاحية
                new WorkflowTemplateStep { Id = 6, StageId = 2, Name = "تقديم الطلب", SortOrder = 1, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 7, StageId = 2, Name = "استلام الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m, ExpectedDays = 14 },

                // المجمعه العشرية
                new WorkflowTemplateStep { Id = 8, StageId = 3, Name = "تقديم الطلب", SortOrder = 1, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 9, StageId = 3, Name = "متابعة الطلب", SortOrder = 2, IsRequired = true, Weight = 2.0m, ExpectedDays = 30 },
                new WorkflowTemplateStep { Id = 10, StageId = 3, Name = "دفع الرسوم", SortOrder = 3, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 11, StageId = 3, Name = "عمل التعديلات", SortOrder = 4, IsRequired = true, Weight = 1.0m, ExpectedDays = 7 },
                new WorkflowTemplateStep { Id = 12, StageId = 3, Name = "استلام الطلب", SortOrder = 5, IsRequired = true, Weight = 0.5m, ExpectedDays = 3 },

                // تجهيز ملف الترخيص
                new WorkflowTemplateStep { Id = 13, StageId = 4, Name = "طباعة اللوحات", SortOrder = 1, IsRequired = true, Weight = 0.5m, ExpectedDays = 2 },
                new WorkflowTemplateStep { Id = 14, StageId = 4, Name = "الموقف التنفيذي", SortOrder = 2, IsRequired = true, Weight = 0.5m, ExpectedDays = 3 },
                new WorkflowTemplateStep { Id = 15, StageId = 4, Name = "تجهيز ملف الترخيص", SortOrder = 3, IsRequired = true, Weight = 1.5m, ExpectedDays = 5 },
                new WorkflowTemplateStep { Id = 16, StageId = 4, Name = "رفع الأوراق أونلاين", SortOrder = 4, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 17, StageId = 4, Name = "تقديم الملف الورقي", SortOrder = 5, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 18, StageId = 4, Name = "دفع رسوم الترخيص", SortOrder = 6, IsRequired = true, Weight = 0.5m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 19, StageId = 4, Name = "استلام الترخيص", SortOrder = 7, IsRequired = true, Weight = 1.0m, ExpectedDays = 7 }
            );

            // Seed Reconciliation Template (تصالح)
            var reconciliationTemplate = new WorkflowTemplate
            {
                Id = 2,
                Name = "قالب التصالح الافتراضي",
                Description = "قالب معياري لمعاملات التصالح",
                WorkflowTypeId = 2,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(reconciliationTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 5, TemplateId = 2, Name = "التحضير والمراجعة", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 6, TemplateId = 2, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 7, TemplateId = 2, Name = "متابعة الطلب", SortOrder = 3, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 8, TemplateId = 2, Name = "استلام القرار", SortOrder = 4, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 20, StageId = 5, Name = "مراجعة المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m, ExpectedDays = 3 },
                new WorkflowTemplateStep { Id = 21, StageId = 5, Name = "إعداد الملف", SortOrder = 2, IsRequired = true, Weight = 1.0m, ExpectedDays = 5 },
                new WorkflowTemplateStep { Id = 22, StageId = 6, Name = "تقديم للجهة المختصة", SortOrder = 1, IsRequired = true, Weight = 1.0m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 23, StageId = 6, Name = "دفع الرسوم", SortOrder = 2, IsRequired = true, Weight = 1.0m, ExpectedDays = 1 },
                new WorkflowTemplateStep { Id = 24, StageId = 7, Name = "متابعة المعاينة", SortOrder = 1, IsRequired = true, Weight = 1.0m, ExpectedDays = 14 },
                new WorkflowTemplateStep { Id = 25, StageId = 7, Name = "الرد على الملاحظات", SortOrder = 2, IsRequired = true, Weight = 1.0m, ExpectedDays = 7 },
                new WorkflowTemplateStep { Id = 26, StageId = 8, Name = "استلام قرار التصالح", SortOrder = 1, IsRequired = true, Weight = 1.0m, ExpectedDays = 3 }
            );

            // Seed Authorities
            modelBuilder.Entity<Authority>().HasData(
                new Authority { Id = 1, Name = "مكتب المهندس", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 2, Name = "نقابة المهندسين", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 3, Name = "الجهاز", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 4, Name = "الحماية المدنية", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 5, Name = "شركة التأمين", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 6, Name = "شركة الكهرباء", IsActive = true, CreatedAt = seedDate },
                new Authority { Id = 7, Name = "شركة المياه", IsActive = true, CreatedAt = seedDate }
            );

            // Seed Insurance Template (إعادة التغطية التأمينية)
            var insuranceTemplate = new WorkflowTemplate
            {
                Id = 3,
                Name = "قالب التغطية التأمينية الافتراضي",
                Description = "قالب معياري لمعاملات التغطية التأمينية",
                WorkflowTypeId = 3,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(insuranceTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 9, TemplateId = 3, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 10, TemplateId = 3, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 11, TemplateId = 3, Name = "استلام الوثيقة", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 27, StageId = 9, Name = "جمع المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 28, StageId = 9, Name = "إعداد الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 29, StageId = 10, Name = "تقديم لشركة التأمين", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 30, StageId = 10, Name = "دفع قسط التأمين", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 31, StageId = 11, Name = "استلام وثيقة التأمين", SortOrder = 1, IsRequired = true, Weight = 1.0m }
            );

            // Seed Excavation Template (تصريح الحفر)
            var excavationTemplate = new WorkflowTemplate
            {
                Id = 4,
                Name = "قالب تصريح الحفر الافتراضي",
                Description = "قالب معياري لمعاملات تصريح الحفر",
                WorkflowTypeId = 4,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(excavationTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 12, TemplateId = 4, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 13, TemplateId = 4, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 14, TemplateId = 4, Name = "استلام التصريح", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 32, StageId = 12, Name = "جسات التربة", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 33, StageId = 12, Name = "إعداد المخططات", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 34, StageId = 13, Name = "تقديم للجهة المختصة", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 35, StageId = 13, Name = "دفع الرسوم", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 36, StageId = 14, Name = "استلام تصريح الحفر", SortOrder = 1, IsRequired = true, Weight = 1.0m }
            );

            // Seed Mining Template (جواب التعدين)
            var miningTemplate = new WorkflowTemplate
            {
                Id = 5,
                Name = "قالب جواب التعدين الافتراضي",
                Description = "قالب معياري لمعاملات جواب التعدين",
                WorkflowTypeId = 5,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(miningTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 15, TemplateId = 5, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 16, TemplateId = 5, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 17, TemplateId = 5, Name = "استلام الجواب", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 37, StageId = 15, Name = "جمع المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 38, StageId = 15, Name = "إعداد الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 39, StageId = 16, Name = "تقديم لهيئة التعدين", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 40, StageId = 16, Name = "متابعة الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 41, StageId = 17, Name = "استلام جواب التعدين", SortOrder = 1, IsRequired = true, Weight = 1.0m }
            );

            // Seed Electricity Template (تقديم الكهرباء)
            var electricityTemplate = new WorkflowTemplate
            {
                Id = 6,
                Name = "قالب تقديم الكهرباء الافتراضي",
                Description = "قالب معياري لمعاملات تقديم الكهرباء",
                WorkflowTypeId = 6,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(electricityTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 18, TemplateId = 6, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 19, TemplateId = 6, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 20, TemplateId = 6, Name = "التركيب", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 42, StageId = 18, Name = "جمع المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 43, StageId = 18, Name = "إعداد الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 44, StageId = 19, Name = "تقديم لشركة الكهرباء", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 45, StageId = 19, Name = "دفع الرسوم", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 46, StageId = 20, Name = "جدولة التركيب", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 47, StageId = 20, Name = "تركيب العداد", SortOrder = 2, IsRequired = true, Weight = 1.0m }
            );

            // Seed Water Template (تقديم المياه)
            var waterTemplate = new WorkflowTemplate
            {
                Id = 7,
                Name = "قالب تقديم المياه الافتراضي",
                Description = "قالب معياري لمعاملات تقديم المياه",
                WorkflowTypeId = 7,
                Version = 1,
                IsActive = true,
                CreatedAt = seedDate
            };
            modelBuilder.Entity<WorkflowTemplate>().HasData(waterTemplate);

            modelBuilder.Entity<WorkflowTemplateStage>().HasData(
                new WorkflowTemplateStage { Id = 21, TemplateId = 7, Name = "التحضير", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 22, TemplateId = 7, Name = "تقديم الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStage { Id = 23, TemplateId = 7, Name = "التركيب", SortOrder = 3, IsRequired = true, Weight = 1.0m }
            );

            modelBuilder.Entity<WorkflowTemplateStep>().HasData(
                new WorkflowTemplateStep { Id = 48, StageId = 21, Name = "جمع المستندات", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 49, StageId = 21, Name = "إعداد الطلب", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 50, StageId = 22, Name = "تقديم لشركة المياه", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 51, StageId = 22, Name = "دفع الرسوم", SortOrder = 2, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 52, StageId = 23, Name = "جدولة التركيب", SortOrder = 1, IsRequired = true, Weight = 1.0m },
                new WorkflowTemplateStep { Id = 53, StageId = 23, Name = "تركيب العداد", SortOrder = 2, IsRequired = true, Weight = 1.0m }
            );
        }
    }
    public partial class AppDbContext
    {

        /// <summary>
        /// Seeds sample/dummy data for testing purposes
        /// Call this method when user clicks "Reset to Factory Defaults"
        /// </summary>
     }
}

// SiteDocumentReportService.cs
// [W5 — Phase 3, audit FULL-AUDIT.md §6.3 R3 / §2 P7]
// SiteReportService generates ONLY the client report. The project, stages and
// daily-logs reports existed solely as in-window placeholders in
// SiteReportsWindow. This service fills that gap: it generates those three
// reports as printable PDF documents (QuestPDF, same style/licence pattern as
// SiteReportService) and as plain text formatted through
// ProfessionalReportPrinter.FormatProfessionalReport for direct printing.
// It does NOT touch SiteReportService or the client report.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteDocumentReportService
    {
        private readonly AppDbContext _context;
        private const string OfficeName = "الحاوي للاستشارات الهندسية HCO";

        public SiteDocumentReportService(AppDbContext context)
        {
            _context = context;
            QuestPDF.Settings.License = LicenseType.Community;
        }

        // ---------------------------------------------------------------
        // Data loading (same queries SiteReportsWindow used for its counts)
        // ---------------------------------------------------------------

        private SiteProject LoadProject(int projectId)
        {
            var project = _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ResponsibleEngineer)
                .FirstOrDefault(p => p.Id == projectId);

            if (project == null)
                throw new Exception("المشروع غير موجود");

            return project;
        }

        private List<SiteProjectStage> LoadStages(int projectId)
        {
            return _context.SiteProjectStages
                .Where(s => s.ProjectId == projectId)
                .OrderBy(s => s.SortOrder)
                .ToList();
        }

        private List<SiteDailyLog> LoadDailyLogs(int projectId)
        {
            return _context.SiteDailyLogs
                .Where(dl => dl.ProjectId == projectId)
                .OrderByDescending(dl => dl.LogDate)
                .ToList();
        }

        // ---------------------------------------------------------------
        // Plain-text versions (for ProfessionalReportPrinter printing)
        // ---------------------------------------------------------------

        public string BuildProjectReportText(int projectId)
        {
            var project = LoadProject(projectId);
            var stages = LoadStages(projectId);
            var logs = LoadDailyLogs(projectId);

            var sb = new StringBuilder();
            sb.AppendLine($"تقرير المشروع: {project.ProjectName}");
            sb.AppendLine($"كود المشروع: {project.ProjectCode}");
            sb.AppendLine($"العميل: {project.Client?.OwnerName ?? "غير محدد"}");
            sb.AppendLine($"عنوان الموقع: {project.SiteAddress}");
            sb.AppendLine($"المدينة: {project.City ?? "غير محدد"}");
            sb.AppendLine($"رقم القطعة: {project.PieceNumber ?? "غير محدد"}");
            sb.AppendLine($"طبيعة العمل: {project.WorkNature ?? "غير محدد"}");
            sb.AppendLine($"الحالة: {project.Status}");
            sb.AppendLine($"نسبة الإنجاز: {project.ProgressPercentage}%");
            sb.AppendLine($"تاريخ العقد: {project.ContractDate?.ToString("dd/MM/yyyy") ?? "غير محدد"}");
            sb.AppendLine($"البدء المخطط: {project.PlannedStartDate?.ToString("dd/MM/yyyy") ?? "غير محدد"}");
            sb.AppendLine($"الانتهاء المخطط: {project.PlannedEndDate?.ToString("dd/MM/yyyy") ?? "غير محدد"}");
            sb.AppendLine($"المهندس المسؤول: {project.ResponsibleEngineer?.Name ?? "غير محدد"}");
            sb.AppendLine($"المقاول: {project.Contractor ?? "غير محدد"}");
            sb.AppendLine($"عدد المراحل: {stages.Count}");
            sb.AppendLine($"عدد اليوميات: {logs.Count}");
            if (!string.IsNullOrWhiteSpace(project.Description))
                sb.AppendLine($"الوصف: {project.Description}");
            if (!string.IsNullOrWhiteSpace(project.GeneralNotes))
                sb.AppendLine($"ملاحظات عامة: {project.GeneralNotes}");
            return sb.ToString();
        }

        public string BuildStagesReportText(int projectId)
        {
            var project = LoadProject(projectId);
            var stages = LoadStages(projectId);

            var headers = new[] { "#", "المرحلة", "الحالة", "نسبة الإنجاز", "الوزن", "البدء المخطط", "الانتهاء المخطط" };
            var data = stages.Select((s, i) => new[]
            {
                (i + 1).ToString(),
                s.StageName,
                s.Status,
                $"{s.ProgressPercentage}%",
                s.Weight.ToString("N0"),
                s.PlannedStartDate?.ToString("dd/MM/yyyy") ?? "غير محدد",
                s.PlannedEndDate?.ToString("dd/MM/yyyy") ?? "غير محدد"
            }).ToArray();

            var summary = $"المشروع: {project.ProjectName}\nعدد المراحل: {stages.Count}\nنسبة إنجاز المشروع: {project.ProgressPercentage}%";
            return ProfessionalReportPrinter.FormatProfessionalReport($"تقرير المراحل — {project.ProjectName}", headers, data, summary);
        }

        public string BuildDailyLogsReportText(int projectId)
        {
            var project = LoadProject(projectId);
            var logs = LoadDailyLogs(projectId);

            var headers = new[] { "التاريخ", "الأعمال المنجزة", "الأعمال الجارية", "العمالة", "المعدات", "الخامات" };
            var data = logs.Select(l => new[]
            {
                l.LogDate.ToString("dd/MM/yyyy"),
                Truncate(l.WorksCompleted),
                Truncate(l.WorksInProgress),
                Truncate(l.LaborTeams),
                Truncate(l.Equipment),
                Truncate(l.Materials)
            }).ToArray();

            var summary = $"المشروع: {project.ProjectName}\nعدد اليوميات: {logs.Count}";
            return ProfessionalReportPrinter.FormatProfessionalReport($"تقرير اليوميات — {project.ProjectName}", headers, data, summary);
        }

        private static string Truncate(string? value, int maxLength = 60)
        {
            if (string.IsNullOrWhiteSpace(value)) return "—";
            var singleLine = value.Replace("\r", " ").Replace("\n", " ").Trim();
            return singleLine.Length <= maxLength ? singleLine : singleLine.Substring(0, maxLength) + "…";
        }

        // ---------------------------------------------------------------
        // PDF versions (QuestPDF — imitates SiteReportService's usage)
        // ---------------------------------------------------------------

        public byte[] GenerateProjectReportPdf(int projectId)
        {
            var project = LoadProject(projectId);
            var stages = LoadStages(projectId);
            var logs = LoadDailyLogs(projectId);

            var document = QuestPDF.Fluent.Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Margin(30);
                    page.Header().Element(c => ComposeHeader(c, "تقرير المشروع", project));
                    page.Content().Column(column =>
                    {
                        column.Item().Border(1).BorderColor("#E5E7EB").Padding(20).Column(inner =>
                        {
                            inner.Item().AlignCenter().Text("معلومات المشروع").FontSize(16).Bold().FontColor("#2C3E50");
                            inner.Item().Height(15);
                            AddInfoLine(inner, $"كود المشروع: {project.ProjectCode}");
                            AddInfoLine(inner, $"العميل: {project.Client?.OwnerName ?? "غير محدد"}");
                            AddInfoLine(inner, $"عنوان الموقع: {project.SiteAddress}");
                            AddInfoLine(inner, $"المدينة: {project.City ?? "غير محدد"}");
                            AddInfoLine(inner, $"رقم القطعة: {project.PieceNumber ?? "غير محدد"}");
                            AddInfoLine(inner, $"طبيعة العمل: {project.WorkNature ?? "غير محدد"}");
                            AddInfoLine(inner, $"الحالة: {project.Status}");
                            AddInfoLine(inner, $"نسبة الإنجاز: {project.ProgressPercentage}%");
                            AddInfoLine(inner, $"تاريخ العقد: {project.ContractDate?.ToString("dd/MM/yyyy") ?? "غير محدد"}");
                            AddInfoLine(inner, $"البدء المخطط: {project.PlannedStartDate?.ToString("dd/MM/yyyy") ?? "غير محدد"}");
                            AddInfoLine(inner, $"الانتهاء المخطط: {project.PlannedEndDate?.ToString("dd/MM/yyyy") ?? "غير محدد"}");
                            AddInfoLine(inner, $"المهندس المسؤول: {project.ResponsibleEngineer?.Name ?? "غير محدد"}");
                            AddInfoLine(inner, $"المقاول: {project.Contractor ?? "غير محدد"}");
                            AddInfoLine(inner, $"عدد المراحل: {stages.Count}");
                            AddInfoLine(inner, $"عدد اليوميات: {logs.Count}");
                            if (!string.IsNullOrWhiteSpace(project.Description))
                                AddInfoLine(inner, $"الوصف: {project.Description}");
                            if (!string.IsNullOrWhiteSpace(project.GeneralNotes))
                                AddInfoLine(inner, $"ملاحظات عامة: {project.GeneralNotes}");
                        });
                    });
                    page.Footer().Element(ComposeFooter);
                });
            });

            return document.GeneratePdf();
        }

        public byte[] GenerateStagesReportPdf(int projectId)
        {
            var project = LoadProject(projectId);
            var stages = LoadStages(projectId);

            var document = QuestPDF.Fluent.Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Margin(30);
                    page.Header().Element(c => ComposeHeader(c, "تقرير المراحل", project));
                    page.Content().Column(column =>
                    {
                        column.Item().Border(1).BorderColor("#E5E7EB").Padding(20).Column(inner =>
                        {
                            inner.Item().AlignCenter().Text("المراحل").FontSize(16).Bold().FontColor("#2C3E50");
                            inner.Item().Height(15);

                            inner.Item().Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.ConstantColumn(40);
                                    columns.RelativeColumn(2);
                                    columns.RelativeColumn();
                                    columns.RelativeColumn();
                                    columns.RelativeColumn();
                                    columns.RelativeColumn();
                                    columns.RelativeColumn();
                                });

                                table.Header(header =>
                                {
                                    AddHeaderCell(header, "#");
                                    AddHeaderCell(header, "المرحلة");
                                    AddHeaderCell(header, "الحالة");
                                    AddHeaderCell(header, "نسبة الإنجاز");
                                    AddHeaderCell(header, "الوزن");
                                    AddHeaderCell(header, "البدء المخطط");
                                    AddHeaderCell(header, "الانتهاء المخطط");
                                });

                                int index = 1;
                                foreach (var stage in stages)
                                {
                                    AddBodyCell(table, (index++).ToString());
                                    AddBodyCell(table, stage.StageName);
                                    AddBodyCell(table, stage.Status);
                                    AddBodyCell(table, $"{stage.ProgressPercentage}%");
                                    AddBodyCell(table, stage.Weight.ToString("N0"));
                                    AddBodyCell(table, stage.PlannedStartDate?.ToString("dd/MM/yyyy") ?? "غير محدد");
                                    AddBodyCell(table, stage.PlannedEndDate?.ToString("dd/MM/yyyy") ?? "غير محدد");
                                }
                            });

                            inner.Item().Height(10);
                            inner.Item().Text($"نسبة إنجاز المشروع: {project.ProgressPercentage}%").FontSize(11);
                        });
                    });
                    page.Footer().Element(ComposeFooter);
                });
            });

            return document.GeneratePdf();
        }

        public byte[] GenerateDailyLogsReportPdf(int projectId)
        {
            var project = LoadProject(projectId);
            var logs = LoadDailyLogs(projectId);

            var document = QuestPDF.Fluent.Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Margin(30);
                    page.Header().Element(c => ComposeHeader(c, "تقرير اليوميات", project));
                    page.Content().Column(column =>
                    {
                        foreach (var log in logs)
                        {
                            column.Item().Border(1).BorderColor("#E5E7EB").Padding(15).Column(inner =>
                            {
                                inner.Item().Text($"التاريخ: {log.LogDate:dd/MM/yyyy}").FontSize(13).Bold().FontColor("#2C3E50");
                                inner.Item().Height(8);
                                if (!string.IsNullOrWhiteSpace(log.WorksCompleted))
                                    AddInfoLine(inner, $"الأعمال المنجزة: {log.WorksCompleted}", 11);
                                if (!string.IsNullOrWhiteSpace(log.WorksInProgress))
                                    AddInfoLine(inner, $"الأعمال الجارية: {log.WorksInProgress}", 11);
                                if (!string.IsNullOrWhiteSpace(log.LaborTeams))
                                    AddInfoLine(inner, $"العمالة: {log.LaborTeams}", 11);
                                if (!string.IsNullOrWhiteSpace(log.Equipment))
                                    AddInfoLine(inner, $"المعدات: {log.Equipment}", 11);
                                if (!string.IsNullOrWhiteSpace(log.Materials))
                                    AddInfoLine(inner, $"الخامات: {log.Materials}", 11);
                                if (!string.IsNullOrWhiteSpace(log.TechnicalNotes))
                                    AddInfoLine(inner, $"ملاحظات فنية: {log.TechnicalNotes}", 11);
                                if (!string.IsNullOrWhiteSpace(log.Problems))
                                    AddInfoLine(inner, $"مشاكل: {log.Problems}", 11);
                                if (!string.IsNullOrWhiteSpace(log.RequiredActions))
                                    AddInfoLine(inner, $"إجراءات مطلوبة: {log.RequiredActions}", 11);
                                if (!string.IsNullOrWhiteSpace(log.RecordedByUser))
                                    AddInfoLine(inner, $"سجّلها: {log.RecordedByUser}", 11);
                            });
                            column.Item().Height(10);
                        }

                        if (logs.Count == 0)
                        {
                            column.Item().AlignCenter().Text("لا توجد يوميات مسجلة لهذا المشروع").FontSize(12).FontColor("#7F8C8D");
                        }
                    });
                    page.Footer().Element(ComposeFooter);
                });
            });

            return document.GeneratePdf();
        }

        // ---------------------------------------------------------------
        // Shared QuestPDF composition helpers (style mirrors SiteReportService)
        // ---------------------------------------------------------------

        private static void ComposeHeader(IContainer container, string reportTitle, SiteProject project)
        {
            container.AlignCenter().Column(column =>
            {
                column.Item().Text(OfficeName).FontSize(22).Bold().FontColor("#2C3E50");
                column.Item().Text(reportTitle).FontSize(14).FontColor("#7F8C8D");
                column.Item().Text($"المشروع: {project.ProjectName}").FontSize(12).FontColor("#34495E");
                column.Item().Text(DateTime.Now.ToString("dd/MM/yyyy HH:mm")).FontSize(12).FontColor("#7F8C8D");
            });
        }

        private static void ComposeFooter(IContainer container)
        {
            container.AlignCenter().Row(row =>
            {
                row.RelativeItem().Text("© 2024 الحاوي للاستشارات الهندسية HCO - جميع الحقوق محفوظة").FontSize(9).FontColor("#7F8C8D");
                row.RelativeItem().Text("تقرير متابعة المشاريع").FontSize(9).FontColor("#7F8C8D");
            });
        }

        private static void AddInfoLine(ColumnDescriptor column, string text, float fontSize = 12)
        {
            column.Item().Text(text).FontSize(fontSize);
            column.Item().Height(5);
        }

        private static void AddHeaderCell(TableCellDescriptor header, string text)
        {
            header.Cell().Element(c => c.Background("#2C3E50").Padding(5)).Text(text).FontSize(10).Bold().FontColor(Colors.White);
        }

        private static void AddBodyCell(TableDescriptor table, string text)
        {
            table.Cell().Element(c => c.BorderBottom(1).BorderColor("#E5E7EB").Padding(5)).Text(text).FontSize(10);
        }
    }
}

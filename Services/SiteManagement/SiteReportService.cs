// SiteReportService.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models;
using ClosedXML.Excel;
using DocFormat = DocumentFormat.OpenXml;
using DocFormatPackaging = DocumentFormat.OpenXml.Packaging;
using DocFormatWord = DocumentFormat.OpenXml.Wordprocessing;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public class SiteReportService
    {
        private readonly AppDbContext _context;
        private readonly SiteAttachmentService _attachmentService;
        private static bool _fileTypesUpdated = false;

        public SiteReportService(AppDbContext context, SiteAttachmentService attachmentService)
        {
            _context = context;
            _attachmentService = attachmentService;
            QuestPDF.Settings.License = LicenseType.Community;

            // تحديث أنواع الملفات الموجودة مرة واحدة فقط
            if (!_fileTypesUpdated)
            {
                try
                {
                    _attachmentService.UpdateExistingFileTypesAsync().GetAwaiter().GetResult();
                    _fileTypesUpdated = true;
                }
                catch
                {
                    // تجاهل الأخطاء في حالة فشل التحديث
                }
            }
        }

        public byte[] GenerateClientReport(int projectId, bool includeAttachments, bool includeNotes, bool includeDailyLogs, bool includeFinancial, string format = "pdf")
        {
            if (format == "excel")
            {
                return GenerateClientReportExcel(projectId, includeAttachments, includeNotes, includeDailyLogs, includeFinancial);
            }
            else if (format == "word")
            {
                return GenerateClientReportWord(projectId, includeAttachments, includeNotes, includeDailyLogs, includeFinancial);
            }
            else // PDF
            {
                return GenerateClientReportPdf(projectId, includeAttachments, includeNotes, includeDailyLogs, includeFinancial);
            }
        }

        public byte[] GenerateClientReportPdf(int projectId, bool includeAttachments, bool includeNotes, bool includeDailyLogs, bool includeFinancial)
        {
            var project = _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ResponsibleEngineer)
                .Include(p => p.SupervisionContract)
                .FirstOrDefault(p => p.Id == projectId);

            if (project == null)
                throw new Exception("المشروع غير موجود");

            var clientData = _context.Clients.FirstOrDefault(c => c.ID == project.ClientId);
            var contractData = _context.ProfessionalSupervisionContracts
                .Include(sc => sc.Client)
                .Include(sc => sc.Engineer)
                .FirstOrDefault(sc => sc.ID == project.SupervisionContractId);
            var contractorData = _context.SuppliersOrContractors.FirstOrDefault(s => s.ID == project.ContractorId);

            var stages = _context.SiteProjectStages
                .Where(s => s.ProjectId == projectId)
                .OrderBy(s => s.SortOrder)
                .ToList();

            List<SiteDailyLog> dailyLogs = new List<SiteDailyLog>();
            if (includeDailyLogs)
            {
                dailyLogs = _context.SiteDailyLogs
                    .Where(dl => dl.ProjectId == projectId)
                    .OrderByDescending(dl => dl.LogDate)
                    .ToList();
            }

            List<SiteAttachment> attachments = new List<SiteAttachment>();
            if (includeAttachments)
            {
                attachments = _context.SiteAttachments
                    .Where(a => a.ProjectId == projectId && a.FileType.Contains("image"))
                    .OrderByDescending(a => a.UploadedAt)
                    .ToList();
            }

            List<SiteNote> notes = new List<SiteNote>();
            if (includeNotes)
            {
                notes = _context.SiteNotes
                    .Where(n => n.ProjectId == projectId)
                    .OrderByDescending(n => n.CreatedAt)
                    .ToList();
            }

            // بيانات المكتب من الإعدادات
            var officeName = "الحاوي للاستشارات الهندسية HCO"; // افتراضي

            // التدفق المالي
            decimal? clientBalance = null;
            if (includeFinancial && clientData != null)
            {
                clientBalance = clientData.Balance;
            }

            // أتعاب الإشراف (تُعرض مع القسم المالي)
            var feeData = includeFinancial ? LoadSupervisionFeesData(project, stages) : null;

            var document = QuestPDF.Fluent.Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Margin(30);

                    // Header
                    page.Header().Element(c => ComposeHeader(c, officeName, project));

                    // Content
                    page.Content().Element(container =>
                    {
                        container.Column(column =>
                        {
                            // معلومات العميل وبيانات الأرض
                            column.Item().Element(c => ComposeClientInfo(c, clientData, contractData, contractorData));
                            
                            column.Item().Height(20);

                            // معلومات المشروع
                            column.Item().Element(c => ComposeProjectInfo(c, project, stages));

                            column.Item().Height(20);

                            // المراحل
                            column.Item().Element(c => ComposeStagesInfo(c, stages));

                            // الصور من المرفقات
                            if (includeAttachments && attachments.Any())
                            {
                                column.Item().Height(20);
                                column.Item().Element(c => ComposeImagesInfo(c, attachments));
                            }

                            // التدفق المالي
                            if (includeFinancial && clientBalance.HasValue)
                            {
                                column.Item().Height(20);
                                column.Item().Element(c => ComposeFinancialInfo(c, clientBalance.Value));
                            }

                            // أتعاب الإشراف والمبالغ المدفوعة نيابةً عن العميل
                            if (includeFinancial && feeData != null)
                            {
                                column.Item().Height(20);
                                column.Item().Element(c => ComposeSupervisionFeesInfo(c, feeData));
                            }

                            // الملاحظات
                            if (includeNotes && notes.Any())
                            {
                                column.Item().Height(20);
                                column.Item().Element(c => ComposeNotesInfo(c, notes));
                            }

                            // التواريخ المهمة في الأسفل
                            column.Item().Height(20);
                            column.Item().Element(c => ComposeImportantDates(c, project, contractData));
                        });
                    });

                    // Footer
                    page.Footer().Element(ComposeFooter);
                });
            });

            return document.GeneratePdf();
        }

        public byte[] GenerateClientReportWord(int projectId, bool includeAttachments, bool includeNotes, bool includeDailyLogs, bool includeFinancial)
        {
            var project = _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ResponsibleEngineer)
                .Include(p => p.SupervisionContract)
                .FirstOrDefault(p => p.Id == projectId);

            if (project == null)
                throw new Exception("المشروع غير موجود");

            var clientData = _context.Clients.FirstOrDefault(c => c.ID == project.ClientId);
            var contractData = _context.ProfessionalSupervisionContracts
                .Include(sc => sc.Client)
                .Include(sc => sc.Engineer)
                .FirstOrDefault(sc => sc.ID == project.SupervisionContractId);
            var contractorData = _context.SuppliersOrContractors.FirstOrDefault(s => s.ID == project.ContractorId);

            var stages = _context.SiteProjectStages
                .Where(s => s.ProjectId == projectId)
                .OrderBy(s => s.SortOrder)
                .ToList();

            // تحميل الصور فقط إذا تم طلبها
            List<SiteAttachment> imageAttachments = new List<SiteAttachment>();
            if (includeAttachments)
            {
                imageAttachments = _context.SiteAttachments
                    .Where(a => a.ProjectId == projectId && a.FileType.Contains("image"))
                    .OrderByDescending(a => a.UploadedAt)
                    .ToList();
            }

            // تحميل الملاحظات فقط إذا تم طلبها
            List<SiteNote> wordNotes = new List<SiteNote>();
            if (includeNotes)
            {
                wordNotes = _context.SiteNotes
                    .Where(n => n.ProjectId == projectId)
                    .OrderByDescending(n => n.CreatedAt)
                    .ToList();
            }

            // تحميل رصيد العميل فقط إذا تم طلبه
            decimal? clientBalance = null;
            if (includeFinancial && clientData != null)
            {
                clientBalance = clientData.Balance;
            }

            // أتعاب الإشراف (تُعرض مع القسم المالي)
            var feeData = includeFinancial ? LoadSupervisionFeesData(project, stages) : null;

            using (var memoryStream = new MemoryStream())
            {
                using (var wordDocument = DocFormatPackaging.WordprocessingDocument.Create(memoryStream, DocFormat.WordprocessingDocumentType.Document))
                {
                    var mainPart = wordDocument.AddMainDocumentPart();
                    mainPart.Document = new DocFormatWord.Document();
                    var body = mainPart.Document.AppendChild(new DocFormatWord.Body());

                    // Header
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text("الحاوي للاستشارات الهندسية HCO"))));
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text("تقرير متابعة المشروع"))));
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"المشروع: {project.ProjectName}"))));
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"التاريخ: {DateTime.Now:dd/MM/yyyy HH:mm}"))));
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(""))));

                    // معلومات العميل
                    var run1 = new DocFormatWord.Run();
                    run1.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                    run1.AppendChild(new DocFormatWord.Text("معلومات العميل وبيانات الأرض"));
                    body.AppendChild(new DocFormatWord.Paragraph(run1));
                    
                    if (clientData != null)
                    {
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"اسم العميل: {clientData.OwnerName}"))));
                        var landInfo = $"رقم القطعة: {clientData.PieceNumber ?? "غير متوفر"} | الحي: {clientData.NeighborhoodNumber ?? "غير متوفر"} | المجاورة: {clientData.DistrictNumber ?? "غير متوفر"} | المدينة: {clientData.PieceCity ?? "غير متوفر"} | المحافظة: {clientData.PieceGovernorate ?? "غير متوفر"}";
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(landInfo))));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"العنوان: {clientData.Address ?? "غير متوفر"}"))));
                    }

                    if (contractData != null)
                    {
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"عقد الإشراف: {contractData.ContractNumber ?? "غير محدد"}"))));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"تاريخ العقد: {contractData.ContractDate:dd/MM/yyyy}"))));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"المهندس المسؤول: {contractData.Engineer?.Name ?? "غير محدد"}"))));
                    }

                    if (contractorData != null)
                    {
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"المقاول: {contractorData.Name} - هاتف: {contractorData.PhoneNumber ?? "غير متوفر"}"))));
                    }
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(""))));

                    // معلومات المشروع
                    var run2 = new DocFormatWord.Run();
                    run2.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                    run2.AppendChild(new DocFormatWord.Text("معلومات المشروع"));
                    body.AppendChild(new DocFormatWord.Paragraph(run2));
                    
                    string projectStatus = project.Status;
                    if (stages.Any(s => s.Status == "قيد التنفيذ"))
                        projectStatus = "قيد التنفيذ";
                    else if (stages.Any(s => s.Status == "متوقفة"))
                        projectStatus = "متوقفة";
                    else if (stages.All(s => s.Status == "مكتملة"))
                        projectStatus = "مكتملة";
                    else if (stages.All(s => s.Status == "لم تبدأ"))
                        projectStatus = "لم تبدأ";

                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"الحالة: {projectStatus}"))));
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"نسبة الإنجاز: {project.ProgressPercentage}%"))));
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"نوع المشروع: {project.ProjectType?.ToString() ?? "غير محدد"}"))));
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(""))));

                    // المراحل
                    var run3 = new DocFormatWord.Run();
                    run3.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                    run3.AppendChild(new DocFormatWord.Text("المراحل"));
                    body.AppendChild(new DocFormatWord.Paragraph(run3));
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text("# | المرحلة | تاريخ البدء | المدة | الحالة | تاريخ الانتهاء"))));
                    
                    foreach (var stage in stages)
                    {
                        var startDate = stage.ActualStartDate?.ToString("dd/MM/yyyy") ?? stage.PlannedStartDate?.ToString("dd/MM/yyyy") ?? "غير محدد";
                        var duration = stage.PlannedDurationDays.HasValue ? $"{stage.PlannedDurationDays.Value} يوم" : "غير محدد";
                        
                        string endDate = "غير محدد";
                        if (stage.ActualEndDate.HasValue)
                            endDate = stage.ActualEndDate.Value.ToString("dd/MM/yyyy");
                        else if (stage.PlannedEndDate.HasValue)
                            endDate = stage.PlannedEndDate.Value.ToString("dd/MM/yyyy");
                        else if (stage.PlannedStartDate.HasValue && stage.PlannedDurationDays.HasValue)
                            endDate = stage.PlannedStartDate.Value.AddDays(stage.PlannedDurationDays.Value).ToString("dd/MM/yyyy");

                        var stageInfo = $"{stages.IndexOf(stage) + 1} | {stage.StageName} | {startDate} | {duration} | {stage.Status} | {endDate}";
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(stageInfo))));
                    }
                    body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(""))));

                    // صور المشروع
                    if (imageAttachments.Any())
                    {
                        var run5 = new DocFormatWord.Run();
                        run5.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                        run5.AppendChild(new DocFormatWord.Text("صور المشروع"));
                        body.AppendChild(new DocFormatWord.Paragraph(run5));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"عدد الصور: {imageAttachments.Count}"))));
                        
                        foreach (var attachment in imageAttachments.Take(4))
                        {
                            body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"- {attachment.FileName} (تاريخ الرفع: {attachment.UploadedAt:dd/MM/yyyy})"))));
                            if (!string.IsNullOrEmpty(attachment.Description))
                                body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"  ملاحظات: {attachment.Description}"))));
                        }
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(""))));
                    }

                    // الملاحظات
                    if (wordNotes.Any())
                    {
                        var run6 = new DocFormatWord.Run();
                        run6.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                        run6.AppendChild(new DocFormatWord.Text("الملاحظات"));
                        body.AppendChild(new DocFormatWord.Paragraph(run6));
                        
                        foreach (var note in wordNotes.Take(5))
                        {
                            body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"- {note.Title}"))));
                            body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"  {note.Details}"))));
                            body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"  التاريخ: {note.CreatedAt:dd/MM/yyyy} - الحالة: {note.Status}"))));
                        }
                    }

                    // التدفق المالي
                    if (includeFinancial && clientBalance.HasValue)
                    {
                        var run7 = new DocFormatWord.Run();
                        run7.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                        run7.AppendChild(new DocFormatWord.Text("التدفق المالي"));
                        body.AppendChild(new DocFormatWord.Paragraph(run7));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"رصيد العميل: {clientBalance.Value:N2} ج.م"))));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(""))));
                    }

                    // أتعاب الإشراف والمبالغ المدفوعة نيابةً عن العميل — نفس أرقام PDF/Excel (من SupervisionFeeService)
                    if (includeFinancial && feeData != null)
                    {
                        var runFees = new DocFormatWord.Run();
                        runFees.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                        runFees.AppendChild(new DocFormatWord.Text("أتعاب الإشراف"));
                        body.AppendChild(new DocFormatWord.Paragraph(runFees));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"عقد الإشراف: {feeData.ContractNumber} — نوع الأتعاب: {feeData.KindText}"))));
                        foreach (var stageRow in feeData.StageRows)
                        {
                            body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"أتعاب مستحقة — {stageRow.StageName}: {stageRow.Accrued:N2} ج.م"))));
                        }
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"إجمالي الأتعاب المستحقة: {feeData.AccruedFees:N2} ج.م"))));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"المحصّل: {feeData.CollectedFees:N2} ج.م"))));
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"المتبقي: {feeData.RemainingFees:N2} ج.م"))));

                        if (feeData.HasRecoverable)
                        {
                            var runRec = new DocFormatWord.Run();
                            runRec.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                            runRec.AppendChild(new DocFormatWord.Text("مبالغ مدفوعة نيابةً عن العميل"));
                            body.AppendChild(new DocFormatWord.Paragraph(runRec));
                            body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"مدفوع نيابةً عن العميل: {feeData.RecoverablePaid:N2} ج.م"))));
                            body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"المسترد: {feeData.RecoverableCollected:N2} ج.م"))));
                            body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"المتبقي: {feeData.RecoverableRemaining:N2} ج.م"))));
                        }
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text(""))));
                    }

                    // التواريخ المهمة
                    var run4 = new DocFormatWord.Run();
                    run4.AppendChild(new DocFormatWord.RunProperties(new DocFormatWord.Bold()));
                    run4.AppendChild(new DocFormatWord.Text("التواريخ المهمة"));
                    body.AppendChild(new DocFormatWord.Paragraph(run4));
                    if (contractData != null)
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"تاريخ التعاقد: {contractData.ContractDate:dd/MM/yyyy}"))));
                    else
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text("تاريخ التعاقد: غير محدد"))));
                    
                    if (project.PlannedStartDate.HasValue)
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"تاريخ بدء التنفيذ: {project.PlannedStartDate.Value:dd/MM/yyyy}"))));
                    else
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text("تاريخ بدء التنفيذ: غير محدد"))));
                    
                    if (project.PlannedEndDate.HasValue)
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text($"تاريخ التسليم المخطط: {project.PlannedEndDate.Value:dd/MM/yyyy}"))));
                    else
                        body.AppendChild(new DocFormatWord.Paragraph(new DocFormatWord.Run(new DocFormatWord.Text("تاريخ التسليم المخطط: غير محدد"))));
                }

                return memoryStream.ToArray();
            }
        }

        public byte[] GenerateClientReportExcel(int projectId, bool includeAttachments, bool includeNotes, bool includeDailyLogs, bool includeFinancial)
        {
            var project = _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ResponsibleEngineer)
                .Include(p => p.SupervisionContract)
                .FirstOrDefault(p => p.Id == projectId);

            if (project == null)
                throw new Exception("المشروع غير موجود");

            var clientData = _context.Clients.FirstOrDefault(c => c.ID == project.ClientId);
            var contractData = _context.ProfessionalSupervisionContracts
                .Include(sc => sc.Client)
                .Include(sc => sc.Engineer)
                .FirstOrDefault(sc => sc.ID == project.SupervisionContractId);
            var contractorData = _context.SuppliersOrContractors.FirstOrDefault(s => s.ID == project.ContractorId);

            var stages = _context.SiteProjectStages
                .Where(s => s.ProjectId == projectId)
                .OrderBy(s => s.SortOrder)
                .ToList();

            // تحميل الصور فقط إذا تم طلبها
            List<SiteAttachment> imageAttachments = new List<SiteAttachment>();
            if (includeAttachments)
            {
                imageAttachments = _context.SiteAttachments
                    .Where(a => a.ProjectId == projectId && a.FileType.Contains("image"))
                    .OrderByDescending(a => a.UploadedAt)
                    .ToList();
            }

            // تحميل الملاحظات فقط إذا تم طلبها
            List<SiteNote> excelNotes = new List<SiteNote>();
            if (includeNotes)
            {
                excelNotes = _context.SiteNotes
                    .Where(n => n.ProjectId == projectId)
                    .OrderByDescending(n => n.CreatedAt)
                    .ToList();
            }

            decimal? clientBalance = null;
            if (includeFinancial && clientData != null)
            {
                clientBalance = clientData.Balance;
            }

            // أتعاب الإشراف (تُعرض مع القسم المالي)
            var feeData = includeFinancial ? LoadSupervisionFeesData(project, stages) : null;

            using (var workbook = new XLWorkbook())
            {
                var worksheet = workbook.Worksheets.Add("تقرير المشروع");
                
                int row = 1;
                
                // Header
                worksheet.Cell(row, 1).Value = "الحاوي للاستشارات الهندسية HCO";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 16;
                row++;
                
                worksheet.Cell(row, 1).Value = "تقرير متابعة المشروع";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 14;
                row++;
                
                worksheet.Cell(row, 1).Value = $"المشروع: {project.ProjectName}";
                row++;
                worksheet.Cell(row, 1).Value = $"التاريخ: {DateTime.Now:dd/MM/yyyy HH:mm}";
                row += 2;

                // معلومات العميل
                worksheet.Cell(row, 1).Value = "معلومات العميل وبيانات الأرض";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                row++;
                
                if (clientData != null)
                {
                    worksheet.Cell(row, 1).Value = $"اسم العميل: {clientData.OwnerName}";
                    row++;
                    
                    var landInfo = $"رقم القطعة: {clientData.PieceNumber ?? "غير متوفر"} | الحي: {clientData.NeighborhoodNumber ?? "غير متوفر"} | المجاورة: {clientData.DistrictNumber ?? "غير متوفر"} | المدينة: {clientData.PieceCity ?? "غير متوفر"} | المحافظة: {clientData.PieceGovernorate ?? "غير متوفر"}";
                    worksheet.Cell(row, 1).Value = landInfo;
                    row++;
                    
                    worksheet.Cell(row, 1).Value = $"العنوان: {clientData.Address ?? "غير متوفر"}";
                    row++;
                }

                if (contractData != null)
                {
                    worksheet.Cell(row, 1).Value = $"عقد الإشراف: {contractData.ContractNumber ?? "غير محدد"}";
                    row++;
                    worksheet.Cell(row, 1).Value = $"تاريخ العقد: {contractData.ContractDate:dd/MM/yyyy}";
                    row++;
                    worksheet.Cell(row, 1).Value = $"المهندس المسؤول: {contractData.Engineer?.Name ?? "غير محدد"}";
                    row++;
                }

                if (contractorData != null)
                {
                    worksheet.Cell(row, 1).Value = $"المقاول: {contractorData.Name} - هاتف: {contractorData.PhoneNumber ?? "غير متوفر"}";
                    row++;
                }
                row++;

                // معلومات المشروع
                worksheet.Cell(row, 1).Value = "معلومات المشروع";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                row++;
                
                string projectStatus = project.Status;
                if (stages.Any(s => s.Status == "قيد التنفيذ"))
                    projectStatus = "قيد التنفيذ";
                else if (stages.Any(s => s.Status == "متوقفة"))
                    projectStatus = "متوقفة";
                else if (stages.All(s => s.Status == "مكتملة"))
                    projectStatus = "مكتملة";
                else if (stages.All(s => s.Status == "لم تبدأ"))
                    projectStatus = "لم تبدأ";

                worksheet.Cell(row, 1).Value = $"الحالة: {projectStatus}";
                row++;
                worksheet.Cell(row, 1).Value = $"نسبة الإنجاز: {project.ProgressPercentage}%";
                row++;
                worksheet.Cell(row, 1).Value = $"نوع المشروع: {project.ProjectType?.ToString() ?? "غير محدد"}";
                row++;

                // المراحل
                worksheet.Cell(row, 1).Value = "المراحل";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                row++;
                
                worksheet.Cell(row, 1).Value = "#";
                worksheet.Cell(row, 2).Value = "المرحلة";
                worksheet.Cell(row, 3).Value = "تاريخ البدء";
                worksheet.Cell(row, 4).Value = "المدة";
                worksheet.Cell(row, 5).Value = "الحالة";
                worksheet.Cell(row, 6).Value = "تاريخ الانتهاء";
                worksheet.Range(row, 1, row, 6).Style.Font.Bold = true;
                row++;

                foreach (var stage in stages)
                {
                    var startDate = stage.ActualStartDate?.ToString("dd/MM/yyyy") ?? stage.PlannedStartDate?.ToString("dd/MM/yyyy") ?? "غير محدد";
                    var duration = stage.PlannedDurationDays.HasValue ? $"{stage.PlannedDurationDays.Value} يوم" : "غير محدد";
                    
                    string endDate = "غير محدد";
                    if (stage.ActualEndDate.HasValue)
                        endDate = stage.ActualEndDate.Value.ToString("dd/MM/yyyy");
                    else if (stage.PlannedEndDate.HasValue)
                        endDate = stage.PlannedEndDate.Value.ToString("dd/MM/yyyy");
                    else if (stage.PlannedStartDate.HasValue && stage.PlannedDurationDays.HasValue)
                        endDate = stage.PlannedStartDate.Value.AddDays(stage.PlannedDurationDays.Value).ToString("dd/MM/yyyy");

                    worksheet.Cell(row, 1).Value = stages.IndexOf(stage) + 1;
                    worksheet.Cell(row, 2).Value = stage.StageName;
                    worksheet.Cell(row, 3).Value = startDate;
                    worksheet.Cell(row, 4).Value = duration;
                    worksheet.Cell(row, 5).Value = stage.Status;
                    worksheet.Cell(row, 6).Value = endDate;
                    row++;
                }

                // التواريخ المهمة
                worksheet.Cell(row, 1).Value = "التواريخ المهمة";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                row++;
                
                if (contractData != null)
                    worksheet.Cell(row, 1).Value = $"تاريخ التعاقد: {contractData.ContractDate:dd/MM/yyyy}";
                else
                    worksheet.Cell(row, 1).Value = "تاريخ التعاقد: غير محدد";
                row++;
                
                if (project.PlannedStartDate.HasValue)
                    worksheet.Cell(row, 1).Value = $"تاريخ بدء التنفيذ: {project.PlannedStartDate.Value:dd/MM/yyyy}";
                else
                    worksheet.Cell(row, 1).Value = "تاريخ بدء التنفيذ: غير محدد";
                row++;
                
                if (project.PlannedEndDate.HasValue)
                    worksheet.Cell(row, 1).Value = $"تاريخ التسليم المخطط: {project.PlannedEndDate.Value:dd/MM/yyyy}";
                else
                    worksheet.Cell(row, 1).Value = "تاريخ التسليم المخطط: غير محدد";
                row++;

                // التدفق المالي
                if (includeFinancial && clientBalance.HasValue)
                {
                    worksheet.Cell(row, 1).Value = "التدفق المالي";
                    worksheet.Cell(row, 1).Style.Font.Bold = true;
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;

                    worksheet.Cell(row, 1).Value = $"رصيد العميل: {clientBalance.Value:N2} ج.م";
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;
                }

                // أتعاب الإشراف والمبالغ المدفوعة نيابةً عن العميل — نفس أرقام PDF/Word (من SupervisionFeeService)
                if (includeFinancial && feeData != null)
                {
                    worksheet.Cell(row, 1).Value = "أتعاب الإشراف";
                    worksheet.Cell(row, 1).Style.Font.Bold = true;
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;

                    worksheet.Cell(row, 1).Value = $"عقد الإشراف: {feeData.ContractNumber} — نوع الأتعاب: {feeData.KindText}";
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;

                    foreach (var stageRow in feeData.StageRows)
                    {
                        worksheet.Cell(row, 1).Value = $"أتعاب مستحقة — {stageRow.StageName}: {stageRow.Accrued:N2} ج.م";
                        worksheet.Range(row, 1, row, 6).Merge();
                        row++;
                    }

                    worksheet.Cell(row, 1).Value = $"إجمالي الأتعاب المستحقة: {feeData.AccruedFees:N2} ج.م";
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;
                    worksheet.Cell(row, 1).Value = $"المحصّل: {feeData.CollectedFees:N2} ج.م";
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;
                    worksheet.Cell(row, 1).Value = $"المتبقي: {feeData.RemainingFees:N2} ج.م";
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;

                    if (feeData.HasRecoverable)
                    {
                        worksheet.Cell(row, 1).Value = "مبالغ مدفوعة نيابةً عن العميل";
                        worksheet.Cell(row, 1).Style.Font.Bold = true;
                        worksheet.Range(row, 1, row, 6).Merge();
                        row++;

                        worksheet.Cell(row, 1).Value = $"مدفوع نيابةً عن العميل: {feeData.RecoverablePaid:N2} ج.م";
                        worksheet.Range(row, 1, row, 6).Merge();
                        row++;
                        worksheet.Cell(row, 1).Value = $"المسترد: {feeData.RecoverableCollected:N2} ج.م";
                        worksheet.Range(row, 1, row, 6).Merge();
                        row++;
                        worksheet.Cell(row, 1).Value = $"المتبقي: {feeData.RecoverableRemaining:N2} ج.م";
                        worksheet.Range(row, 1, row, 6).Merge();
                        row++;
                    }
                    row++;
                }

                // صور المشروع
                if (imageAttachments.Any())
                {
                    worksheet.Cell(row, 1).Value = "صور المشروع";
                    worksheet.Cell(row, 1).Style.Font.Bold = true;
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;
                    
                    worksheet.Cell(row, 1).Value = $"عدد الصور: {imageAttachments.Count}";
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;
                    
                    foreach (var attachment in imageAttachments.Take(4))
                    {
                        worksheet.Cell(row, 1).Value = $"- {attachment.FileName}";
                        worksheet.Cell(row, 2).Value = $"تاريخ الرفع: {attachment.UploadedAt:dd/MM/yyyy}";
                        worksheet.Cell(row, 3).Value = attachment.Description ?? "لا يوجد";
                        worksheet.Range(row, 1, row, 6).Merge();
                        row++;
                    }
                    row++;
                }

                // الملاحظات
                if (excelNotes.Any())
                {
                    worksheet.Cell(row, 1).Value = "الملاحظات";
                    worksheet.Cell(row, 1).Style.Font.Bold = true;
                    worksheet.Range(row, 1, row, 6).Merge();
                    row++;
                    
                    foreach (var note in excelNotes.Take(5))
                    {
                        worksheet.Cell(row, 1).Value = $"- {note.Title}";
                        worksheet.Cell(row, 2).Value = note.Details;
                        worksheet.Cell(row, 3).Value = $"{note.CreatedAt:dd/MM/yyyy} - {note.Status}";
                        worksheet.Range(row, 1, row, 6).Merge();
                        row++;
                    }
                }

                worksheet.Columns().AdjustToContents();

                using (var memoryStream = new MemoryStream())
                {
                    workbook.SaveAs(memoryStream);
                    return memoryStream.ToArray();
                }
            }
        }

        private void ComposeHeader(IContainer container, string officeName, SiteProject project)
        {
            container.AlignCenter().Column(column =>
            {
                column.Item().Text(officeName)
                    .FontSize(22)
                    .Bold()
                    .FontColor("#2C3E50");
                
                column.Item().Text("تقرير متابعة المشروع")
                    .FontSize(14)
                    .FontColor("#7F8C8D");
                
                column.Item().Text($"المشروع: {project.ProjectName}")
                    .FontSize(12)
                    .FontColor("#34495E");
                
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text(DateTime.Now.ToString("dd/MM/yyyy"))
                        .FontSize(12)
                        .FontColor("#7F8C8D");
                    row.RelativeItem().Text(DateTime.Now.ToString("HH:mm"))
                        .FontSize(12)
                        .FontColor("#7F8C8D");
                });
            });
        }

        private void ComposeClientInfo(IContainer container, Client? clientData, ProfessionalSupervisionContract? contractData, SupplierOrContractor? contractorData)
        {
            container.Border(1).BorderColor("#E5E7EB").Padding(20).Column(column =>
            {
                column.Item().AlignCenter().Row(row =>
                {
                    row.RelativeItem().Text("معلومات العميل وبيانات الأرض")
                        .FontSize(16)
                        .Bold()
                        .FontColor("#2C3E50");
                });
                column.Item().Height(15);

                if (clientData != null)
                {
                    column.Item().AlignCenter().Text($"اسم العميل: {clientData.OwnerName}").FontSize(12);
                    column.Item().Height(5);
                    
                    // دمج بيانات الأرض في سطر واحد
                    var landInfo = $"رقم القطعة: {clientData.PieceNumber ?? "غير متوفر"} | الحي: {clientData.NeighborhoodNumber ?? "غير متوفر"} | المجاورة: {clientData.DistrictNumber ?? "غير متوفر"} | المدينة: {clientData.PieceCity ?? "غير متوفر"} | المحافظة: {clientData.PieceGovernorate ?? "غير متوفر"}";
                    column.Item().AlignCenter().Text(landInfo).FontSize(12);
                    column.Item().Height(5);
                    
                    column.Item().AlignCenter().Text($"العنوان: {clientData.Address ?? "غير متوفر"}").FontSize(12);
                }

                if (contractData != null)
                {
                    column.Item().Height(15);
                    column.Item().AlignCenter().Text($"عقد الإشراف: {contractData.ContractNumber ?? "غير محدد"}").FontSize(12);
                    column.Item().AlignCenter().Text($"تاريخ العقد: {contractData.ContractDate:dd/MM/yyyy}").FontSize(12);
                    column.Item().AlignCenter().Text($"المهندس المسؤول: {contractData.Engineer?.Name ?? "غير محدد"}").FontSize(12);
                }

                if (contractorData != null)
                {
                    column.Item().Height(15);
                    column.Item().AlignCenter().Text($"المقاول: {contractorData.Name} - هاتف: {contractorData.PhoneNumber ?? "غير متوفر"}").FontSize(12);
                }
            });
        }

        private void ComposeProjectInfo(IContainer container, SiteProject project, List<SiteProjectStage> stages)
        {
            // تحديد الحالة الصحيحة بناءً على المراحل
            string projectStatus = project.Status;
            if (stages.Any(s => s.Status == "قيد التنفيذ"))
            {
                projectStatus = "قيد التنفيذ";
            }
            else if (stages.Any(s => s.Status == "متوقفة"))
            {
                projectStatus = "متوقفة";
            }
            else if (stages.All(s => s.Status == "مكتملة"))
            {
                projectStatus = "مكتملة";
            }
            else if (stages.All(s => s.Status == "لم تبدأ"))
            {
                projectStatus = "لم تبدأ";
            }

            container.Border(1).BorderColor("#E5E7EB").Padding(20).Column(column =>
            {
                column.Item().AlignCenter().Text("معلومات المشروع").FontSize(16).Bold().FontColor("#2C3E50");
                column.Item().Height(15);

                column.Item().AlignCenter().Text($"الحالة: {projectStatus}").FontSize(12);
                column.Item().AlignCenter().Text($"نسبة الإنجاز: {project.ProgressPercentage}%").FontSize(12);
                column.Item().Height(5);
                
                column.Item().AlignCenter().Text($"نوع المشروع: {project.ProjectType?.ToString() ?? "غير محدد"}").FontSize(12);
            });
        }

        private void ComposeStagesInfo(IContainer container, List<SiteProjectStage> stages)
        {
            container.Border(1).BorderColor("#E5E7EB").Padding(20).Column(column =>
            {
                column.Item().AlignCenter().Text("المراحل").FontSize(16).Bold().FontColor("#2C3E50");
                column.Item().Height(15);

                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(50);
                        columns.RelativeColumn(2);
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                    });

                    table.Header(header =>
                    {
                        header.Cell().Element(c => c.Background("#2C3E50").Padding(5)).Text("#").FontSize(10).Bold().FontColor(Colors.White);
                        header.Cell().Element(c => c.Background("#2C3E50").Padding(5)).Text("المرحلة").FontSize(10).Bold().FontColor(Colors.White);
                        header.Cell().Element(c => c.Background("#2C3E50").Padding(5)).Text("تاريخ البدء").FontSize(10).Bold().FontColor(Colors.White);
                        header.Cell().Element(c => c.Background("#2C3E50").Padding(5)).Text("المدة").FontSize(10).Bold().FontColor(Colors.White);
                        header.Cell().Element(c => c.Background("#2C3E50").Padding(5)).Text("الحالة").FontSize(10).Bold().FontColor(Colors.White);
                        header.Cell().Element(c => c.Background("#2C3E50").Padding(5)).Text("تاريخ الانتهاء").FontSize(10).Bold().FontColor(Colors.White);
                    });

                    foreach (var stage in stages)
                    {
                        var startDate = stage.ActualStartDate?.ToString("dd/MM/yyyy") ?? stage.PlannedStartDate?.ToString("dd/MM/yyyy") ?? "غير محدد";
                        var duration = stage.PlannedDurationDays.HasValue ? $"{stage.PlannedDurationDays.Value} يوم" : "غير محدد";
                        
                        // حساب تاريخ الانتهاء
                        string endDate = "غير محدد";
                        if (stage.ActualEndDate.HasValue)
                        {
                            endDate = stage.ActualEndDate.Value.ToString("dd/MM/yyyy");
                        }
                        else if (stage.PlannedEndDate.HasValue)
                        {
                            endDate = stage.PlannedEndDate.Value.ToString("dd/MM/yyyy");
                        }
                        else if (stage.PlannedStartDate.HasValue && stage.PlannedDurationDays.HasValue)
                        {
                            endDate = stage.PlannedStartDate.Value.AddDays(stage.PlannedDurationDays.Value).ToString("dd/MM/yyyy");
                        }

                        table.Cell().Element(c => c.BorderBottom(1).BorderColor("#E5E7EB").Padding(5)).Text($"{stages.IndexOf(stage) + 1}").FontSize(10);
                        table.Cell().Element(c => c.BorderBottom(1).BorderColor("#E5E7EB").Padding(5)).Text(stage.StageName).FontSize(10);
                        table.Cell().Element(c => c.BorderBottom(1).BorderColor("#E5E7EB").Padding(5)).Text(startDate).FontSize(10);
                        table.Cell().Element(c => c.BorderBottom(1).BorderColor("#E5E7EB").Padding(5)).Text(duration).FontSize(10);
                        table.Cell().Element(c => c.BorderBottom(1).BorderColor("#E5E7EB").Padding(5)).Text(stage.Status).FontSize(10);
                        table.Cell().Element(c => c.BorderBottom(1).BorderColor("#E5E7EB").Padding(5)).Text(endDate).FontSize(10);
                    }
                });
            });
        }

        private void ComposeImagesInfo(IContainer container, List<SiteAttachment> attachments)
        {
            container.Border(1).BorderColor("#E5E7EB").Padding(20).Column(column =>
            {
                column.Item().AlignCenter().Text("صور المشروع").FontSize(16).Bold().FontColor("#2C3E50");
                column.Item().Height(15);

                column.Item().AlignCenter().Text($"عدد الصور: {attachments.Count}").FontSize(12).FontColor("#7F8C8D");
                column.Item().Height(10);

                // عرض الصور في شبكة 2x2
                var imageList = attachments.Take(4).ToList();
                for (int i = 0; i < imageList.Count; i += 2)
                {
                    column.Item().Row(row =>
                    {
                        // الصورة الأولى في الصف
                        if (i < imageList.Count)
                        {
                            var img1 = imageList[i];
                            row.RelativeItem().AlignCenter().Column(col =>
                            {
                                if (!string.IsNullOrEmpty(img1.FilePath) && File.Exists(img1.FilePath))
                                {
                                    try
                                    {
                                        col.Item().Width(120).Height(90).Image(img1.FilePath);
                                    }
                                    catch
                                    {
                                        col.Item().Width(120).Height(90).Border(1).BorderColor("#E5E7EB")
                                            .AlignCenter().AlignMiddle().Text("غير متوفر").FontSize(10);
                                    }
                                }
                                else
                                {
                                    col.Item().Width(120).Height(90).Border(1).BorderColor("#E5E7EB")
                                        .AlignCenter().AlignMiddle().Text("غير متوفر").FontSize(10);
                                }
                                col.Item().Height(5);
                                col.Item().AlignCenter().Text(img1.FileName).FontSize(8).Bold();
                                col.Item().AlignCenter().Text($"{img1.UploadedAt:dd/MM/yyyy}").FontSize(7).FontColor("#7F8C8D");
                            });
                        }

                        // الصورة الثانية في الصف
                        if (i + 1 < imageList.Count)
                        {
                            var img2 = imageList[i + 1];
                            row.RelativeItem().AlignCenter().Column(col =>
                            {
                                if (!string.IsNullOrEmpty(img2.FilePath) && File.Exists(img2.FilePath))
                                {
                                    try
                                    {
                                        col.Item().Width(120).Height(90).Image(img2.FilePath);
                                    }
                                    catch
                                    {
                                        col.Item().Width(120).Height(90).Border(1).BorderColor("#E5E7EB")
                                            .AlignCenter().AlignMiddle().Text("غير متوفر").FontSize(10);
                                    }
                                }
                                else
                                {
                                    col.Item().Width(120).Height(90).Border(1).BorderColor("#E5E7EB")
                                        .AlignCenter().AlignMiddle().Text("غير متوفر").FontSize(10);
                                }
                                col.Item().Height(5);
                                col.Item().AlignCenter().Text(img2.FileName).FontSize(8).Bold();
                                col.Item().AlignCenter().Text($"{img2.UploadedAt:dd/MM/yyyy}").FontSize(7).FontColor("#7F8C8D");
                            });
                        }
                    });
                    column.Item().Height(10);
                }
            });
        }

        // ===== قسم أتعاب الإشراف في كشف حساب العميل (v1.3.00) =====
        // كل الأرقام تأتي من SupervisionFeeService عبر هذا المُحمّل الواحد،
        // حتى تتطابق صيغ التقرير الثلاث (PDF / Word / Excel) رقمًا برقم (خطر S5).

        private class SupervisionFeesReportData
        {
            public string ContractNumber = string.Empty;
            public string KindText = string.Empty;
            public List<(string StageName, decimal Accrued)> StageRows = new();
            public decimal AccruedFees;
            public decimal CollectedFees;
            public decimal RemainingFees;
            public bool HasRecoverable;
            public decimal RecoverablePaid;
            public decimal RecoverableCollected;
            public decimal RecoverableRemaining;
        }

        private SupervisionFeesReportData? LoadSupervisionFeesData(SiteProject project, List<SiteProjectStage> stages)
        {
            if (!project.SupervisionContractId.HasValue) return null;
            try
            {
                var feeService = new SupervisionFeeService(_context);
                var summary = feeService.GetContractFeeSummaryAsync(project.SupervisionContractId.Value)
                    .GetAwaiter().GetResult();
                var contract = _context.ProfessionalSupervisionContracts
                    .FirstOrDefault(c => c.ID == project.SupervisionContractId.Value);

                var data = new SupervisionFeesReportData
                {
                    ContractNumber = contract?.ContractNumber ?? "غير محدد",
                    AccruedFees = summary.AccruedFees,
                    CollectedFees = summary.CollectedFees,
                    RemainingFees = summary.RemainingFees,
                    RecoverablePaid = summary.RecoverablePaid,
                    RecoverableCollected = summary.RecoverableCollected,
                    RecoverableRemaining = summary.RecoverableRemaining,
                    HasRecoverable = summary.Kind == SupervisionContractKind.Service
                                     || summary.RecoverablePaid != 0m
                                     || summary.RecoverableCollected != 0m,
                    KindText = summary.Kind switch
                    {
                        SupervisionContractKind.Percentage => $"نسبة مئوية ({contract?.FeesPercentage ?? 0m}%)",
                        SupervisionContractKind.FixedAmount => "مبلغ ثابت",
                        SupervisionContractKind.Service => "عقد خدمة",
                        _ => contract?.FeesType ?? "غير محدد"
                    }
                };

                foreach (var stage in stages)
                {
                    if (summary.AccruedPerStage.TryGetValue(stage.Id, out var accrued) && accrued != 0m)
                        data.StageRows.Add((stage.StageName, accrued));
                }
                return data;
            }
            catch
            {
                // قسم الأتعاب إضافي — فشل تحميله لا يُسقط التقرير كله
                return null;
            }
        }

        private void ComposeSupervisionFeesInfo(IContainer container, SupervisionFeesReportData data)
        {
            container.Border(1).BorderColor("#E5E7EB").Padding(20).Column(column =>
            {
                column.Item().AlignCenter().Text("أتعاب الإشراف").FontSize(16).Bold().FontColor("#2C3E50");
                column.Item().Height(15);

                column.Item().AlignCenter().Text($"عقد الإشراف: {data.ContractNumber} — نوع الأتعاب: {data.KindText}").FontSize(12);
                foreach (var row in data.StageRows)
                {
                    column.Item().AlignCenter().Text($"أتعاب مستحقة — {row.StageName}: {row.Accrued:N2} ج.م").FontSize(12);
                }
                column.Item().AlignCenter().Text($"إجمالي الأتعاب المستحقة: {data.AccruedFees:N2} ج.م").FontSize(12).Bold();
                column.Item().AlignCenter().Text($"المحصّل: {data.CollectedFees:N2} ج.م").FontSize(12);
                column.Item().AlignCenter().Text($"المتبقي: {data.RemainingFees:N2} ج.م").FontSize(12).Bold();

                if (data.HasRecoverable)
                {
                    column.Item().Height(15);
                    column.Item().AlignCenter().Text("مبالغ مدفوعة نيابةً عن العميل").FontSize(14).Bold().FontColor("#2C3E50");
                    column.Item().AlignCenter().Text($"مدفوع نيابةً عن العميل: {data.RecoverablePaid:N2} ج.م").FontSize(12);
                    column.Item().AlignCenter().Text($"المسترد: {data.RecoverableCollected:N2} ج.م").FontSize(12);
                    column.Item().AlignCenter().Text($"المتبقي: {data.RecoverableRemaining:N2} ج.م").FontSize(12).Bold();
                }
            });
        }

        private void ComposeFinancialInfo(IContainer container, decimal balance)
        {
            container.Border(1).BorderColor("#E5E7EB").Padding(20).Column(column =>
            {
                column.Item().AlignCenter().Text("التدفق المالي").FontSize(16).Bold().FontColor("#2C3E50");
                column.Item().Height(15);

                column.Item().AlignCenter().Row(row =>
                {
                    row.RelativeItem().Text($"رصيد العميل: {balance:N2} ج.م").FontSize(14).Bold();
                });
            });
        }

        private void ComposeNotesInfo(IContainer container, List<SiteNote> notes)
        {
            container.Border(1).BorderColor("#E5E7EB").Padding(20).Column(column =>
            {
                column.Item().AlignCenter().Text("الملاحظات").FontSize(16).Bold().FontColor("#2C3E50");
                column.Item().Height(15);

                foreach (var note in notes.Take(5))
                {
                    column.Item().AlignCenter().BorderBottom(1).BorderColor("#E5E7EB").Padding(10)
                        .Column(col =>
                        {
                            col.Item().AlignCenter().Text(note.Title).FontSize(11).Bold();
                            col.Item().AlignCenter().Text(note.Details).FontSize(10);
                            col.Item().AlignCenter().Text($"{note.CreatedAt:dd/MM/yyyy HH:mm} - الحالة: {note.Status}").FontSize(9).FontColor("#7F8C8D");
                        });
                }
            });
        }

        private void ComposeFooter(IContainer container)
        {
            container.AlignCenter().Row(row =>
            {
                row.RelativeItem().Text("© 2024 الحاوي للاستشارات الهندسية HCO - جميع الحقوق محفوظة")
                    .FontSize(9)
                    .FontColor("#7F8C8D");
                
                row.RelativeItem().Text("تقرير متابعة المشاريع")
                    .FontSize(9)
                    .FontColor("#7F8C8D");
            });
        }

        private void ComposeImportantDates(IContainer container, SiteProject project, ProfessionalSupervisionContract? contractData)
        {
            container.Border(1).BorderColor("#E5E7EB").Padding(20).Column(column =>
            {
                column.Item().AlignCenter().Text("التواريخ المهمة").FontSize(16).Bold().FontColor("#2C3E50");
                column.Item().Height(15);

                if (contractData != null)
                    column.Item().AlignCenter().Text($"تاريخ التعاقد: {contractData.ContractDate:dd/MM/yyyy}").FontSize(12);
                else
                    column.Item().AlignCenter().Text($"تاريخ التعاقد: غير محدد").FontSize(12);
                
                if (project.PlannedStartDate.HasValue)
                    column.Item().AlignCenter().Text($"تاريخ بدء التنفيذ: {project.PlannedStartDate.Value:dd/MM/yyyy}").FontSize(12);
                else
                    column.Item().AlignCenter().Text($"تاريخ بدء التنفيذ: غير محدد").FontSize(12);
                
                if (project.PlannedEndDate.HasValue)
                    column.Item().AlignCenter().Text($"تاريخ التسليم المخطط: {project.PlannedEndDate.Value:dd/MM/yyyy}").FontSize(12);
                else
                    column.Item().AlignCenter().Text($"تاريخ التسليم المخطط: غير محدد").FontSize(12);
            });
        }
    }
}

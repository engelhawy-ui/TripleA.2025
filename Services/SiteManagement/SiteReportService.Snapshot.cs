// SiteReportService.Snapshot.cs
// جزء من SiteReportService: تحميل لقطة التقرير من EF واختيار عقد الترخيص ونص الأدوار — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public partial class SiteReportService
    {
        private SiteReportData LoadSnapshot(int projectId, SiteReportKind kind, SiteReportOptions options)
        {
            var project = _context.SiteProjects
                .Include(p => p.Client)
                .Include(p => p.ResponsibleEngineer)
                .Include(p => p.SupervisionContract)
                .Include(p => p.ProjectType)
                .FirstOrDefault(p => p.Id == projectId);
            if (project == null)
                throw new InvalidOperationException("المشروع غير موجود.");

            var clientData = _context.Clients.FirstOrDefault(c => c.ID == project.ClientId);
            // رصيد العميل بتعريف ملخص الأرصدة من الحركات نفسها؛ خاصية
            // Client.Balance تعتمد على مجموعة Transactions المحمّلة،
            // وهي غير محمّلة هنا فكانت تعيد صفرًا دائمًا في التقرير.
            // مرآة أتعاب الإشراف (SupervisionFeeAccrual) قيد مستحق على
            // العميل فيُخصم من رصيده هنا — وهي ليست دخل مكتب ولا
            // مصروفه، والدخل يبقى الأتعاب المحصّلة (وارد) فقط.
            decimal ClientTxSum(params TransactionType[] types)
                => clientData == null ? 0m
                    : FinancialSummaryService
                        .DeduplicateChangeOrderMirrors(
                            _context.Transactions
                                .Where(t => t.ClientId == clientData.ID
                                            && types.Contains(t.Type))
                                .ToList())
                        .Sum(t => t.Amount);
            var clientIncome = ClientTxSum(TransactionType.Income);
            var clientExpenses = ClientTxSum(
                TransactionType.Expense, TransactionType.CostOfPurchase);
            var clientFeeMirrors = ClientTxSum(
                TransactionType.SupervisionFeeAccrual);
            var clientBalance = clientIncome - clientExpenses - clientFeeMirrors;
            var contractData = project.SupervisionContractId.HasValue
                ? _context.ProfessionalSupervisionContracts
                    .Include(sc => sc.Engineer)
                    .FirstOrDefault(sc => sc.ID == project.SupervisionContractId.Value)
                : null;
            var contractorData = project.ContractorId.HasValue
                ? _context.SuppliersOrContractors.FirstOrDefault(s => s.ID == project.ContractorId.Value)
                : null;

            var stages = _context.SiteProjectStages
                .Where(s => s.ProjectId == projectId)
                .OrderBy(s => s.SortOrder)
                .ToList();

            var data = new SiteReportData
            {
                ProjectName = project.ProjectName,
                ProjectCode = project.ProjectCode,
                // حالة العرض مشتقة من المراحل بنفس منطق قائمة
                // المشاريع، لا الحالة المخزنة وحدها: مشروع اكتملت
                // مراحله أو بعضها لا يُعرض «لم تبدأ» في التقرير
                // و«جارٍ» في القائمة.
                // من المراحل النهائية فقط كالقائمة والإحصائيات؛
                // ومشروع متوقف صراحة بلا مرحلة جارية تبقى حالته
                // «متوقفة» في اللقطة ولو اكتملت مراحله المسجلة،
                // حتى لا يحوّلها الاشتقاق إلى «مكتملة» في التقرير
                // ويضيع التوقف قبل وصوله لبانيي التقرير.
                Status = project.Status == "متوقفة"
                         && !stages.Any(s => s.Status == "قيد التنفيذ")
                    ? "متوقفة"
                    : SiteProjectService.DeriveDisplayStatus(
                        stages, project.Status),
                ProgressPercentage = project.ProgressPercentage,
                ProjectTypeName = project.ProjectType?.TypeName,
                SiteAddress = project.SiteAddress,
                City = project.City,
                PieceNumber = project.PieceNumber,
                WorkNature = project.WorkNature,
                ContractDate = project.ContractDate,
                PlannedStartDate = project.PlannedStartDate,
                PlannedEndDate = project.PlannedEndDate,
                ResponsibleEngineerName = project.ResponsibleEngineer?.Name,
                ContractorName = project.Contractor,
                Description = project.Description,
                GeneralNotes = project.GeneralNotes,
                Client = clientData == null ? null : new SiteReportClientInfo
                {
                    OwnerName = clientData.OwnerName,
                    PieceNumber = clientData.PieceNumber,
                    NeighborhoodNumber = clientData.NeighborhoodNumber,
                    DistrictNumber = clientData.DistrictNumber,
                    PieceCity = clientData.PieceCity,
                    PieceGovernorate = clientData.PieceGovernorate,
                    Address = clientData.Address,
                    Balance = clientBalance,
                    IncomeTotal = clientIncome,
                    ExpenseTotal = clientExpenses,
                    FeeAccrualMirrorTotal = clientFeeMirrors,
                    HasOtherSiteProjects = _context.SiteProjects.Any(p =>
                        p.ClientId == clientData.ID && p.Id != project.Id),
                    Model = clientData.Model,
                    LandArea = clientData.LandArea,
                    PhoneNumber = clientData.PhoneNumber,
                    FloorsText = BuildFloorsText(clientData, stages, project.WorkNature)
                },
                Contract = contractData == null ? null : new SiteReportContractInfo
                {
                    ContractNumber = contractData.ContractNumber,
                    ContractDate = contractData.ContractDate,
                    EngineerName = contractData.Engineer?.Name
                },
                ContractorContact = contractorData == null ? null : new SiteReportContractorInfo
                {
                    Name = contractorData.Name,
                    PhoneNumber = contractorData.PhoneNumber
                },
                Stages = stages.Select(s => new SiteReportStage
                {
                    Id = s.Id,
                    StageName = s.StageName,
                    Status = s.Status,
                    ProgressPercentage = s.ProgressPercentage,
                    Weight = s.Weight,
                    PlannedStartDate = s.PlannedStartDate,
                    PlannedEndDate = s.PlannedEndDate,
                    PlannedDurationDays = s.PlannedDurationDays,
                    ActualStartDate = s.ActualStartDate,
                    ActualEndDate = s.ActualEndDate,
                    Contractor = s.Contractor
                }).ToList(),
                LastClientReportIssuedAt = project.LastClientReportIssuedAt,
                CoverImageBytes = TryReadPhotoBytes(project.CoverImagePath)
            };

            // حالة الترخيص لقطعة هذا المشروع تحديدًا: أحدث عقد
            // للعميل قد يخص قطعة أخرى فلا يُنسب لهذا المشروع.
            // بلا رقم قطعة معروف أو بلا عقد مطابق للقطعة يُحذف
            // السطر بدل عرض ترخيص قطعة غيرها.
            var licenseCandidates = _context.ProfessionalLicenseContracts
                .Where(c => c.ClientId == project.ClientId)
                .ToList();
            var license = SelectLicenseForPlot(
                licenseCandidates,
                project.PieceNumber ?? clientData?.PieceNumber,
                clientData?.DistrictNumber,
                clientData?.NeighborhoodNumber);
            if (license != null)
            {
                data.LicenseStatusText =
                    $"عقد ترخيص/خدمة للقطعة رقم {license.ContractNumber}" +
                    (string.IsNullOrWhiteSpace(license.ServiceType)
                        ? string.Empty
                        : $" — {license.ServiceType}");
            }

            // سجل التوقفات كاملًا لتقرير العميل (السبب يُحجب في الباني
            // إن عُلّم غير ظاهر؛ المدة والحالة تظهران دائمًا).
            if (kind == SiteReportKind.Client)
            {
                var stageNames = stages.ToDictionary(s => s.Id, s => s.StageName);
                data.Pauses = _context.SiteStagePauses
                    .Where(pause => pause.ProjectId == projectId)
                    .OrderBy(pause => pause.PauseStartTime)
                    .ToList()
                    .Select(pause => new SiteReportPause
                    {
                        StageName = stageNames.TryGetValue(pause.StageId, out var name)
                            ? name : "مرحلة غير معروفة",
                        PauseStartTime = pause.PauseStartTime,
                        ResumeTime = pause.ResumeTime,
                        PauseReason = pause.PauseReason,
                        AdditionalDescription = pause.AdditionalDescription,
                        ShowReasonToClient = pause.ShowReasonToClient,
                        IsExcludedFromDuration = pause.IsExcludedFromDuration
                    })
                    .ToList();
            }

            data.DailyLogsCount = _context.SiteDailyLogs.Count(dl => dl.ProjectId == projectId);
            var wantLogs = kind == SiteReportKind.DailyLogs
                || kind == SiteReportKind.Project
                || (kind == SiteReportKind.Client && options.IncludeDailyLogs);
            if (wantLogs)
            {
                var stageNames = stages.ToDictionary(s => s.Id, s => s.StageName);
                var logsQuery = _context.SiteDailyLogs
                    .Where(dl => dl.ProjectId == projectId);
                // تقرير العميل: اليوميات المعتمدة فقط، وملخص أعمالها لا
                // نصها الخام (سد تسريب المشاكل والملاحظات الفنية).
                if (kind == SiteReportKind.Client)
                    logsQuery = logsQuery.Where(dl => dl.LogStatus == "معتمدة");
                data.DailyLogs = logsQuery
                    .OrderByDescending(dl => dl.LogDate)
                    .ToList()
                    .Select(dl => new SiteReportDailyLog
                    {
                        LogDate = dl.LogDate,
                        WorksCompleted = dl.WorksCompleted,
                        WorksInProgress = dl.WorksInProgress,
                        LaborTeams = dl.LaborTeams,
                        Equipment = dl.Equipment,
                        Materials = dl.Materials,
                        TechnicalNotes = dl.TechnicalNotes,
                        Problems = dl.Problems,
                        RequiredActions = dl.RequiredActions,
                        RecordedByUser = dl.RecordedByUser,
                        LogStatus = dl.LogStatus,
                        StageName = dl.StageId.HasValue
                                    && stageNames.TryGetValue(dl.StageId.Value, out var stageName)
                            ? stageName : null
                    })
                    .ToList();
            }

            if (kind == SiteReportKind.Client && options.IncludeNotes)
            {
                // الظاهرة للعميل فقط من الاستعلام، والباني يفلتر مجددًا.
                data.Notes = _context.SiteNotes
                    .Where(n => n.ProjectId == projectId && n.IsClientVisible
                                && !n.IsSnag)
                    .OrderByDescending(n => n.CreatedAt)
                    .ToList()
                    .Select(n => new SiteReportNote
                    {
                        Title = n.Title,
                        Details = n.Details,
                        CreatedAt = n.CreatedAt,
                        Status = n.Status,
                        IsClientVisible = n.IsClientVisible,
                        IsSnag = n.IsSnag,
                        Category = string.IsNullOrWhiteSpace(n.Category)
                            ? SiteNoteCategories.General : n.Category,
                        Priority = n.Priority,
                        DueDate = n.DueDate,
                        AssignedTo = n.AssignedTo,
                        ClosedAt = n.ClosedAt,
                        StageName = n.StageId.HasValue
                            ? stages.FirstOrDefault(s => s.Id == n.StageId.Value)?.StageName
                            : null
                    })
                    .ToList();
            }

            if (kind == SiteReportKind.Client)
            {
                // أوامر تغيير معتمدة مختارة للظهور لكل أمر
                // (بند 7): الحالة مشتقة من الأحداث، والتوقيع
                // ودليله لا يدخلان اللقطة أصلًا.
                var orders = _context.ChangeOrders
                    .Where(o => o.ProjectId == projectId)
                    .OrderBy(o => o.Number).ThenBy(o => o.Id)
                    .ToList();
                if (orders.Count > 0)
                {
                    var display = DisplayNumbers.For(
                        orders, o => o.Id, o => (int?)o.Number,
                        o => o.CreatedAtUtc, "CO");
                    var orderIds = orders.Select(o => o.Id).ToList();
                    var orderEvents = _context.ChangeOrderEvents
                        .Where(e => orderIds.Contains(e.ChangeOrderId))
                        .ToList();
                    var orderLines = _context.ChangeOrderLines
                        .Where(l => orderIds.Contains(l.ChangeOrderId))
                        .ToList();
                    data.ChangeOrders = orders
                        .Select(o => new
                        {
                            Order = o,
                            Derived = ChangeOrderLogic.Derive(
                                orderEvents.Where(
                                    e => e.ChangeOrderId == o.Id),
                                o.State)
                        })
                        .Where(x => x.Order.ShowInClientReport
                            && ChangeOrderStates
                                .CountsInAdjustedEstimate(
                                    x.Derived.State))
                        .Select(x => new SiteReportChangeOrder
                        {
                            NumberText = display.TryGetValue(
                                x.Order.Id, out var d)
                                ? d.Display
                                : $"CO-{x.Order.Number:000}",
                            Title = x.Order.Title,
                            State = x.Derived.State,
                            NetAmount = ChangeOrderLogic.Totals(
                                orderLines.Where(l =>
                                    l.ChangeOrderId == x.Order.Id)).Net,
                            DurationEffectDays =
                                x.Order.DurationEffectDays,
                            ApprovedAt = x.Derived.ApprovedAtUtc
                                ?.ToLocalTime(),
                            StageName = x.Order.StageId.HasValue
                                ? stages.FirstOrDefault(st =>
                                    st.Id == x.Order.StageId.Value)
                                    ?.StageName
                                : null,
                            ShowInClientReport = true
                        })
                        .ToList();
                }
            }

            if (kind == SiteReportKind.Client && options.IncludeAttachments)
            {
                // كل الصور بلا قصّ. مرفق قديم بلا FileType يُعرَف بامتداده
                // (بدل تعديل قاعدة البيانات من مسار تقرير كما كان يحدث).
                var visibleNoteIds = _context.SiteNotes
                    .Where(n => n.ProjectId == projectId && n.IsClientVisible
                                && !n.IsSnag)
                    .Select(n => n.Id).ToList();
                // صورة مرفقة بيومية غير معتمدة لا تصل للعميل تلقائيًا؛
                // اختيار صريح بالإظهار وحده يتجاوز ذلك.
                var approvedLogIds = _context.SiteDailyLogs
                    .Where(dl => dl.ProjectId == projectId && dl.LogStatus == "معتمدة")
                    .Select(dl => dl.Id).ToList();
                var attachments = _context.SiteAttachments
                    .Where(a => a.ProjectId == projectId &&
                        (a.NoteId == null || visibleNoteIds.Contains(a.NoteId.Value)) &&
                        (a.DailyLogId == null
                         || approvedLogIds.Contains(a.DailyLogId.Value)
                         || a.ShowInClientReport == true))
                    .OrderByDescending(a => a.UploadedAt)
                    .ToList()
                    .Where(IsImageAttachment)
                    .ToList();

                // بيانات وصفية لكل الصور (العدد يظهر في التقرير)،
                // وبايتات الملفات تُقرأ للصور المختارة كلها بلا سقف
                // عددي — سقف 12 السابق أخفى أحدث مرحلتين كاملتين.
                var photoPaths = new Dictionary<SiteReportPhoto, string?>();
                data.Photos = attachments.Select(a =>
                {
                    var stage = a.StageId.HasValue
                        ? stages.FirstOrDefault(s => s.Id == a.StageId.Value)
                        : null;
                    var photo = new SiteReportPhoto
                    {
                        FileName = a.FileName,
                        UploadedAt = a.UploadedAt,
                        Description = a.Description,
                        StageName = stage?.StageName,
                        StageStatus = stage?.Status,
                        ShowInClientReport = a.ShowInClientReport
                    };
                    photoPaths[photo] = ResolvePhotoPath(
                        a.FilePath, a.ThumbnailPath, a.FileName,
                        clientData?.OwnerName, clientData?.ClientCode);
                    return photo;
                }).ToList();
                foreach (var selected in
                         ClientProjectReportBuilder.SelectPhotos(data))
                {
                    var (bytes, capturedAt) = TryReadPhoto(
                        photoPaths.TryGetValue(selected, out var path)
                            ? path : null);
                    selected.ImageBytes = bytes;
                    selected.CapturedAt = capturedAt;
                }
            }

            // المالية لتقرير العميل عند طلبها، ولتقرير المشروع دائمًا:
            // تكاليف المشروع ومنها دفع العميل المباشر والأتعاب المستحقة
            // وإجمالي تحمل العميل أسطر مستقلة في التقريرين.
            // الأتعاب تُحمَّل لتقرير العميل دائمًا (نوع الأتعاب في بيانات
            // المشروع والمقارنة)، وقسم الحسابات نفسه يخضع لخيار التصدير
            // في الباني فلا تظهر أرقام إن أُطفئ.
            if (kind == SiteReportKind.Project || kind == SiteReportKind.Client)
            {
                data.Fees = LoadSupervisionFees(project, stages, out var failed);
                data.FeesLoadFailed = failed;
                data.ProjectCosts = LoadProjectCosts(project, data.Fees, failed);
            }

            return data;
        }

        /// <summary>
        /// عقد الترخيص/الخدمة الخاص بقطعة المشروع: تطابق رقم القطعة
        /// شرط، والحي/المجاورة إن وُجدا في الطرفين لا يتعارضان.
        /// الأحدث بين المطابقين فقط — عقد قطعة أخرى للعميل نفسه
        /// لا يُعرض في تقرير هذا المشروع أبدًا.
        /// </summary>
        // district هو الحي (DistrictNumber في شاشة إدخال العميل)
        // وneighborhood هي المجاورة (NeighborhoodNumber) — بنفس
        // اتجاه حقلي العقد PlotDistrict/PlotNeighborhood، لا معكوسين.
        internal static ProfessionalLicenseContract? SelectLicenseForPlot(
            IEnumerable<ProfessionalLicenseContract> candidates,
            string? pieceNumber, string? district, string? neighborhood)
        {
            var pieceKey = NormalizePlotKey(pieceNumber);
            if (pieceKey.Length == 0)
                return null;
            var districtKey = NormalizePlotKey(district);
            var neighborhoodKey = NormalizePlotKey(neighborhood);
            return candidates
                .Where(c => NormalizePlotKey(c.PlotNumber) == pieceKey)
                .Where(c => districtKey.Length == 0
                            || NormalizePlotKey(c.PlotDistrict).Length == 0
                            || NormalizePlotKey(c.PlotDistrict) == districtKey)
                .Where(c => neighborhoodKey.Length == 0
                            || NormalizePlotKey(c.PlotNeighborhood).Length == 0
                            || NormalizePlotKey(c.PlotNeighborhood) == neighborhoodKey)
                .OrderByDescending(c => c.ContractDate)
                .FirstOrDefault();
        }

        /// <summary>تطبيع رقم قطعة/حي للمقارنة: أرقام عربية ومسافات وأصفار بادئة.</summary>
        internal static string NormalizePlotKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var builder = new System.Text.StringBuilder();
            foreach (var ch in value.Trim())
            {
                var c = ch is >= '٠' and <= '٩' ? (char)('0' + ch - '٠')
                    : ch is >= '۰' and <= '۹' ? (char)('0' + ch - '۰')
                    : ch;
                if (char.IsLetterOrDigit(c))
                    builder.Append(char.ToLowerInvariant(c));
            }
            var key = builder.ToString();
            // «٠١٠» و«10» قطعة واحدة
            if (key.Length > 0 && key.All(char.IsDigit))
            {
                var trimmed = key.TrimStart('0');
                return trimmed.Length > 0 ? trimmed : "0";
            }
            return key;
        }

        internal static string? BuildFloorsText(
            Client client, List<SiteProjectStage>? stages = null,
            string? workNature = null)
        {
            var parts = new List<string>();
            if (client.BasementCount is > 0)
                parts.Add(client.BasementCount == 1
                    ? "البدروم" : $"{client.BasementCount} بدروم");
            if (client.GroundFloor > 0) parts.Add("الدور الأرضي");
            if (client.RepeatedFloors is > 0)
                parts.Add(client.RepeatedFloors switch
                {
                    1 => "دور متكرر",
                    2 => "دوران متكرران",
                    3 => "ثلاثة أدوار متكررة",
                    _ => $"{client.RepeatedFloors} أدوار متكررة"
                });
            if (client.RoofRooms is > 0) parts.Add("غرف السطح");

            string scope = string.Join(" ", stages?.Select(x => x.StageName)
                ?? Enumerable.Empty<string>()) + " " + (workNature ?? string.Empty);
            bool hasSetbacks = scope.Contains("ردود");
            bool explicitMezzanine = scope.Contains("ميزانين");
            if (hasSetbacks) parts.Add("الردود");
            else if (client.HasMezzanineFloor || explicitMezzanine)
                parts.Add("ميزانين");
            if (scope.Contains("سور")) parts.Add("السور");
            if (client.HasWaterTank) parts.Add("خزان مياه");
            return parts.Count == 0 ? null : string.Join(" + ", parts);
        }
    }
}

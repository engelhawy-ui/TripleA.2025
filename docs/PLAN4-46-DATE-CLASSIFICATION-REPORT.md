# خطة 4 — مهمة 46: تقرير تصنيف أعمدة التاريخ

مولّد آليًا بـ`tools/plan4-45-53/date_classification_report.py` من لقطة النموذج وسجل `DateColumnClassification` — لا يُحرَّر يدويًا؛ أعد توليده بعد أي تغيير نموذج. التصنيف قرار ترحيل موثق لكل عمود، لا يغيّر تخزينًا ولا قيمة.

- جداول في اللقطة: **190**
- أعمدة تاريخ مصنّفة: **452**
- غامض بلا تصنيف: **0**
- مداخل سجل بلا عمود (stale): **0**

| التصنيف | العدد | الهدف عند PostgreSQL |
|---|---:|---|
| CalendarDate | 67 | تقويمي (الهدف DateOnly/date بعد فحص أجزاء وقت على نسخة) |
| CalendarDateOnly | 72 | تقويمي DateOnly أصلًا (الهدف date) |
| InstantUtc | 251 | لحظة UTC (الهدف timestamptz) |
| InstantLocal | 26 | لحظة محلية Now (الهدف timestamptz بتحويل Africa/Cairo معلن) |
| InstantMixedWriters | 22 | لحظة مختلطة الكاتبين Now/UtcNow (لا تحويل قبل فحص قيم كل جدول) |
| InstantUnknownWriter | 8 | لحظة بلا كاتب مثبت (فحص قيم قبل أي تحويل) |
| UserEnteredDateOrTime | 4 | إدخال مستخدم تاريخ/وقت (يُحسم بفحص أجزاء الوقت) |
| TimeOfDayNoWriter | 1 | وقت يوم بلا كاتب مثبت (قرار قبل الترحيل) |
| TextDate | 1 | تاريخ نصي حر (ترحيل نصوص مفحوص بقرار) |

## الأعمدة غير المنتهية بـUtc (من السجل الصريح)

### CalendarDate — 67

| الجدول | العمود | النوع | الأساس |
|---|---|---|---|
| CashFlowPlanItems | ExpectedDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| Clients | HandoverReportDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ContractPayments | PaymentDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ContractorCertificateInvoices | IssueDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| DocumentExpiries | ExpiryDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| DocumentExpiries | IssueDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| DocumentExpiries | SnoozedUntil | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| Employees | ContractEndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| Employees | EndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| Employees | HireDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| LandLicenseContracts | ContractDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| LicenseCostItems | EffectiveFrom | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| LicenseDetails | ExpiryDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| LicenseDetails | IssueDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| MaterialMovements | Date | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| MaterialReservationPayments | Date | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| MaterialReservations | Date | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| NewContracts | ContractDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| NewContracts | EndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| OfficeExpenses | Date | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| OwnersCharges | DueDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| OwnersExpenses | ExpenseDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| OwnersFeePlans | FirstDueDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| PartnerCurrentEntries | EntryDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| PartnerDistributions | DistributionDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| PartnerDistributions | PeriodFrom | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| PartnerDistributions | PeriodTo | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| PartnerSharePeriods | EffectiveFrom | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| PartnerSharePeriods | EffectiveTo | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProfessionalLicenseContracts | ContractDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProfessionalLicenseContracts | DownPaymentDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProfessionalLicenseContracts | EndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProfessionalLicenseContracts | StartDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProfessionalSupervisionContracts | ContractDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProfessionalSupervisionContracts | EndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProgressCertificates | MeasurementDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProgressCertificates | PeriodFrom | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ProgressCertificates | PeriodTo | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| PurchaseInvoices | InvoiceDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| QuantityTakeoffs | TakeoffDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ServiceProviderAssignments | AssignedDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ServiceProviderAssignments | DueDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| ServiceProviderPayments | PaidDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteDailyLogs | LogDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteNotes | DueDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteNotes | SnagRoundDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteProjectExpenses | Date | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteProjectStages | ActualEndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteProjectStages | ActualStartDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteProjectStages | PlannedEndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteProjectStages | PlannedStartDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteProjects | ContractDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteProjects | PlannedEndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SiteProjects | PlannedStartDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SupervisionContracts | ContractDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SupervisionFeeTermsHistory | EffectiveFrom | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SupplierPayments | PaymentDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SupplierQuoteRequests | NeededByDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SupplierQuotes | QuoteDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| SupplierQuotes | ValidUntil | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| TodoItems | DueDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| TodoItems | OriginalDate | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| Transactions | Date | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| TreasuryTransactions | Date | DateTime | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| WorkflowSteps | DueDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| WorkflowSteps | EndDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |
| WorkflowSteps | StartDate | DateTime? | دلالة تقويمية (يوم/فترة/استحقاق) بلا لحظة؛ الهدف DateOnly بعد فحص أجزاء وقت غير صفرية على نسخة |

### InstantLocal — 26

| الجدول | العمود | النوع | الأساس |
|---|---|---|---|
| AccountingNoteTemplates | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| AppMetaEntries | LastUpdated | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| ClientModelConfigurations | LastUpdated | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| ContractPayments | CreatedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| ContractPayments | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| LandLicenseContracts | CreatedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| LandLicenseContracts | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| LicenseActivities | LastUpdated | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| LicenseCities | LastUpdated | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| LicenseCostItems | LastUpdated | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| NewContracts | CreatedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| NewContracts | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| NotificationDismissals | DismissedAt | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| Notifications | ReadAt | DateTime? | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| PurchaseInvoiceItems | CreatedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| PurchaseInvoiceItems | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| PurchaseInvoices | CreatedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| PurchaseInvoices | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| SupervisionContracts | CreatedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| SupervisionContracts | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| SupplierPayments | CreatedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| SupplierPayments | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| SuppliersOrContractors | CreatedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| SuppliersOrContractors | LastModifiedDate | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| TemplatePlaceholderMappings | LastUpdated | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |
| TreasuryAccounts | LastUpdated | DateTime | كاتبوه DateTime.Now محلي؛ الهدف timestamptz بتحويل Africa/Cairo المعلن عند الترحيل |

### InstantMixedWriters — 22

| الجدول | العمود | النوع | الأساس |
|---|---|---|---|
| Authorities | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| Notifications | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| ProfessionalLicenseContracts | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| ProfessionalLicenseContracts | UpdatedAt | DateTime? | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| ProfessionalSupervisionContracts | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| ProfessionalSupervisionContracts | UpdatedAt | DateTime? | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SiteDailyLogs | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SiteNotes | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SiteProjects | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SiteProjects | UpdatedAt | DateTime? | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SiteStagePauses | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SiteWorkflowTemplates | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SiteWorkflowTemplates | UpdatedAt | DateTime? | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SupervisionFeeAccruals | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| SupervisionFeeTermsHistory | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| TodoItems | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| TodoItems | UpdatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| WorkflowAttachments | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| WorkflowHistory | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| WorkflowTemplates | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| WorkflowTypes | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |
| Workflows | CreatedAt | DateTime | كاتبوه مختلطون Now وUtcNow بين الجداول؛ لا تحويل قبل حسم كل جدول بفحص قيمه |

### InstantUnknownWriter — 8

| الجدول | العمود | النوع | الأساس |
|---|---|---|---|
| Notifications | DesktopNotificationSentAt | DateTime? | لحظة بلا كاتب مباشر مثبت في الشجرة؛ دلالة المنطقة تُحسم بفحص القيم قبل الترحيل |
| OwnersPayments | PaidAt | DateTime | لحظة بلا كاتب مباشر مثبت في الشجرة؛ دلالة المنطقة تُحسم بفحص القيم قبل الترحيل |
| PartnerProjectMemberships | JoinedAt | DateTime | لحظة بلا كاتب مباشر مثبت في الشجرة؛ دلالة المنطقة تُحسم بفحص القيم قبل الترحيل |
| PartnerProjectMemberships | LeftAt | DateTime? | لحظة بلا كاتب مباشر مثبت في الشجرة؛ دلالة المنطقة تُحسم بفحص القيم قبل الترحيل |
| PurchaseInvoices | ApprovedAt | DateTime? | لحظة بلا كاتب مباشر مثبت في الشجرة؛ دلالة المنطقة تُحسم بفحص القيم قبل الترحيل |
| SiteProjects | CompletedAt | DateTime? | لحظة بلا كاتب مباشر مثبت في الشجرة؛ دلالة المنطقة تُحسم بفحص القيم قبل الترحيل |
| SiteProjects | LastClientReportIssuedAt | DateTime? | لحظة بلا كاتب مباشر مثبت في الشجرة؛ دلالة المنطقة تُحسم بفحص القيم قبل الترحيل |
| TodoItems | CompletedAt | DateTime? | لحظة بلا كاتب مباشر مثبت في الشجرة؛ دلالة المنطقة تُحسم بفحص القيم قبل الترحيل |

### UserEnteredDateOrTime — 4

| الجدول | العمود | النوع | الأساس |
|---|---|---|---|
| ChangeOrders | ProposalExpiresAt | DateTime? | يدخله المستخدم تاريخًا وقد يحمل وقتًا؛ يُحسم بفحص أجزاء الوقت قبل date أو timestamptz |
| Notifications | ReminderDate | DateTime? | يدخله المستخدم تاريخًا وقد يحمل وقتًا؛ يُحسم بفحص أجزاء الوقت قبل date أو timestamptz |
| SiteNotes | DeferredUntil | DateTime? | يدخله المستخدم تاريخًا وقد يحمل وقتًا؛ يُحسم بفحص أجزاء الوقت قبل date أو timestamptz |
| TodoItems | ReminderTime | TimeSpan? | وقت يوم يدخله المستخدم (TimeSpan) يُضاف لتاريخ الاستحقاق محليًا؛ الهدف time بلا منطقة عند الترحيل |

### TimeOfDayNoWriter — 1

| الجدول | العمود | النوع | الأساس |
|---|---|---|---|
| SiteDailyLogs | LogTime | DateTime? | وقت يوم بلا كاتب في الشجرة؛ قرار حذف/تحويل TimeOnly بعد فحص قيم النسخة |

### TextDate — 1

| الجدول | العمود | النوع | الأساس |
|---|---|---|---|
| ProfessionalSupervisionContracts | ContractEndDate | string | نص تعاقدي حر وبجانبه EndDate حقيقي؛ توحيدهما ترحيل نصوص مفحوص بقرار |

## بوابات التحويل الفعلي (لا تُنفَّذ من هذا التقرير)

- التقويمي: فحص أجزاء وقت غير صفرية على نسخة قبل التحويل إلى date/DateOnly — جزء وقت حقيقي يعني يوم حركة قد يتغير.
- المحلي/المختلط/المجهول: حسم كل جدول بفحص قيمه وتحويل Africa/Cairo المعلن قبل timestamptz.
- النصي ووقت اليوم: قرار وترحيل مفحوص، لا تحويل تلقائي.

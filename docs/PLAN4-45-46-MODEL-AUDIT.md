# خطة 4 — مهمتا 45 و46: تدقيق نموذج البيانات الفعلي

**التاريخ:** 2026-12-28
**النطاق:** شجرة `shell-integration-wt`، بلا نشر وبلا بيانات حقيقية
وبلا بناء. المصدر: `Migrations/AppDbContextModelSnapshot.cs`
(آخر توليد 2026-12-27 22:43 UTC) مطابقًا لعدد DbSets،
ومراجعة مصدر الكيانات والخدمات. لا ترحيل مدمر نُفّذ، ولا
رقم تغيّر.

## الخلاصة بالأعداد

| البند | العدد |
|---|---|
| جداول/كيانات في النموذج | 168 (Plan4: ‏64، قديم: 104) |
| خصائص مخزنة | 2,239 |
| خصائص decimal | 208 |
| — مضبوطة TEXT (افتراضي EF) | 103 |
| — معلنة decimal(p,s) = ألفة NUMERIC = تخزين REAL فعلي | **102** |
| — decimal لكن عمودها REAL صراحة | **3** |
| خصائص double مخزنة (REAL) | 27 |
| تواريخ DateTime / DateOnly / DateTimeOffset | 331 / 57 / **0** |
| رموز تزامن RowVersion | 39 (كلها Plan4؛ القديم 0) |
| فهارس فريدة / فهارس كلية | 75 / 330 |
| قيود فحص CHECK في الـSnapshot | 93 |
| Sequences معلنة (HasSequence) | **0** |

---

## مهمة 45 — decimal لكل مال وقتل REAL/double

### الاكتشاف الحاكم: decimal(18,2) في SQLite ليس مضبوطًا

EF Core يرسل decimal إلى SQLite نصًا. عمود معلن
`decimal(18,2)` ألفته **NUMERIC** (قواعد SQLite: لا INT
ولا CHAR/TEXT/CLOB ولا BLOB ولا REAL/FLOA/DOUB في الاسم)،
فالمحرك يحوّل النص عند الحفظ إلى INTEGER أو **REAL**.
مثبت تجريبيًا على قاعدة اصطناعية (2026-12-28):

```
CREATE TABLE t (v decimal(18, 2));
INSERT '80169.98'  -> typeof = real
INSERT '123456789012345.67' -> real, CAST AS TEXT = 123456789012346.0
عمود TEXT بنفس القيم -> text، القيمة محفوظة حرفيًا
```

إذن **102 خاصية decimal مخزنة عائمًا فعليًا** رغم اسم
النوع، منها أخطرها: `Transactions.Amount` و
`Plan4GlJournalLines.Debit/Credit` (سطرا القيد المزدوج)
و`SupplierPayments.Amount` ومبالغ المستخلصات والاتحاد.
المضبوط في SQLite هو **TEXT** فقط؛ `numeric(18,2)` هدف
PostgreSQL وحده. خطة Plan4 نفسها
(`Plan4PersistencePlan.SqliteStoreType`) تقول TEXT، لكن
كيانات EF خالفتها بـ`[Column(TypeName="decimal(18,2)")]`
في 34 خاصية Plan4 (31 في OwnersEntities + Debit/Credit
وغيرها) و68 خاصية قديمة.

كانت ثلاثة مواضع تحكم على هذا خطأً بأنه مضبوط وصُححت
(انظر «أُصلح الآمن»): مصنّف `DecimalMoneyColumnLogic`
(كان ExactDecimal)، وتدقيق `PostgresModelAudit` (لا
ملاحظة أصلًا)، وخطة ترحيل الخزينة ووثيقة القرارات
البنيوية (كان الهدف decimal(18,2) أي إبقاء العيب).

### تصنيف الـ27 double والـ3 REAL

- **مال REAL صريح (3):** `TreasuryTransactions.Amount`،
  `Employees.BaseSalary`، `Employees.NetSalary`
  (decimal في الكود، `[Column(TypeName="REAL")]`).
- **نسب أتعاب double (3):** `ContractPayments.
  OfficeFeePercentage`، `SupplierPayments.
  OfficeFeePercentage`، `SupervisionItems.FeePercentage`
  — تدخل حساب أتعاب فهي مال-مجاورة، هدفها decimal(9,4).
- **هندسة/كميات double (24):** BrickMaterials ‏8،
  Walls ‏8، QuantityTakeoffs ‏5، WallDeductions ‏3 —
  أبعاد ومساحات وحجوم؛ ليست مالًا، وبقاؤها double قرار
  مقبول إن وُثّق، أو decimal(18,4) عند توحيد الكميات.
  لا تُقتل لمجرد الاسم.
- **لا float إطلاقًا** في النموذج.

### تقرير الفروق (قبل أي تحويل، قراءة فقط على نسخة)

فحص أولي SQL لكل عمود مرشح (المقياس s من إعلان العمود):

```sql
SELECT COUNT(*) AS rows_total,
  SUM(typeof("Amount")='real')    AS stored_real,
  SUM(typeof("Amount")='integer') AS stored_int,
  SUM(typeof("Amount")='text')    AS stored_text,
  SUM(ABS("Amount"-ROUND("Amount",2))>0.000000001)
    AS sub_scale_rows,
  printf('%.6f',SUM("Amount"))            AS sum_before,
  printf('%.2f',SUM(ROUND("Amount",2)))   AS sum_after,
  printf('%.6f',SUM(ROUND("Amount",2))-SUM("Amount"))
    AS delta
FROM "TreasuryTransactions" WHERE "Amount" IS NOT NULL;
```

تحذير مثبت: تقريب SQL ليس AwayFromZero العشري عند
الحدود (`ROUND(200.005,2)` في SQLite = ‏200.0 لأن
التمثيل الثنائي دون الحد، بينما decimal ‏200.01). فالفحص
SQL للعدّ والفرز فقط، والحكم الحاسم بقراءة القيم
decimal وتشغيل منطق `TreasuryDecimalMigrationPlan.
Analyze` (كسور دون المقياس، أكبر انحراف، فرق لكل حساب،
حد تفسير = صفوف الكسر × نصف وحدة المقياس، ورفض عند
تجاوزه). بوابة الصفوف غير الرقمية القائمة
(`MoneyColumnAuditService`) تسبق كل شيء.

### ما يحتاج قرار/ترحيل (لا تنفيذ هنا)

1. **Plan4 غير المنشور أولًا (34 خاصية):** جداول بلا
   بيانات حقيقية بعد؛ إزالة `TypeName="decimal(p,s)"`
   (يبقى HasPrecision للتوثيق/Postgres) وإعادة توليد
   ترحيل Plan4 قبل أول نشر — أرخص نقطة قتل، بلا تقرير
   فروق لأنه لا بيانات. يحتاج بناء/توليد ترحيل من
   المنسق (خارج نطاق هذه المهمة: لا بناء).
2. **القديم (68 + 3 REAL + 3 نسب double):** إعادة بناء
   جدول لكل مجموعة، ببوابات الخزينة القائمة (نسخة
   مجربة الاستعادة، جهازان على نفس الإصدار، إيقاف
   مزامنة، تقرير فروق معروض، مراجعة سند، اعتماد
   الباشمهندس). ترتيب مقترح: الخزينة وراتبا الموظف،
   ثم Transactions/SupplierPayments، ثم المستخلصات
   والعقود، ثم الباقي. الهدف TEXT في SQLite.
3. **قرار سند:** مقياس كل عمود عند التحويل (قرشان
   للمال، 4 للنسب/الكميات، 6 لسعر الصرف/الكسور كما
   هي معلنة) وقاعدة تقريب الكسور دون المقياس
   AwayFromZero — لا تحويل صامت.

---

## مهمة 46 — تواريخ / Version / قيود فريدة / Sequences

### التواريخ

- DateTime ‏331 (منها 191 منتهية بـUtc بالاسم، و75
  باسم Date أي تاريخ تقويمي محمول في DateTime)،
  DateOnly ‏57 (كلها Plan4 — الاتجاه الصحيح)،
  DateTimeOffset **صفر**، TimeSpan ‏1.
- الكود: `DateTime.UtcNow` ‏364 موضعًا مقابل
  `DateTime.Now` ‏231 و`DateTime.Today` ‏288 — دلالة
  مختلطة بلا نوع يفرضها؛ التخزين TEXT بلا منطقة زمنية.
  خطر الترحيل إلى PostgreSQL: timestamptz مقابل
  timestamp مقابل date يُحسم بالدلالة لا بالاسم،
  وتدقيق Postgres القائم يحذّر `PG-DATE-UNKNOWN`
  لغير المنتهي بـUtc (140 خاصية).
- تاريخ نصي واحد: `ProfessionalSupervisionContracts.
  ContractEndDate` (string) وبجانبه `EndDate` ‏DateTime?
  حقيقي منذ v1.3.00 — النص للعرض التعاقدي؛ توحيدهما
  قرار/ترحيل بيانات نصية حرة، لا إصلاح آمن.
- `TodoItems.DueDate/OriginalDate` نوع عمودهما `date`
  وحيدان في النموذج — غير ضار في SQLite، يُوثّق عند
  الترحيل.
- **قرار:** اعتماد قاعدة معلنة (لحظة = UtcNow باسم
  Utc، تقويمي = DateOnly) وتطبيقها على الجديد،
  وترحيل القديم بفحص أجزاء وقت غير صفرية قبل أي
  تحويل إلى date. لا تغيير جماعي الآن.

### Version / التزامن

- 39 جدول Plan4 له `RowVersion long` بـ
  `[ConcurrencyCheck]` (IsConcurrencyToken في
  الـSnapshot) وبلا ValueGeneratedOnAddOrUpdate:
  الزيادة يدوية في المستودعات/الخدمات (74 موضع
  `RowVersion++` في الشجرة). أي مسار كتابة جديد ينسى
  الزيادة يجعل الرمز صامتًا — يُفضّل حارس مركزي في
  SaveChanges عند الربط، قرار منسق.
- 25 جدول Plan4 بلا RowVersion: أغلبها سطور أبناء أو
  إلحاقية (JournalLines، OfferLines، حركات، تخصيصات،
  `Plan4OwnersAppendOnlyEntity` لمصروفات/تحويلات/
  استردادات الصناديق) — مقبول بتصميم إلحاقي، يُوثّق
  ولا يُضاف رمز شكلي.
- **القديم 104 جداول بلا أي رمز تزامن** منها المال
  كله (Transactions، Treasury، Clients). الحماية
  الحالية دمج المزامنة الثلاثي لا التزامن المتفائل.
  إضافة RowVersion للقديم ترحيل + تغيير دلالة دمج —
  قرار بنية لسند/الباشمهندس، لا إصلاح آمن. في
  PostgreSQL البديل xmin كما يقترح التدقيق القائم.

### القيود الفريدة

- 75 فهرسًا فريدًا (Plan4: ‏53 على 44 جدولًا، قديم:
  22 على 21 جدولًا) و93 قيد CHECK. مفاتيح عدم
  التكرار العشرة (IdempotencyKey/DedupeKey/
  ClientOperationId) كلها مقيدة فريدًا — سليم.
- **فجوات بلا قيد فريد:** `Clients.ClientCode`
  (يُولّد max+1 في الكود بلا شبكة أمان قاعدة بيانات)،
  `ContractNumber` في ثلاثة جداول عقود،
  `PurchaseInvoices.InvoiceNumber` (بلا نطاق مورد)،
  `Plan4OwnersMeetings.CallNumber` (بلا نطاق اتحاد)،
  `DocumentNumber` في جدولين. إضافة أي قيد تحتاج
  فحص تكرار على نسخة أولًا (بيانات حقيقية — خارج
  النطاق) وقرار نطاق (فريد عالميًا أم داخل شركة/
  اتحاد/مورد).
- 4 قيود فريدة على أعمدة قابلة لـNULL بلا مرشح
  (LicenseCostItems، NotificationDismissals،
  OwnersCharges، SupervisionFeeCollections): NULLs
  متميزة في SQLite/Postgres فيتكرر NULL بحرية —
  مقصود غالبًا، يُوثّق أو يُستبدل بفهرس جزئي بقرار.

### Sequences / الترقيم

- لا HasSequence ولا HiLo في النموذج كله. المفاتيح:
  int توليدي 92، long توليدي 55، long يدوي 9،
  string ‏12 (أحداث/تدقيق)، Guid ‏4، مركّبة 5.
- الترقيم التجاري max+1 في الكود: إيصالات الاتحاد
  (مقيد فريدًا اتحاد+سنة+تسلسل — شبكة أمان موجودة)،
  رقم قيد GL (فريد شركة+رقم)، أكواد العملاء C-##
  (**بلا قيد** — سباق جهازين قد يكرر الكود ودمج
  المزامنة لا يمنعه)، عروض CRM وأسطرها مقيدة.
- في PostgreSQL: identity/sequence لكل مفتاح توليدي
  مع إعادة ضبط بعد النسخ (خطة الترحيل القائمة فيها
  مرحلة SequenceReset)، وترقيم تجاري يبقى قيدًا
  فريدًا + توليد داخل معاملة أو sequence مخصص
  لكل نطاق — قرار عند بوابة Postgres، لا الآن.

---

## أُصلح الآمن في هذه المهمة (بلا تغيير أرقام/نموذج)

1. `Services/PlatformReliability/
   DecimalMoneyColumnLogic.cs`: حكم جديد
   `DecimalStoredAsNumericAffinity` (يحتاج ترحيلًا)
   بدل ExactDecimal الخاطئ لـdecimal(p,s)/NUMERIC.
2. `Services/Plan4/Postgres/PostgresModelAudit.cs`:
   ملاحظة `PG-DECIMAL-NUMERIC-AFFINITY` (مانع للمال،
   تحذير لغيره) — كانت تمر صامتة. أثر ظاهر: صفحة
   تدقيق Postgres ستعرض الآن موانع حقيقية لأعمدة
   decimal(p,s) في النموذج الحي.
3. `Services/Plan4/Postgres/
   SqliteToPostgresCopier.cs`: رفض مبكر قبل النسخ
   لعمود decimal معلن REAL/NUMERIC الألفة بدل الفشل
   في منتصف الصفوف.
4. `Services/Plan4/Postgres/
   PostgresMigrationPlan.cs`: فحص قيم للكسور دون
   المقياس في أعمدة REAL/NUMERIC الألفة.
5. `Services/AccountingBridge/
   TreasuryDecimalMigrationPlan.cs` و
   `docs/ACCOUNTING-STRUCTURAL-DECISIONS.md`: هدف
   ترحيل الخزينة TEXT لا decimal(18,2)، وتصحيح
   راتبي الموظف decimal/REAL لا double.
6. اختبارات: توقع Transactions.Amount صُحح، حالة
   TEXT مضبوطة، وحالة PG-DECIMAL-NUMERIC-AFFINITY
   (مانع/تحذير). لم تُبنَ ولم تُشغّل (لا بناء بالمهمة)
   — تحتاج تشغيل المنسق على Windows/CI.
7. تنبيه تقادم على `docs/DECIMAL_AMOUNTS_INVENTORY.md`
   (كان يقول «لا حاجة لتغيير»).

لم يُلمس: أي كيان، أي ترحيل، الـSnapshot، أي بيانات.

## ملحق: قوائم الأعمدة (من الـSnapshot)

## NUMERIC-affinity decimal (102) by table
- BoqLines (2): ContractQuantity decimal(18, 4), UnitPrice decimal(18, 4)
- CertificateDeductions (1): Amount decimal(18, 2)
- CertificateLines (8): ContractQuantity decimal(18, 4), CumulativeAmount decimal(18, 2), CumulativeQuantity decimal(18, 4), PeriodAmount decimal(18, 2), PeriodQuantity decimal(18, 4), PreviousAmount decimal(18, 2), PreviousQuantity decimal(18, 4), UnitPrice decimal(18, 4)
- CertificatePaymentAllocations (1): Amount decimal(18, 2)
- ChangeOrderEvents (1): FeeAmount decimal(18, 2)
- ChangeOrderLines (2): Quantity decimal(18, 4), UnitPrice decimal(18, 2)
- ChangeOrders (3): FeeFixedAmount decimal(18, 2), FeePercentage decimal(18, 4), FeeSuggestedPercentage decimal(18, 4)
- ContractorAgreements (4): AdvanceAmount decimal(18, 2), AdvanceRecoveryPercentage decimal(18, 4), RetentionCapAmount decimal(18, 2), RetentionPercentage decimal(18, 4)
- ContractorCertificateInvoices (1): GrossAmount decimal(18, 2)
- MaterialMovements (2): Quantity decimal(18, 4), UnitPrice decimal(18, 4)
- MaterialReservationPayments (1): Amount decimal(18, 2)
- MaterialReservations (2): ReservedQuantity decimal(18, 4), UnitPrice decimal(18, 4)
- OwnersChargeLines (3): Amount decimal(18, 2), AreaSnapshot decimal(18, 2), WeightSnapshot decimal(18, 4)
- OwnersCharges (1): TotalAmount decimal(18, 2)
- OwnersExpenses (1): Amount decimal(18, 2)
- OwnersFeePlans (1): AmountPerPeriod decimal(18, 2)
- OwnersPayments (1): Amount decimal(18, 2)
- OwnersUnits (3): AreaSqm decimal(18, 2), Coefficient decimal(18, 4), SalePrice decimal(18, 2)
- Plan4GlJournalLines (2): Credit decimal(18,2), Debit decimal(18,2)
- Plan4OwnersAdvanceRefundSources (1): Amount decimal(18, 2)
- Plan4OwnersAdvanceRefunds (1): Amount decimal(18, 2)
- Plan4OwnersBankAccounts (1): OpeningBalance decimal(18, 2)
- Plan4OwnersBankStatementLines (1): Amount decimal(18, 2)
- Plan4OwnersBudgetLines (1): PlannedAmount decimal(18, 2)
- Plan4OwnersClaims (1): Amount decimal(18, 2)
- Plan4OwnersCollectionPolicies (2): LateFeeCapAmount decimal(18, 2), LateFeePercent decimal(9, 4)
- Plan4OwnersFundExpenses (1): Amount decimal(18, 2)
- Plan4OwnersFundTransfers (1): Amount decimal(18, 2)
- Plan4OwnersFunds (1): OpeningBalance decimal(18, 2)
- Plan4OwnersInstallmentPlans (1): TotalAmount decimal(18, 2)
- Plan4OwnersMaintenanceCompletions (1): ActualCost decimal(18, 2)
- Plan4OwnersMaintenancePlans (1): EstimatedCost decimal(18, 2)
- Plan4OwnersPeriodCloses (5): FundBalance decimal(18, 2), TotalArrears decimal(18, 2), TotalCharged decimal(18, 2), TotalCollected decimal(18, 2), TotalExpenses decimal(18, 2)
- Plan4OwnersQuorumRules (2): FirstCallFraction decimal(9, 6), SecondCallFraction decimal(9, 6)
- Plan4OwnersReceiptAllocations (1): Amount decimal(18, 2)
- Plan4OwnersReceipts (4): AdvanceAppliedAmount decimal(18, 2), AdvanceOriginalAmount decimal(18, 2), AdvanceRefundedAmount decimal(18, 2), Amount decimal(18, 2)
- Plan4OwnersResolutions (1): RequiredFraction decimal(9, 6)
- Plan4OwnersUnits (1): VotingWeight decimal(18, 3)
- Plan4OwnersVendorContracts (1): TotalAmount decimal(18, 2)
- Plan4OwnersVendorInvoices (1): Amount decimal(18, 2)
- Plan4OwnersWorkOrders (2): ActualCost decimal(18, 2), EstimatedCost decimal(18, 2)
- ProgressCertificates (6): AdvanceRecoveryAmount decimal(18, 2), CumulativeGrossAmount decimal(18, 2), DeductionsAmount decimal(18, 2), GrossPeriodAmount decimal(18, 2), NetPayableAmount decimal(18, 2), RetentionAmount decimal(18, 2)
- PurchaseInvoiceItems (3): LineTotal decimal(18, 3), Quantity decimal(18, 3), UnitPrice decimal(18, 3)
- PurchaseInvoices (2): AppliedFeePercentage decimal(18, 4), TotalAmount decimal(18, 2)
- RetentionEvents (1): Amount decimal(18, 2)
- ServiceProviderAssignments (1): AgreedFee decimal(18, 2)
- ServiceProviderPayments (1): Amount decimal(18, 2)
- SupervisionFeeItems (1): Percentage decimal(18, 4)
- SupervisionItems (3): CalculatedFee decimal(18,2), ExpectedCost decimal(18,2), FixedFeeAmount decimal(18,2)
- SupplierPayments (1): Amount decimal(18, 2)
- SupplierQuoteLines (2): Quantity decimal(18, 4), UnitPrice decimal(18, 2)
- SupplierQuoteRequests (1): Quantity decimal(18, 4)
- SupplierQuotes (3): DiscountAmount decimal(18, 2), TaxAmount decimal(18, 2), TransportAmount decimal(18, 2)
- Transactions (3): Amount decimal(18, 2), ExchangeRateToEgp decimal(18, 6), OriginalAmount decimal(18, 4)
- TreasuryTransactions (2): ExchangeRateToEgp decimal(18, 6), OriginalAmount decimal(18, 4)
total 102

## double CLR (27)
- BrickMaterials (8): DefaultWastePercentage, Height, Length, MortarThicknessHorizontal, MortarThicknessVertical, WallThickness, WeightPerPiece, Width
- ContractPayments (1): OfficeFeePercentage
- QuantityTakeoffs (5): TotalBrickCount, TotalMortarVolume, TotalNetArea, TotalWallArea, UnitConversionFactor
- SupervisionItems (1): FeePercentage
- SupplierPayments (1): OfficeFeePercentage
- WallDeductions (3): DeductionPercentage, Height, Width
- Walls (8): Height, Length, NetArea, Thickness, TotalBeamArea, TotalColumnArea, TotalDoorArea, TotalWindowArea

## decimal TEXT exact (103) tables count
103

---

## تنفيذ لاحق (2026-12-28، مهمتا 45/46 — إصلاح غير المنشور)

نُفّذ بند «Plan4 غير المنشور أولًا» أعلاه كاملًا، بلا نشر
وبلا بيانات حقيقية وبلا بناء مشروع:

- **41 عمودًا** كانت `decimal(p,s)` في جداول Plan4*
  (2801: ‏21، 2802: ‏13، 2803: ‏5، 2804: ‏1، 2805: ‏1)
  صارت `[Precision(p,s)]` في الكيانات و`TEXT` مع وجهي
  precision/scale في الترحيلات والـDesigner واللقطة —
  إعادة توليد بسكربت
  `tools/plan4-45-53/regenerate_plan4_migrations.py`
  (idempotent). نموذج Plan4 كله الآن 85 عمود decimal
  كلها TEXT بدقة.
- **قيود فحص CK** على تلك الأعمدة (48 مرجعًا) صارت
  `CAST(col AS NUMERIC)` بنمط كيانات العمليات القائم:
  المقارنة النصية كانت تكسر `Credit = 0` على `"0.00"`
  و`<=` بين مبلغين. تعبيرات خطة الحفظ المنطقية لم تُمس
  (مترجمها يعالج المقياس بدقة).
- **كسر differ قائم أُصلح:** Designer ترحيل 2812 كان
  يحمل نموذج بوابة 2813 النهائي قبل إنشاء جداولها؛
  أُعيد بناؤه من هدف 2806 + فهارسه المغطية الثلاثة.
- **قيود فريدة آمنة (46):** رقم القرار
  `(MeetingId, ResolutionNumber)` مفلترًا `> 0` (صفر =
  سابق على الترقيم؛ لا عمود اتحاد فالنطاق اجتماعي)،
  وسلسلة افتتاحي الصندوق: جذر واحد لكل صندوق ولا
  تفرّع استبدال. `CallNumber` دعوة أولى/ثانية تتكرر
  مشروعًا — لا قيد عليه، وحُذف من قائمة فجوات
  `ModelHygieneAudit` وأُضيف `ResolutionNumber`.
- **Version (46):** حارس مركزي `RowVersionBump` في
  `AppDbContext.SaveChanges` (المساران): Modified
  بتوكن لم يُزد يدويًا يزيد واحدًا، واليدوي لا يتضاعف،
  وAdded لا يُمس (اصطلاح 0/1 قائم). 54 توكن تزامن.
- **الدليل:** `tools/plan4-45-53/harness45-46` يربط
  كيانات Plan4 وملفات ترحيلاتها نفسها ويشغّل الـdiffer
  الحقيقي: 2801–2814 كلها متوقع=فعلي، وآخر ترحيل =
  اللقطة بصفر فروق، وقاعدة SQLite وهمية: قيمة
  `123456789012345.67` محفوظة `text` حرفيًا، والقيود
  الفريدة ترفض التكرار، والكتابة القديمة تتعارض —
  **24/24 PASS**. اختبارات مشروع مضافة:
  `Plan4DecimalTextVersionTests` (لم تُشغّل — لا بناء
  مشروع بالمهمة؛ تشغيلها على Windows/CI).
- **لم يُمس (تقرير فقط):** 68 عمود decimal(p,s) قديمًا
  + 3 REAL + 3 نسب double في جداول منشورة/قائمة —
  تحويلها ترحيل بيانات ببواباته المذكورة أعلاه، وقيود
  فحصها ستحتاج CAST نفسه عندها. فهارس فريدة قديمة
  (`Clients.ClientCode` وغيرها) بلا تغيير: تحتاج فحص
  تكرار على نسخة وقرار نطاق.

---

## تنفيذ لاحق 2 (2026-12-28، مهمة 46 — إكمال التصنيف والتسلسلات)

النموذج الآن 187 جدولًا (Plan4: ‏83، قديم: 104)، 442 عمود
تاريخ، 87 فهرسًا فريدًا، 57 توكن RowVersion.

- **التواريخ مصنّفة كلها:** سجل صريح
  `Services/Plan4/Gl/DateColumnClassification.cs` لكل عمود
  DateTime بلا لاحقة Utc (140) + النصي الواحد، بدلالة
  العمود وكاتبيه: تقويمي 67، لحظة محلية Now ‏26، مختلط
  الكاتبين 22، لحظة UTC بلا لاحقة 13، لحظة بلا كاتب مثبت
  8، إدخال مستخدم تاريخ/وقت 3، وقت يوم بلا كاتب 1
  (`SiteDailyLogs.LogTime`). مع DateOnly ‏72 وUtc بالاسم
  227 صار الغامض بلا تصنيف **صفرًا**، وأي عمود جديد غامض
  يكسر اختبار `Plan4ModelHygiene46Tests`. العمود الغامض
  الوحيد في Plan4 ‏(`Plan4PortalPaymentNotifications.
  PaidOn`) صار DateOnly فعليًا (كاتبوه يقطعون الوقت؛
  عموده TEXT كما كان فلا عملية ترحيل له).
- **Version:** توكنان جديدان لجدولين قابلين للتعديل بلا
  توكن (ادعاء إرسال `Plan4SiteEscalationOutbox` وانتقال
  حالة `Plan4PortalIdempotencyRecords`)، وباقي Plan4 بلا
  توكن (26) مصنّف إعفاءً صريحًا إلحاقيًا/ابنَ مجمّع في
  `ModelHygieneRegistries` يطابق النموذج حرفيًا باختبار.
  القديم 104 بلا توكن كما هو: قرار بنية/دمج مزامنة.
- **Sequences بدل Max+1:** جدول `Plan4NumberSequences`
  المعلن في خطة الحفظ صار في النموذج الفعلي (ترحيل
  `20261228150000`) مع `NumberSequenceAllocator`: حجز
  داخل وحدة عمل المستدعي (لا رقم محروق بفشل حفظ، وسباق
  حاجزين يتعارض على RowVersion)، والأعلى القائم بذرة
  أرضية فقط. مربوط فعليًا: إيصالات الاتحاد وعكوسها
  وقراراته وإشعارات تصحيحه وإصدارات خطط رسومه، وأوامر
  التغيير والملاحظات Snag ومستخلصات المقاول وكود المشروع
  وفاتورة PI- السريعة. بروفة وهمية مشغّلة:
  `tools/plan4-45-53/prove_task46_dummy.py` ‏(9/9 PASS).
- **قيود فريدة:** الفجوات المتبقية 13 مسجلة بنطاقها
  وبوابتها في `ModelHygieneRegistries.UniqueGapDecisions`
  (منها لقطة ClientCode ليست ترقيمًا فلا قيد أبدًا).
  كلها جداول قائمة: القيد بعد فحص تكرار على نسخة وقرار
  نطاق، لا قبل. توليد الواجهة عند فتح النموذج (كود عميل/
  رقم عقد/PI-/‏pay-) بقي Max+1 عرضيًا: حجزه عند الحفظ
  تغيير مسار واجهة يحتاج تجربة ويندوز.
- **لم يُبنَ المشروع** (عمل متوازٍ): الاختبارات مكتوبة
  (`Plan4ModelHygiene46Tests`) وتحتاج تشغيل المنسق على
  ويندوز/CI، ومنها اتساق الترحيل الجديد مع اللقطة
  بالـdiffer. لا نشر ولا بيانات حقيقية ولا ملفات
  PostgreSQL/ETA.

---

## تنفيذ لاحق 3 (2026-12-28، مسار Decimal فقط — حارس راتشت)

- **الأعداد الحالية من الـSnapshot:** decimal ‏216
  (TEXT مضبوط 145، `decimal(p,s)` ألفة NUMERIC ‏68،
  REAL صريح 3: `TreasuryTransactions.Amount` وراتبا
  `Employees`) وdouble ‏27 (نسب أتعاب 3:
  `ContractPayments/SupplierPayments.
  OfficeFeePercentage` و`SupervisionItems.
  FeePercentage`، وهندسة 24 منها نسبتا هالك/خصم)
  وfloat صفر في النموذج. Plan4 دينه صفر.
- **الفجوة التي أُغلقت:** حارس TEXT القائم
  (`Plan4DecimalTextVersionTests`) يغطي Plan4 وحده؛
  القديم بلا سقف فأي عمود REAL/`decimal(p,s)`/double
  مال جديد كان يمر صامتًا. أُضيف
  `SimpleAccountingAppNew.Tests/
  DecimalOnlyGuardTests.cs`: يغذّي
  `DecimalMoneyColumnLogic` من نموذج EF الحي كله،
  ويقفل REAL الصريح على الثلاثة المعروفة بالاسم،
  ونسب double على الخمسة المعروفة، وسقف
  `decimal(p,s)` ‏68 وdouble غير النسب 22، وfloat
  صفرًا، ودين Plan4 صفرًا. السقف ينقص فقط مع ترحيل
  معتمد ولا يُرفع لعمود جديد. خط الأساس مُتحقق منه
  بمحاكاة المصنّف على الـSnapshot (نفس المجموعات
  حرفيًا)؛ تشغيل الاختبار نفسه على ويندوز/CI (لا
  dotnet في بيئة العمل هذه).
- **تسرب مقارنة أُصلح:** `ThreeWayMergeService.
  ValuesEqual` كان يقارن long مقابل REAL عبر
  `Convert.ToDouble` فيساوي 9007199254740993
  بـ9007199254740992 (فوق 2^53) ويبتلع الدمج
  تغييرًا صامتًا. الآن مساواة مضبوطة
  (`FloatingEqualsLong`: منتهٍ وصحيح وداخل نطاق
  long ومساوٍ حرفيًا)؛ double مقابل double ونص
  decimal مقابل REAL كما كانا (الثاني تعارض معلن،
  اتجاه آمن). اختبارات في الملف نفسه؛ محاكاة
  المنطق 8/8.
- **لم يُمس:** أي كيان/ترحيل/لقطة/رقم. قتل REAL
  نهائيًا باقٍ كما هو موثق أعلاه: ترحيل 74 عمودًا
  (68+3+3) في 34 جدولًا بأداة
  `tools/plan4-45-53/guarded_decimal_text_migration.py`
  (أُعيد تشغيل اختباراتها الوهمية: 12/12 OK) بعد
  بواباتها السبع وقرار التقريب/المقياس الموقّع،
  ثم قلب النموذج (`TypeName` ‏← TEXT مع
  `[Precision]`، ونسب double ‏← decimal) وتوليد
  ترحيل EF وتجربة ويندوز، وقيود CHECK على الأعمدة
  المحوّلة بـ`CAST AS NUMERIC`. خارج النموذج باقٍ
  أيضًا: دفتر الأسعار double في JSON
  (`PriceBookService.LastPrice/Price`)، ومجاميع AI
  بـ`CAST AS REAL` للقراءة فقط (15 موضعًا في
  `GeminiAIService.ReadyQuestions`/
  `AiAccountingNotes` + توجيه الـprompt)، وخلايا
  Excel العددية double بطبيعة الصيغة.

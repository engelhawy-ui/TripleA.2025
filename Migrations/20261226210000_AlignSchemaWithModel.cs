using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AlignSchemaWithModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // مواءمة مخطط القاعدة الفعلي مع النموذج/اللقطة بعد
            // مراجعة شاملة (2026-12-26): أربعة انحرافات تراكمت
            // لأن نموذج الهدف في ترحيلات مطبَّقة تغيّر دون عملية
            // مقابلة، فبقي المخطط على حاله بينما اللقطة تصف
            // النموذج الجديد. لا تغيير في النموذج نفسه هنا،
            // ولذلك هدف هذا الترحيل هو اللقطة كما هي.
            //
            // 1) عمود يتيم: حُذف Balance من النموذج في
            //    20261025065754 دون DropColumn، فبقي في كل قاعدة
            //    مرحَّلة ولا يقرأه أي كود. لكن قاعدة قديمة قد
            //    تحمل فيه أرصدة غير صفرية كتبها إصدار سابق:
            //    حذفها صامتًا فقد بيانات مالية. تُحفظ القيم
            //    غير الصفرية أولًا في AppMetaEntries بمفتاح
            //    صريح (JSON بمعرف المورد ورصيده نصًا) داخل
            //    القاعدة نفسها فتسافر مع نسخها ومزامنتها،
            //    وDown يستعيدها منه. لا قيم غير صفرية = لا
            //    صف أرشيف، فمخطط القاعدة الجديدة يطابق النموذج.
            // أرشيف قائم أصلًا (تشغيل سابق/رجوع جزئي) لا
            // يُكتب فوقه: تُدمج قيوده التي لا يقابلها رصيد
            // غير صفري حالي، وقيمة العمود الحالية هي المرجع
            // لصاحبها عند التعارض. أرشيف تالف JSON يُفشل
            // الترحيل كله قبل حذف العمود (فشل مغلق) بدل
            // تجاهله وفقد أرصدته.
            migrationBuilder.Sql(@"
INSERT INTO AppMetaEntries (Key, Value, LastUpdated)
SELECT 'archived-supplier-or-contractor-balances',
       json_group_array(json_object(
           'id', id, 'balance', balance)),
       datetime('now')
FROM (
    SELECT ID AS id, CAST(Balance AS TEXT) AS balance
    FROM SuppliersOrContractors
    WHERE COALESCE(Balance, 0) <> 0
    UNION ALL
    SELECT CAST(json_extract(entry.value, '$.id') AS INTEGER),
           CAST(json_extract(entry.value, '$.balance') AS TEXT)
    FROM AppMetaEntries archive,
         json_each(archive.Value) entry
    WHERE archive.Key =
          'archived-supplier-or-contractor-balances'
      AND CAST(json_extract(entry.value, '$.id') AS INTEGER)
          NOT IN (SELECT ID FROM SuppliersOrContractors
                  WHERE COALESCE(Balance, 0) <> 0)
)
HAVING COUNT(*) > 0
ON CONFLICT(Key) DO UPDATE SET
    Value = excluded.Value,
    LastUpdated = excluded.LastUpdated;");

            migrationBuilder.DropColumn(
                name: "Balance",
                table: "SuppliersOrContractors");

            // 2) مفتاح أساسي قابل للNULL في المخطط فقط:
            //    20261224010000 أنشأ ChangeOrderEvents.Id بـ
            //    nullable: true بينما النموذج يفرضه مطلوبًا.
            //    SQLite يسمح بـNULL متكرر في مفتاح أساسي كهذا،
            //    فأي صف NULL (أو فارغ) قائم سيُفشل إعادة بناء
            //    الجدول عند فرض NOT NULL ويوقف الترحيل كله.
            //    لذلك تُفحص القيم أولًا: الصف حدث تدقيق لا
            //    يُحذف، فيأخذ معرّفًا جديدًا بصيغة GUID
            //    (36 حرفًا كحد النموذج) قبل تغيير العمود.
            migrationBuilder.Sql(@"
UPDATE ChangeOrderEvents
SET Id = lower(hex(randomblob(4))) || '-'
      || lower(hex(randomblob(2))) || '-'
      || lower(hex(randomblob(2))) || '-'
      || lower(hex(randomblob(2))) || '-'
      || lower(hex(randomblob(6)))
WHERE Id IS NULL OR TRIM(Id) = '';");

            migrationBuilder.AlterColumn<string>(
                name: "Id",
                table: "ChangeOrderEvents",
                type: "TEXT",
                maxLength: 36,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 36,
                oldNullable: true);

            // 3) النموذج يقبل NULL (قراءة قيم قديمة/مزامنة)
            //    والمخطط يرفضه NOT NULL منذ إنشاء الجدول؛
            //    تغيّر النموذج في 20261219230000 دون عملية.
            migrationBuilder.AlterColumn<DateTime>(
                name: "EffectiveFrom",
                table: "LicenseCostItems",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<bool>(
                name: "IsActive",
                table: "LicenseCostItems",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(bool),
                oldType: "INTEGER");

            // 4) FeeType نص في النموذج وعموده INTEGER في
            //    المخطط؛ تغيّر النموذج في 20261223210000 دون
            //    عملية. إعادة بناء الجدول وحدها تنسخ الرقم
            //    كما هو نصًا («1») لا معناه، فتُحوَّل القيم
            //    الرقمية ذات المصدر وحده قبلها: تعداد
            //    SupervisionFeeType في Models/NewContract.cs
            //    يعرف FixedAmount = 1 وPercentage = 2 فقط،
            //    و0/الفارغ/NULL غير المحدد يأخذ افتراضي
            //    النموذج «مبلغ مقطوع». لا مصدر لأي ترقيم
            //    آخر: 3 مثلًا ليس «راتب شهري» بمجرد أنه
            //    النص الثالث في تعليق النموذج — يبقى «3»
            //    كما هو للمراجعة، والنصوص العربية القائمة
            //    أصلًا (ألفة INTEGER لا تحوّلها) لا تُمس.
            migrationBuilder.Sql(@"
UPDATE SupervisionContracts
SET FeeType = CASE COALESCE(TRIM(CAST(FeeType AS TEXT)), '')
    WHEN '' THEN 'مبلغ مقطوع'
    WHEN '0' THEN 'مبلغ مقطوع'
    WHEN '0.0' THEN 'مبلغ مقطوع'
    WHEN '1' THEN 'مبلغ مقطوع'
    WHEN '1.0' THEN 'مبلغ مقطوع'
    WHEN '2' THEN 'نسبة مئوية'
    WHEN '2.0' THEN 'نسبة مئوية'
    ELSE FeeType
END
WHERE FeeType IS NULL
   OR TRIM(CAST(FeeType AS TEXT)) IN
      ('', '0', '0.0', '1', '1.0', '2', '2.0');");

            migrationBuilder.AlterColumn<string>(
                name: "FeeType",
                table: "SupervisionContracts",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "INTEGER");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // عكس تحويل Up: النصان ذوا المصدر الرقمي
            // يعودان إلى رقميهما (0 غير المحدد يعود 1،
            // وهو الرقم القانوني لـ«مبلغ مقطوع»)، وأي
            // قيمة أخرى — ومنها «راتب شهري» النصية و«3»
            // المجهولة — تبقى كما هي في عمود INTEGER
            // (ألفته لا تحوّل النص العربي) دون اختراع
            // ترقيم لا مصدر له.
            migrationBuilder.Sql(@"
UPDATE SupervisionContracts
SET FeeType = CASE COALESCE(TRIM(CAST(FeeType AS TEXT)), '')
    WHEN '' THEN 1
    WHEN 'مبلغ مقطوع' THEN 1
    WHEN 'نسبة مئوية' THEN 2
    ELSE FeeType
END
WHERE FeeType IS NULL
   OR TRIM(CAST(FeeType AS TEXT)) IN
      ('', 'مبلغ مقطوع', 'نسبة مئوية');");

            migrationBuilder.AlterColumn<int>(
                name: "FeeType",
                table: "SupervisionContracts",
                type: "INTEGER",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT");

            // بعد Up صار NULL مسموحًا في LicenseCostItems
            // وقد توجد صفوف به فعلًا، ففرض NOT NULL هنا
            // دون معالجة يُفشل الرجوع. تُملأ القيم
            // الفارغة بمعناها المعتمد في النموذج
            // (LicenseCostItem: NULL = سارٍ من 2024-01-01
            // وفعّال، وهو افتراضيا ترحيل التسعير المرن)
            // قبل تغيير العمودين.
            // إعادة بناء SQLite عند AlterColumn قد تعيد
            // IsActive المملوء إلى 0 (هدف المصمم bool?
            // بينما العملية bool غير قابل للفراغ)، فنحفظ
            // معرفات الصفوف الفارغة أصلًا في جدول مؤقت
            // ونعيد ملأها بعد إعادة البناء، دون مساس
            // بصف غير فعّال حقًا.
            migrationBuilder.Sql(@"
CREATE TEMP TABLE align_down_null_active AS
SELECT Id FROM LicenseCostItems WHERE IsActive IS NULL;
UPDATE LicenseCostItems
SET EffectiveFrom = '2024-01-01 00:00:00'
WHERE EffectiveFrom IS NULL;
UPDATE LicenseCostItems
SET IsActive = 1
WHERE IsActive IS NULL;");

            migrationBuilder.AlterColumn<bool>(
                name: "IsActive",
                table: "LicenseCostItems",
                type: "INTEGER",
                nullable: false,
                oldClrType: typeof(bool),
                oldType: "INTEGER",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTime>(
                name: "EffectiveFrom",
                table: "LicenseCostItems",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.Sql(@"
UPDATE LicenseCostItems
SET IsActive = 1
WHERE Id IN (SELECT Id FROM align_down_null_active);
DROP TABLE align_down_null_active;");

            migrationBuilder.AlterColumn<string>(
                name: "Id",
                table: "ChangeOrderEvents",
                type: "TEXT",
                maxLength: 36,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 36);

            migrationBuilder.AddColumn<decimal>(
                name: "Balance",
                table: "SuppliersOrContractors",
                type: "decimal(18, 2)",
                nullable: false,
                defaultValue: 0m);

            // استعادة الأرصدة غير الصفرية التي أرشفها Up
            // قبل حذف العمود: الرجوع يعيد القيم لأصحابها لا
            // أصفارًا فوقها، وبلا CAST AS REAL صريح يفقد
            // دقة النص المؤرشف. قيد صاحبه حُذف بعد Up لا
            // يُحذف مع الأرشيف: يبقى وحده في الصف لمراجعة
            // يدوية، ولا يُحذف الصف إلا إن استُعيدت قيوده
            // كلها فعلًا.
            migrationBuilder.Sql(@"
UPDATE SuppliersOrContractors
SET Balance = (
    SELECT json_extract(entry.value, '$.balance')
    FROM AppMetaEntries archive,
         json_each(archive.Value) entry
    WHERE archive.Key =
          'archived-supplier-or-contractor-balances'
      AND CAST(json_extract(entry.value, '$.id') AS INTEGER)
          = SuppliersOrContractors.ID)
WHERE EXISTS (
    SELECT 1
    FROM AppMetaEntries archive,
         json_each(archive.Value) entry
    WHERE archive.Key =
          'archived-supplier-or-contractor-balances'
      AND CAST(json_extract(entry.value, '$.id') AS INTEGER)
          = SuppliersOrContractors.ID);
UPDATE AppMetaEntries
SET Value = (
    SELECT json_group_array(json(entry.value))
    FROM json_each(AppMetaEntries.Value) entry
    WHERE CAST(json_extract(entry.value, '$.id') AS INTEGER)
          NOT IN (SELECT ID FROM SuppliersOrContractors)),
    LastUpdated = datetime('now')
WHERE Key = 'archived-supplier-or-contractor-balances'
  AND EXISTS (
    SELECT 1
    FROM json_each(AppMetaEntries.Value) entry
    WHERE CAST(json_extract(entry.value, '$.id') AS INTEGER)
          NOT IN (SELECT ID FROM SuppliersOrContractors));
DELETE FROM AppMetaEntries
WHERE Key = 'archived-supplier-or-contractor-balances'
  AND NOT EXISTS (
    SELECT 1
    FROM json_each(AppMetaEntries.Value) entry
    WHERE CAST(json_extract(entry.value, '$.id') AS INTEGER)
          NOT IN (SELECT ID FROM SuppliersOrContractors));");
        }
    }
}

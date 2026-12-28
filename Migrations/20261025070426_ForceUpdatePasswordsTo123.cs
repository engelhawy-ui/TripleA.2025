using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class ForceUpdatePasswordsTo123 : Migration
    {
        // مُحيَّد أمنيًا (2026-12-26): كان هذا الترحيل يعيد تعيين
        // كلمات مرور حسابات قائمة إلى قيم ثابتة معروفة (وبعض
        // السلسلة كان يعيد تسمية المستخدم Id=1 أيضًا)، فيدمّر
        // كلمة مرور غيّرها صاحبها أصلًا عند ترقية قاعدة لم تطبّق
        // السلسلة بعد، ويترك حسابًا معروف كلمة المرور على قاعدة
        // جديدة. لا عملية الآن في Up ولا Down (الرجوع لا يُحيي
        // قيمًا معروفة قديمة).
        //
        // لماذا لا يكسر هذا قواعد مطبَّقة؟ EF Core يطابق سجل
        // __EFMigrationsHistory بمعرّف الترحيل فقط (لا بصمة
        // لمحتوى الجسم)، والمعرّف واسم الصنف وملف Designer
        // والنموذج الهدف لم تتغير، فلا يُعاد تشغيله على قاعدة
        // طبّقته، ولا يتغير مخطط أي قاعدة. أثره فقط: قاعدة لم
        // تطبّقه بعد تحتفظ بأسماء مستخدميها وكلمات مرورهم كما
        // هي عند الترقية.
        //
        // قاعدة جديدة تبدأ بلا مستخدمين (أُزيل زرع InitialCreate)
        // ومديرها الأول يُنشأ من شاشة أول تشغيل بالاسم وكلمة
        // المرور اللذين يختارهما صاحب البرنامج
        // (FirstRunAdminService). قاعدة طبّقت السلسلة تاريخيًا
        // وما زال فيها هاش افتراضي معروف يبطله DefaultAccountGuard
        // عند بدء التشغيل (تعطيل/فرض تغيير ببصمة أحادية الاتجاه).
        // انظر docs/SECURITY-DEFAULT-ACCOUNTS.md.

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}

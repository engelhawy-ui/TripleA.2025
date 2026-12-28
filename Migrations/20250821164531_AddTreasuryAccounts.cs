using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <summary>
    /// كلاس فارغ بنفس معرّف ترحيل قديم مطبق أصلًا في قاعدة
    /// المكتب وغائب من الكود (قرار سند 2026-12-28: لا قائمة
    /// سماح في الحارس، بل كلاس هجرة فارغ بنفس المعرّف).
    /// إثبات الأثر من المخطط الفعلي: جدول TreasuryAccounts موجود فعليًا في المخطط المجهّل (Id/AccountName/LastUpdated بعد حذف Balance لاحقًا بترحيل معروف)، ونموذج الهدف قبل الفترة وبعدها (20250817 ثم 20250917) لا يختلف إلا بجدولي Contracts/ContractItems الخاصين بترحيل 20250917 نفسه؛ فلا أثر نموذجي متبقٍ لهذا الترحيل.
    /// لذلك Up/Down فارغان عمدًا: على قاعدة المكتب الترحيل
    /// مطبق أصلًا فيُعرف ولا يُعاد، وعلى قاعدة جديدة لا يغيّر
    /// شيئًا لأن آثاره ممثلة أصلًا في نموذج الهدف المحيط.
    /// نموذج الهدف في Designer نسخة من نموذج الترحيل السابق
    /// له زمنيًا، فيكون فرق differ صفرًا كما في العمليات.
    /// </summary>
    public partial class AddTreasuryAccounts : Migration
    {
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

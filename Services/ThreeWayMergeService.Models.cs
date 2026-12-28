// أنواع نتيجة الدمج الثلاثي واستثناء الرفض.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// سجل تعارض واحد اكتشفه الدمج الثلاثي — يُكتب في جدول _MergeConflicts داخل قاعدة
    /// البيانات الناتجة عن الدمج، ويُعرض لاحقاً على المستخدم ليحسمه بنفسه.
    /// </summary>
    public sealed class MergeConflictRecord
    {
        public string TableName { get; set; } = string.Empty;
        /// <summary>المفتاح الأساسي للصف (كنص بثقافة ثابتة).</summary>
        public string RowKey { get; set; } = string.Empty;
        /// <summary>اسم الحقل المتعارض، أو "__ROW__" لتعارض حذف-مقابل-تعديل على الصف كله.</summary>
        public string FieldName { get; set; } = string.Empty;
        /// <summary>القيمة في نسخة الأصل (الأب المشترك). لتعارض __ROW__: لقطة JSON للصف كاملاً.</summary>
        public string? BaseValue { get; set; }
        /// <summary>القيمة في النسخة المحلية، أو "DELETED" إذا حُذف الصف محلياً.</summary>
        public string? LocalValue { get; set; }
        /// <summary>القيمة في النسخة السحابية، أو "DELETED" إذا حُذف الصف سحابياً.</summary>
        public string? CloudValue { get; set; }
    }

    /// <summary>نتيجة عملية الدمج الثلاثي: عدّادات + سجلات التعارض + نتيجة فحوص السلامة.</summary>
    public sealed class MergeResult
    {
        public int TablesProcessed { get; set; }
        public int RowsWritten { get; set; }
        public int LocalAdds { get; set; }
        public int CloudAdds { get; set; }
        /// <summary>عدد صفوف السحابة التي أُعيد ترقيمها بسبب تصادم المعرفات.</summary>
        public int AddsRemapped { get; set; }
        /// <summary>عدد صفوف الأصل التي سقطت (حذف نظيف من جانب واحد أو من الجانبين).</summary>
        public int RowsDeleted { get; set; }
        public List<MergeConflictRecord> Conflicts { get; } = new List<MergeConflictRecord>();
        /// <summary>
        /// تحذيرات عربية صريحة عن قرارات مخطط/روابط اتخذها الدمج حفاظاً على البيانات
        /// (جدول غائب في نسخة عومل كغير معدَّل، قيد NOT NULL خُفّف لاستيعاب نسخة أقدم…)
        /// — لا قرار صامت أبداً؛ على المستدعي تسجيلها أو عرضها.
        /// </summary>
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>إعادة الترقيم لكل جدول: معرف سحابي قديم ← معرف جديد.</summary>
        public Dictionary<string, Dictionary<long, long>> RemapsByTable { get; } = new Dictionary<string, Dictionary<long, long>>();
        public bool IntegrityOk { get; set; }
        public int ForeignKeyViolations { get; set; }
        /// <summary>إشعارات مكررة أُزيلت بمفتاح طبيعي (نفس الإشعار وُلّد على الجهازين).</summary>
        public int NotificationsDeduplicated { get; set; }
        /// <summary>
        /// صفوف مكررة المحتوى أُزيلت لتصادم مفتاح طبيعي فريد
        /// (نفس الكيان أُنشئ على الجهازين بمعرفين): بقي صف
        /// واحد وأُعيد توجيه روابط المزال إليه، بلا تعارض.
        /// </summary>
        public int NaturalKeyDeduplicated { get; set; }
        /// <summary>
        /// تصادمات مفتاح طبيعي فريد بمحتوى مختلف حُسمت بلا
        /// رفض المزامنة كلها: بقي صف واحد في الجدول وحُفظ
        /// الآخر كاملًا في تعارض __ROW__ ليحسمه المستخدم.
        /// </summary>
        public int NaturalKeyConflicts { get; set; }
    }

    /// <summary>
    /// رفض الدمج لأن إتمامه كان سيضيّع بيانات أو يوجّه رابطاً لصف آخر بصمت.
    /// الرسالة عربية صريحة جاهزة للعرض/الحفظ كتحذير؛ لم تُكتب أي نسخة عند رميه
    /// (ملف الناتج يُحذف إن كان قد بدأ)، والنسخ الثلاث المدخلة لا تُمس أبداً.
    /// </summary>
    public sealed class MergeRefusedException : Exception
    {
        public MergeRefusedException(string message) : base(message) { }
    }
}

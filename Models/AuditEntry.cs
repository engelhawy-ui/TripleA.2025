using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// سطر واحد في سجل تدقيق تغييرات البيانات (بند 6): من غيّر
    /// ماذا ومتى ومن أي جهاز، والقيمة قبل وبعد على مستوى الحقل.
    ///
    /// يعيش في جدول داخل القاعدة ليُكتب ذريًا في معاملة التغيير
    /// نفسها ويسافر مع النسخ والمزامنة، بمعالجات سند الملزمة:
    /// - مفتاح GUID نصي: لا تصادم معرفات ولا إعادة ترقيم عند الدمج.
    /// - سلسلة بصمات لكل جهاز/مقطع (DeviceId + SegmentId +
    ///   Sequence + PrevHash/Hash)، لا سلسلة عالمية تنكسر بتفرع
    ///   جهازين. الاستعادة تبدأ مقطعًا جديدًا فلا يبدو الرجوع
    ///   للخلف فجوة في مقطع قديم.
    /// - الدمج إلحاقي صريح (اتحاد بالـ GUID) في
    ///   ThreeWayMergeService، والجدول مستثنى من بصمة محتوى
    ///   المزامنة ومقارنة التغييرات فلا يصنع حدث تدقيق وحده
    ///   «تغييرًا» وهميًا يستدعي رفعًا.
    /// - لا أسرار أبدًا: كلمات المرور وبصماتها والمفاتيح تُحجب
    ///   قبل الكتابة (DataAuditService)، والهاتف/رقم البطاقة
    ///   يُقنَّعان جزئيًا.
    /// مقاومة العبث كشف لا منع: من يملك ملف القاعدة فيزيائيًا
    /// يستطيع العبث، والسلسلة تكشفه عند التحقق.
    /// </summary>
    [Table("AuditEntries")]
    public class AuditEntry
    {
        /// <summary>معرّف GUID نصي — هوية الدمج الإلحاقي.</summary>
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        /// <summary>معرّف ثابت لهذا الجهاز (يولَّد مرة ويحفظ محليًا).</summary>
        [Required]
        [MaxLength(36)]
        public string DeviceId { get; set; } = string.Empty;

        /// <summary>
        /// مقطع السلسلة على هذا الجهاز: يبدأ جديدًا بعد كل
        /// استعادة، فأحداث ما قبل الاستعادة وما بعدها مقطعان
        /// مميزان لا سلسلة واحدة مكسورة.
        /// </summary>
        [Required]
        [MaxLength(36)]
        public string SegmentId { get; set; } = string.Empty;

        /// <summary>تسلسل داخل الجهاز/المقطع يبدأ من 1 بلا فجوات.</summary>
        public long Sequence { get; set; }

        /// <summary>بصمة السطر السابق في المقطع، أو GENESIS للمقطع.</summary>
        [Required]
        [MaxLength(128)]
        public string PrevHash { get; set; } = string.Empty;

        /// <summary>بصمة SHA-256 لهذا السطر بمحتواه وسابقه.</summary>
        [Required]
        [MaxLength(64)]
        public string Hash { get; set; } = string.Empty;

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>إزاحة توقيت الجهاز بالدقائق وقت الحدث.</summary>
        public int LocalOffsetMinutes { get; set; }

        /// <summary>معرّف ارتباط عملية الحفظ الواحدة (يربط المرايا بأصلها).</summary>
        [Required]
        [MaxLength(36)]
        public string CorrelationId { get; set; } = string.Empty;

        /// <summary>اسم مستخدم الجلسة؛ فارغ في المسار النظامي.</summary>
        [MaxLength(100)]
        public string? ActorUsername { get; set; }

        /// <summary>دور مستخدم الجلسة وقت الحدث.</summary>
        [MaxLength(50)]
        public string? ActorRole { get; set; }

        /// <summary>
        /// رقم مستخدم الجلسة كلقطة تاريخية لا رابط حي: حذف
        /// المستخدم أو إعادة ترقيمه عند الدمج لا يعيد توجيه
        /// السطر لشخص آخر، لذلك ليس مفتاحًا خارجيًا ولا عمود
        /// ‎*Id يصلحه الدمج.
        /// </summary>
        public int? ActorUserKey { get; set; }

        /// <summary>User = جلسة حقيقية، System = مسار نظامي معرّف بسبب.</summary>
        [Required]
        [MaxLength(20)]
        public string ActorType { get; set; } = "User";

        /// <summary>اسم الجهاز كما يعرفه نظام التشغيل.</summary>
        [MaxLength(100)]
        public string? MachineName { get; set; }

        /// <summary>نوع الكيان التقني (Client/Transaction...).</summary>
        [Required]
        [MaxLength(100)]
        public string EntityType { get; set; } = string.Empty;

        /// <summary>اسم جدول الكيان في القاعدة.</summary>
        [MaxLength(100)]
        public string? TableName { get; set; }

        /// <summary>مفتاح الصف كنص (بعد توليده عند الإضافة).</summary>
        [MaxLength(100)]
        public string EntityKey { get; set; } = string.Empty;

        /// <summary>Created / Updated / Deleted.</summary>
        [Required]
        [MaxLength(20)]
        public string Action { get; set; } = string.Empty;

        /// <summary>وصف عربي مقروء: «تعديل معاملة عميل: المبلغ من … إلى …».</summary>
        [Required]
        [MaxLength(1000)]
        public string Summary { get; set; } = string.Empty;

        /// <summary>
        /// فروق الحقول JSON: [{Field, Old, New, IsMoney}] —
        /// عند الحذف لقطة الصف كاملة، وعند الإنشاء قيمه.
        /// </summary>
        public string ChangesJson { get; set; } = "[]";

        /// <summary>سبب اختياري/نظامي إن وُجد؛ لا يُخترع أبدًا.</summary>
        [MaxLength(500)]
        public string? Reason { get; set; }

        // ----- عرض عربي للشاشة -----
        [JsonIgnore]
        [NotMapped]
        public string OccurredAtText =>
            OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

        [JsonIgnore]
        [NotMapped]
        public string ActorText => ActorType == "System"
            ? "نظام" + (string.IsNullOrWhiteSpace(Reason) ? "" : $" ({Reason})")
            : string.IsNullOrWhiteSpace(ActorUsername)
                ? "—"
                : string.IsNullOrWhiteSpace(ActorRole)
                    ? ActorUsername
                    : $"{ActorUsername} ({ActorRole})";

        [JsonIgnore]
        [NotMapped]
        public string ActionText => Action switch
        {
            "Created" => "إنشاء",
            "Updated" => "تعديل",
            "Deleted" => "حذف",
            _ => Action
        };
    }
}

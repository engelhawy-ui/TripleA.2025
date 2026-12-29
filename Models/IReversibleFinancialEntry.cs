namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// حقول العكس المشتركة (نقطة Claude 2) على كل جدول مالي
    /// في المرحلة الأولى. العكس صف مقابل مرتبط بمبلغ سالب
    /// بنفس النوع والطرف بتاريخ يوم العكس، لا علم حالة وحده:
    /// المجاميع القائمة تجمع الصفوف فيوازنها المقابل ذاتيًا
    /// بلا لمس كل موقع جمع. على الأصل: ReversedById وسبب
    /// العكس ووقته ومنفّذه؛ على صف العكس: ReversalOfId
    /// والسبب والوقت والمنفّذ أنفسهم. روابط رقمية بلا مفتاح
    /// أجنبي (كنموذج روابط المرايا القائم) مع فهرس فريد على
    /// كلٍّ منهما في التهيئة: عكس واحد لكل أصل.
    /// ملف مستقل حتى يربطه مضيف البوابة وحده بلا جرّ كيانات
    /// الفترات وخدمتها إلى عمليته.
    /// </summary>
    public interface IReversibleFinancialEntry
    {
        int? ReversalOfId { get; set; }
        int? ReversedById { get; set; }
        string? ReversalReason { get; set; }
        DateTime? ReversedAtUtc { get; set; }
        string? ReversedByUsername { get; set; }
    }
}

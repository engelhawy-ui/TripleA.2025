// IAppLogger.cs
// منفذ تسجيل تشخيصي (طبقة العقود): الخدمات تطلب كتابة سطر
// سجل دون أن تعرف ملف السجل ولا صنف الواجهة المضيف.
// هذا هو المخرج الموثق في docs/ARCHITECTURE-LAYERS.md
// لاعتماد الخدمات العكسي على تسجيل المضيف: عقد نقي هنا،
// ومحوّل فوق سجل البرنامج المدوّر في
// Services/Composition/CoreServiceAdapters.cs يسجّله جذر
// التركيب مرة واحدة. المستدعون القائمون لا يُلمسون في هذه
// الموجة؛ الكود الجديد القابل للحقن يفضّل هذا المنفذ.
// التسجيل لا يرمي أبدًا: فشل السجل لا يعطّل العمل.

namespace SimpleAccountingAppNew.Services.Contracts
{
    /// <summary>
    /// سجل تشخيصي بلا واجهة ولا ملف: مصدر ورسالة وخطأ اختياري.
    /// التنفيذ يقرر الوجهة والتدوير والتنسيق. هذا ليس سجل
    /// تدقيق وظيفيًا (تصدير/صلاحيات)؛ ذاك له عقوده الخاصة.
    /// </summary>
    public interface IAppLogger
    {
        void Info(string source, string message);

        void Warning(string source, string message);

        void Error(string source, string message,
            Exception? exception = null);
    }
}

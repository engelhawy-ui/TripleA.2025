// OfficeCommandPipeline.cs
// خط تنفيذ أمر كاتب واحد لكل مضيف (WPF داخليًا اليوم، بوابة
// ويب غدًا) حتى لا تتفرع قواعد القبول بين مضيف وآخر:
//   1) فاعل صريح صالح + صلاحية دوره (مصفوفة PermissionService
//      نفسها، بلا CurrentUser عالمي وبلا مصفوفة ثانية).
//   2) تحقق الأمر الخاص (اختياري، قبل أي تنفيذ/إعادة).
//   3) تنفيذ بعدم تكرار: إعادة الإرسال تعيد النتيجة الأولى.
// الترتيب مقصود: الصلاحية قبل إعادة النتيجة المحفوظة، فمن
// فقد صلاحيته أو تغيّر دوره لا يستلم نتيجة تنفيذ سابق،
// والتحقق قبل الحفظ فلا تُحفظ نتيجة أمر مرفوض أصلًا.
// المنفّذ الفعلي (قاعدة بيانات/مرآة خزينة) يبقى خلف handler
// يمرره تنفيذ الخدمة؛ هذا الخط لا يعرف EF ولا WPF ولا شبكة.

namespace SimpleAccountingAppNew.Services.WebApi
{
    public sealed class OfficeCommandPipeline
    {
        private readonly IdempotentCommandExecutor _executor;

        public OfficeCommandPipeline(IdempotentCommandExecutor executor) =>
            _executor = executor
                ?? throw new ArgumentNullException(nameof(executor));

        /// <summary>
        /// ينفّذ أمرًا كاتبًا بالترتيب الثابت أعلاه.
        /// <paramref name="operation"/> اسم عملية ثابت يفصل
        /// نطاق مفاتيح عدم التكرار بين العمليات (مثل
        /// "RecordClientTransaction") — لا يُشتق من بيانات
        /// العميل حتى لا يتلاعب بفصل النطاقات.
        /// <paramref name="validate"/> تحقق الأمر الخاص يعيد
        /// نتيجة فشل أو null للقبول (حراس OfficeServiceGuard).
        /// </summary>
        public async Task<OfficeServiceResult<T>> ExecuteAsync<T>(
            OfficeActorContext actor,
            string operation,
            OfficeCommand command,
            AppPermission permission,
            Func<CancellationToken, Task<OfficeServiceResult<T>>> handler,
            Func<OfficeServiceResult<T>?>? validate = null,
            CancellationToken cancellationToken = default)
        {
            OfficeServiceResult<T>? failure =
                OfficeServiceGuard.CheckCommand<T>(actor, command, permission);
            if (failure != null)
                return failure;

            if (validate != null)
            {
                OfficeServiceResult<T>? invalid = validate();
                if (invalid != null)
                    return invalid;
            }

            return await _executor.ExecuteAsync(
                    actor, operation, command, handler, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}

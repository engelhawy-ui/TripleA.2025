// IdempotentCommandExecutor.cs
// تنفيذ أوامر الكتابة بعدم تكرار (idempotency) لطبقة الخدمات:
// إعادة إرسال الأمر نفسه (انقطاع شبكة، ضغطة مزدوجة، إعادة
// محاولة عميل ويب) تعيد نتيجة التنفيذ الأول ولا تنفّذ ثانية،
// فلا يتضاعف قيد مالي أبدًا بسبب إعادة إرسال.
//
// قواعد ثابتة:
// - نطاق المفتاح = (شركة × مستخدم × عملية × مفتاح العميل):
//   مفتاح مستخدم آخر أو شركة أخرى لا يعيد نتيجة غيره ولا
//   يسرّبها، ومفتاح عملية لا يصطدم بمفتاح عملية أخرى.
// - بصمة الأمر (SHA-256 لحمولته): نفس المفتاح بحمولة مختلفة
//   خطأ عميل يُرفض DuplicateRequest ولا يُنفَّذ ولا يعيد
//   نتيجة الحمولة الأولى. الاتجاه الآمن دائمًا: الرفض لا
//   التنفيذ الثاني.
// - النجاح وحده يُحفظ ويُعاد: أمر فشل (تحقق/تعارض/داخلي) لم
//   يلتزم بشيء، فيجوز إعادة محاولته بالمفتاح نفسه بعد إصلاح
//   سببه. النجاح الملتزم هو ما يجب ألا يتكرر.
// - طلبات متزامنة بالمفتاح نفسه تنفيذ واحد (single-flight):
//   الباقون ينتظرون نتيجته بدل تنفيذ متوازٍ، وبصمة مختلفة
//   أثناء التنفيذ تُرفض بعد اكتماله.
// - استثناءات المنفّذ لا تعبر الحدود: تتحول Internal برسالة
//   عربية عامة بلا نص الاستثناء.
//
// حدود هذه الموجة: المخزن الذاكري أدناه لعملية واحدة
// (WPF/اختبارات) — ليس دائمًا ولا مشتركًا بين مضيفين. مضيف
// الويب المستقبلي ملزم بتنفيذ IIdempotencyStore فوق قاعدة
// البيانات داخل معاملة القيد نفسها (حفظ النتيجة والتزام
// القيد ذريًا)، وإلا بقيت نافذة تكرار عند سقوط المضيف بين
// الالتزام والحفظ. لا خادم شبكي هنا ولا بيانات حية.
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services.WebApi
{
    /// <summary>سجل نتيجة أمر منفَّذ محفوظة لإعادة الإرسال.</summary>
    public sealed record IdempotencyRecord(
        string ScopeKey,
        string Fingerprint,
        string ResultJson,
        DateTime StoredAtUtc,
        DateTime ExpiresAtUtc);

    /// <summary>
    /// مخزن نتائج عدم التكرار. التنفيذ الشبكي المستقبلي فوق
    /// قاعدة البيانات داخل معاملة الأمر نفسها (انظر رأس الملف).
    /// </summary>
    public interface IIdempotencyStore
    {
        Task<IdempotencyRecord?> TryGetAsync(
            string scopeKey, CancellationToken cancellationToken = default);

        Task SaveAsync(
            IdempotencyRecord record,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// مخزن ذاكري لعملية واحدة مع انتهاء صلاحية. للاختبارات
    /// ولمضيف WPF الداخلي فقط — لا يدّعي دوامًا ولا مشاركة
    /// بين مضيفين، فلا يُستخدم وحده خلف بوابة ويب متعددة النسخ.
    /// </summary>
    public sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly ConcurrentDictionary<string, IdempotencyRecord>
            _records = new(StringComparer.Ordinal);
        private readonly Func<DateTime> _utcNow;

        public InMemoryIdempotencyStore(Func<DateTime>? utcNow = null) =>
            _utcNow = utcNow ?? (() => DateTime.UtcNow);

        /// <summary>عدد السجلات المحفوظة (تشخيص/اختبار).</summary>
        public int Count => _records.Count;

        public Task<IdempotencyRecord?> TryGetAsync(
            string scopeKey, CancellationToken cancellationToken = default)
        {
            if (_records.TryGetValue(scopeKey, out IdempotencyRecord? record))
            {
                if (record.ExpiresAtUtc > _utcNow())
                    return Task.FromResult<IdempotencyRecord?>(record);
                // منتهي: يُحذف ولا يُعاد — مفتاح بعد انتهائه
                // قصد كتابة جديد مشروع.
                _records.TryRemove(
                    new System.Collections.Generic.KeyValuePair<
                        string, IdempotencyRecord>(scopeKey, record));
            }
            return Task.FromResult<IdempotencyRecord?>(null);
        }

        public Task SaveAsync(
            IdempotencyRecord record,
            CancellationToken cancellationToken = default)
        {
            _records[record.ScopeKey] = record;
            if (_records.Count > 1024)
                PurgeExpired();
            return Task.CompletedTask;
        }

        private void PurgeExpired()
        {
            DateTime now = _utcNow();
            foreach (var pair in _records)
                if (pair.Value.ExpiresAtUtc <= now)
                    _records.TryRemove(pair);
        }
    }

    /// <summary>منفّذ أوامر بعدم تكرار فوق مخزن نتائج.</summary>
    public sealed class IdempotentCommandExecutor
    {
        private static readonly TimeSpan DefaultRetention =
            TimeSpan.FromHours(24);

        private readonly IIdempotencyStore _store;
        private readonly TimeSpan _retention;
        private readonly Func<DateTime> _utcNow;
        private readonly ConcurrentDictionary<string, Lazy<Task<Outcome>>>
            _inFlight = new(StringComparer.Ordinal);

        private sealed record Outcome(
            string Fingerprint, string ResultJson);

        public IdempotentCommandExecutor(
            IIdempotencyStore store,
            TimeSpan? retention = null,
            Func<DateTime>? utcNow = null)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _retention = retention ?? DefaultRetention;
            if (_retention <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(retention),
                    "مدة حفظ نتيجة عدم التكرار يجب أن تكون موجبة.");
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        /// <summary>
        /// مفتاح نطاق عدم التكرار: شركة × مستخدم × عملية ×
        /// مفتاح العميل، بفاصل لا يظهر في المكونات عادة حتى لا
        /// تتصادم تركيبات مختلفة بالتجاور النصي.
        /// </summary>
        public static string ScopeKey(
            OfficeActorContext actor, string operation,
            string idempotencyKey) =>
            string.Join("\u001f",
                actor.CompanyKey.Trim(),
                actor.UserKey.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                operation.Trim(),
                idempotencyKey.Trim());

        /// <summary>
        /// بصمة حمولة الأمر. إعادة الإرسال يجب أن تحمل الحمولة
        /// نفسها؛ أي اختلاف (ولو شكليًا كخانات عشرية) يُعامل
        /// اختلاف قصد ويُرفض بأمان بدل تنفيذ ثانٍ.
        /// </summary>
        public static string Fingerprint(OfficeCommand command)
        {
            string json = JsonSerializer.Serialize(
                command, command.GetType());
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(json));
            return Convert.ToHexString(hash);
        }

        /// <summary>
        /// ينفّذ الأمر مرة واحدة لكل (نطاق × مفتاح): إعادة
        /// الإرسال بالحمولة نفسها تعيد النتيجة المحفوظة دون
        /// استدعاء المنفّذ، وبحمولة مختلفة تُرفض. رمز إلغاء
        /// منشئ التنفيذ هو الحاكم للمنفّذ المشترك؛ إلغاء منتظر
        /// لاحق يوقف انتظاره وحده ولا يقتل تنفيذ غيره.
        /// </summary>
        public async Task<OfficeServiceResult<T>> ExecuteAsync<T>(
            OfficeActorContext actor, string operation,
            OfficeCommand command,
            Func<CancellationToken, Task<OfficeServiceResult<T>>> handler,
            CancellationToken cancellationToken = default)
        {
            if (actor == null || !actor.IsValid)
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.Unauthorized,
                    "جلسة غير صالحة — سجّل الدخول من جديد.");
            if (string.IsNullOrWhiteSpace(operation)
                || command == null
                || !command.HasValidIdempotencyKey
                || handler == null)
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "طلب كتابة بلا مفتاح عدم تكرار صالح لا يُنفَّذ.");

            string scopeKey = ScopeKey(
                actor, operation, command.IdempotencyKey);
            string fingerprint = Fingerprint(command);

            for (int attempt = 0; ; attempt++)
            {
                IdempotencyRecord? stored = await _store
                    .TryGetAsync(scopeKey, cancellationToken)
                    .ConfigureAwait(false);
                if (stored != null)
                    return Replay<T>(stored.Fingerprint, stored.ResultJson,
                        fingerprint);

                Lazy<Task<Outcome>> lazy = _inFlight.GetOrAdd(scopeKey,
                    _ => new Lazy<Task<Outcome>>(() => RunAsync(
                        scopeKey, fingerprint, handler, cancellationToken)));

                // قيد مكتمل قبل وصولنا بقايا تنفيذ سابق (نجاحه
                // في المخزن وفحصناه أعلاه، أو فشل غير محفوظ):
                // لا نلتحق به، بل نرفعه ونعيد المحاولة مرة —
                // وإلا علقت إعادة محاولة مشروعة بنتيجة قديمة.
                if (attempt == 0 && lazy.IsValueCreated
                    && lazy.Value.IsCompleted)
                {
                    _inFlight.TryRemove(
                        new System.Collections.Generic.KeyValuePair<
                            string, Lazy<Task<Outcome>>>(scopeKey, lazy));
                    continue;
                }

                // تنظيف عند الاكتمال ولو ألغى كل المنتظرين
                // انتظارهم، فلا يعلق قيد مكتمل في الخريطة.
                _ = lazy.Value.ContinueWith(
                    _ => _inFlight.TryRemove(
                        new System.Collections.Generic.KeyValuePair<
                            string, Lazy<Task<Outcome>>>(scopeKey, lazy)),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                try
                {
                    Outcome outcome = await lazy.Value
                        .WaitAsync(cancellationToken).ConfigureAwait(false);
                    return Replay<T>(outcome.Fingerprint,
                        outcome.ResultJson, fingerprint);
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    return OfficeServiceResult<T>.Fail(
                        OfficeServiceErrorCode.Internal,
                        "أُلغي الطلب قبل اكتماله — لم يُحسم تنفيذه، حدّث البيانات قبل إعادة المحاولة.");
                }
            }
        }

        private async Task<Outcome> RunAsync<T>(
            string scopeKey, string fingerprint,
            Func<CancellationToken, Task<OfficeServiceResult<T>>> handler,
            CancellationToken cancellationToken)
        {
            try
            {
                // إعادة فحص داخل التنفيذ الواحد: نتيجة قد تكون
                // حُفظت من مضيف آخر بين الفحص الأول والبدء.
                IdempotencyRecord? stored = await _store
                    .TryGetAsync(scopeKey, cancellationToken)
                    .ConfigureAwait(false);
                if (stored != null)
                    return new Outcome(stored.Fingerprint, stored.ResultJson);

                OfficeServiceResult<T> result;
                try
                {
                    result = await handler(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    result = OfficeServiceResult<T>.Fail(
                        OfficeServiceErrorCode.Internal,
                        "أُلغي الطلب قبل اكتماله — لم يُحسم تنفيذه، حدّث البيانات قبل إعادة المحاولة.");
                }
                catch (Exception)
                {
                    // لا نص استثناء يعبر الحدود أبدًا.
                    result = OfficeServiceResult<T>.Fail(
                        OfficeServiceErrorCode.Internal,
                        "حدث خطأ داخلي أثناء التنفيذ — لم يُحسم الطلب، حدّث البيانات قبل إعادة المحاولة.");
                }

                string resultJson = JsonSerializer.Serialize(result);
                if (result.Success)
                {
                    DateTime now = _utcNow();
                    try
                    {
                        await _store.SaveAsync(new IdempotencyRecord(
                                scopeKey, fingerprint, resultJson,
                                now, now + _retention),
                            CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // نجاح ملتزم يجب أن يُبلَّغ كما هو: إخفاؤه
                        // يدعو العميل لإعادة بمفتاح جديد = تكرار.
                        // دوام الحفظ عقد تنفيذ المخزن (معاملة
                        // واحدة مع القيد في تنفيذ قاعدة البيانات).
                    }
                }
                return new Outcome(fingerprint, resultJson);
            }
            catch (Exception)
            {
                // فشل المخزن نفسه قبل التنفيذ: لا تنفيذ بلا
                // حماية عدم تكرار، ولا استثناء يعبر الحدود.
                return new Outcome(fingerprint, JsonSerializer.Serialize(
                    OfficeServiceResult<T>.Fail(
                        OfficeServiceErrorCode.Internal,
                        "تعذّر التحقق من عدم تكرار الطلب — لم يُنفَّذ، حاول من جديد.")));
            }
        }

        private static OfficeServiceResult<T> Replay<T>(
            string storedFingerprint, string resultJson,
            string presentedFingerprint)
        {
            if (!string.Equals(storedFingerprint, presentedFingerprint,
                    StringComparison.Ordinal))
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.DuplicateRequest,
                    "مفتاح عدم التكرار نفسه استُخدم ببيانات مختلفة — حدّث البيانات وأرسل الطلب من جديد.");
            OfficeServiceResult<T>? result =
                JsonSerializer.Deserialize<OfficeServiceResult<T>>(resultJson);
            return result ?? OfficeServiceResult<T>.Fail(
                OfficeServiceErrorCode.Internal,
                "تعذّرت قراءة نتيجة الطلب السابق — حدّث البيانات قبل إعادة المحاولة.");
        }
    }
}

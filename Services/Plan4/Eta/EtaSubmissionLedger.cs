using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>حالة إيصال إرسال في سجل عدم التكرار.</summary>
    public enum EtaSubmissionReceiptStatus
    {
        /// <summary>سُجّل بدء الإرسال ولم تُسجَّل نتيجته بعد.</summary>
        Recorded = 0,
        Accepted = 1,
        Rejected = 2,
        /// <summary>
        /// قبلته المنظومة للتحقق بمعرّفها ولم تصدر نتيجته
        /// النهائية (valid/invalid) بعد. قيمة 3 عمدًا حتى لا
        /// يُعاد ترقيم الحالات المحفوظة أصلًا في القاعدة.
        /// </summary>
        Submitted = 3
    }

    /// <summary>
    /// إيصال محلي لبدء إرسال مستند ETA. المعرّف المحلي ليس مرجعًا من
    /// المنظومة ولا يدّعي إرسالًا فعليًا؛ غرضه منع تكرار نفس الإرسال.
    /// </summary>
    public sealed class EtaSubmissionReceipt
    {
        internal EtaSubmissionReceipt(
            string idempotencyKey,
            string internalId,
            string payloadHash,
            DateTimeOffset recordedAtUtc)
        {
            LocalReceiptId = Guid.NewGuid();
            IdempotencyKey = idempotencyKey;
            InternalId = internalId;
            PayloadHash = payloadHash;
            RecordedAtUtc = recordedAtUtc;
            Status = EtaSubmissionReceiptStatus.Recorded;
        }

        public Guid LocalReceiptId { get; }
        public string IdempotencyKey { get; }
        public string InternalId { get; }
        public string PayloadHash { get; }
        public DateTimeOffset RecordedAtUtc { get; }
        public EtaSubmissionReceiptStatus Status { get; internal set; }
        public string? EtaUuid { get; internal set; }
        public string? RejectionReason { get; internal set; }
    }

    /// <summary>نتيجة بدء إرسال: جديد، أو إعادة لنفس الإيصال، أو تعارض.</summary>
    public sealed class EtaSubmissionBeginResult
    {
        internal EtaSubmissionBeginResult(
            bool isNew, bool isConflict, EtaSubmissionReceipt? receipt, string? errorMessage)
        {
            IsNew = isNew;
            IsConflict = isConflict;
            Receipt = receipt;
            ErrorMessage = errorMessage;
        }

        /// <summary>أول مرة يُرى هذا المفتاح: على المستدعي تنفيذ الإرسال الخارجي.</summary>
        public bool IsNew { get; }
        /// <summary>نفس المفتاح بحمولة/مستند مختلف: خطأ يجب إيقافه لا تجاوزه.</summary>
        public bool IsConflict { get; }
        /// <summary>الإيصال (الجديد أو السابق عند الإعادة/التعارض).</summary>
        public EtaSubmissionReceipt? Receipt { get; }
        public string? ErrorMessage { get; }
        /// <summary>إعادة لنفس الإرسال: لا تُرسل من جديد، استخدم الإيصال السابق.</summary>
        public bool IsReplay => !IsNew && !IsConflict && Receipt != null;
    }

    /// <summary>
    /// سجل عدم تكرار إرسال ETA (idempotency) في الذاكرة، آمن للخيوط.
    /// نفس المفتاح + نفس المستند والحمولة = نفس الإيصال بلا إرسال ثانٍ؛
    /// نفس المفتاح بحمولة مختلفة = تعارض صريح. لا إرسال فعلي هنا إطلاقًا:
    /// المستدعي يرسل خارجًا فقط عندما تكون النتيجة IsNew.
    /// الحفظ الدائم (قاعدة بيانات) خطوة لاحقة خارج هذا المسار.
    /// </summary>
    public sealed class EtaSubmissionLedger
    {
        public const int MaxKeyLength = 128;

        private readonly Dictionary<string, EtaSubmissionReceipt> _byKey =
            new Dictionary<string, EtaSubmissionReceipt>(StringComparer.Ordinal);
        private readonly object _gate = new object();
        private readonly Func<DateTimeOffset> _clock;

        public EtaSubmissionLedger(Func<DateTimeOffset>? clock = null)
        {
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
        }

        public int Count
        {
            get { lock (_gate) { return _byKey.Count; } }
        }

        /// <summary>
        /// مفتاح عدم تكرار حتمي من الرقم الداخلي وبصمة الحمولة: إعادة
        /// المحاولة بنفس الحمولة تنتج نفس المفتاح، وأي تصحيح بعد رفض
        /// يغيّر البصمة فينتج مفتاحًا جديدًا لإرسال جديد مشروع.
        /// </summary>
        public static string DeriveKey(string internalId, string payloadHash)
        {
            if (string.IsNullOrWhiteSpace(internalId))
                throw new ArgumentException("الرقم الداخلي مطلوب لاشتقاق المفتاح.", nameof(internalId));
            if (string.IsNullOrWhiteSpace(payloadHash))
                throw new ArgumentException("بصمة الحمولة مطلوبة لاشتقاق المفتاح.", nameof(payloadHash));

            var material = "eta|" + internalId.Trim() + "|" + payloadHash.Trim();
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(material));
                var builder = new StringBuilder(bytes.Length * 2);
                foreach (var b in bytes)
                    builder.Append(b.ToString("x2"));
                return builder.ToString();
            }
        }

        /// <summary>تسجيل بدء إرسال أو استرجاع إيصاله السابق.</summary>
        public EtaSubmissionBeginResult TryBegin(
            string idempotencyKey, string internalId, string payloadHash)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
                return Conflict(null, "مفتاح عدم التكرار مطلوب.");
            var key = idempotencyKey.Trim();
            if (key.Length > MaxKeyLength)
                return Conflict(null, "مفتاح عدم التكرار أطول من الحد المسموح.");
            if (string.IsNullOrWhiteSpace(internalId) || string.IsNullOrWhiteSpace(payloadHash))
                return Conflict(null, "الرقم الداخلي وبصمة الحمولة مطلوبان.");

            lock (_gate)
            {
                EtaSubmissionReceipt? existing;
                if (_byKey.TryGetValue(key, out existing))
                {
                    var sameDocument =
                        string.Equals(existing.InternalId, internalId.Trim(), StringComparison.Ordinal) &&
                        string.Equals(existing.PayloadHash, payloadHash.Trim(), StringComparison.Ordinal);
                    return sameDocument
                        ? new EtaSubmissionBeginResult(false, false, existing, null)
                        : Conflict(
                            existing,
                            "مفتاح عدم التكرار مستخدم أصلًا لمستند/حمولة مختلفة؛ أوقف الإرسال وراجع.");
                }

                var receipt = new EtaSubmissionReceipt(
                    key, internalId.Trim(), payloadHash.Trim(), _clock());
                _byKey.Add(key, receipt);
                return new EtaSubmissionBeginResult(true, false, receipt, null);
            }
        }

        /// <summary>
        /// تسجيل دخول المستند تحقق المنظومة بمعرّفها (قبل
        /// النتيجة النهائية). بدونه يبقى الإيصال Recorded
        /// فيُقرأ بعد إعادة التشغيل «نتيجة مجهولة» ويضيع
        /// المعرّف اللازم للاستعلام. إعادة نفس المعرّف: نجاح
        /// بلا تغيير؛ معرّف مختلف أو نتيجة نهائية سابقة: رفض.
        /// </summary>
        public EtaLifecycleResult MarkSubmitted(
            string idempotencyKey, string etaUuid)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
                return EtaLifecycleResult.Fail(
                    "eta.idempotency_key_required", "مفتاح عدم التكرار مطلوب.");
            if (string.IsNullOrWhiteSpace(etaUuid))
                return EtaLifecycleResult.Fail(
                    "eta.uuid_required",
                    "معرّف ETA مطلوب لتسجيل دخول التحقق.");

            lock (_gate)
            {
                EtaSubmissionReceipt? receipt;
                if (!_byKey.TryGetValue(idempotencyKey.Trim(), out receipt))
                    return EtaLifecycleResult.Fail(
                        "eta.unknown_idempotency_key", "لا إيصال إرسال بهذا المفتاح.");

                if (receipt.Status == EtaSubmissionReceiptStatus.Recorded)
                {
                    receipt.Status = EtaSubmissionReceiptStatus.Submitted;
                    receipt.EtaUuid = etaUuid.Trim();
                    return EtaLifecycleResult.Ok();
                }
                var sameUuid = string.Equals(
                    receipt.EtaUuid, etaUuid.Trim(), StringComparison.Ordinal);
                return sameUuid
                    && receipt.Status != EtaSubmissionReceiptStatus.Rejected
                    ? EtaLifecycleResult.Ok()
                    : EtaLifecycleResult.Fail(
                        "eta.outcome_conflict",
                        "نتيجة الإرسال مسجلة أصلًا بشكل مختلف.");
            }
        }

        /// <summary>
        /// تسجيل النتيجة النهائية على الإيصال (من Recorded أو
        /// من Submitted بعد التحقق: valid قبولًا وinvalid
        /// رفضًا مع بقاء المعرّف). إعادة نفس النتيجة: نجاح بلا
        /// تغيير. نتيجة مخالفة لنتيجة نهائية مسجلة: رفض.
        /// </summary>
        public EtaLifecycleResult Complete(
            string idempotencyKey, bool accepted, string? etaUuidOrReason)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
                return EtaLifecycleResult.Fail(
                    "eta.idempotency_key_required", "مفتاح عدم التكرار مطلوب.");
            if (string.IsNullOrWhiteSpace(etaUuidOrReason))
                return EtaLifecycleResult.Fail(
                    "eta.outcome_detail_required",
                    accepted ? "معرّف ETA مطلوب لتسجيل القبول." : "سبب الرفض مطلوب.");

            lock (_gate)
            {
                EtaSubmissionReceipt? receipt;
                if (!_byKey.TryGetValue(idempotencyKey.Trim(), out receipt))
                    return EtaLifecycleResult.Fail(
                        "eta.unknown_idempotency_key", "لا إيصال إرسال بهذا المفتاح.");

                var wanted = accepted
                    ? EtaSubmissionReceiptStatus.Accepted
                    : EtaSubmissionReceiptStatus.Rejected;
                if (receipt.Status == EtaSubmissionReceiptStatus.Submitted)
                {
                    // نتيجة التحقق النهائية: القبول بنفس المعرّف
                    // المسجل، والرفض بسبب مع بقاء المعرّف للتدقيق.
                    if (accepted && !string.Equals(
                            receipt.EtaUuid, etaUuidOrReason.Trim(),
                            StringComparison.Ordinal))
                        return EtaLifecycleResult.Fail(
                            "eta.outcome_conflict",
                            "قبول بمعرّف ETA مختلف عن معرّف دخول التحقق.");
                    receipt.Status = wanted;
                    if (!accepted)
                        receipt.RejectionReason = etaUuidOrReason.Trim();
                    return EtaLifecycleResult.Ok();
                }
                if (receipt.Status != EtaSubmissionReceiptStatus.Recorded)
                {
                    var sameDetail = accepted
                        ? string.Equals(receipt.EtaUuid, etaUuidOrReason.Trim(), StringComparison.Ordinal)
                        : string.Equals(receipt.RejectionReason, etaUuidOrReason.Trim(), StringComparison.Ordinal);
                    return receipt.Status == wanted && sameDetail
                        ? EtaLifecycleResult.Ok()
                        : EtaLifecycleResult.Fail(
                            "eta.outcome_conflict", "نتيجة الإرسال مسجلة أصلًا بشكل مختلف.");
                }

                receipt.Status = wanted;
                if (accepted)
                    receipt.EtaUuid = etaUuidOrReason.Trim();
                else
                    receipt.RejectionReason = etaUuidOrReason.Trim();
                return EtaLifecycleResult.Ok();
            }
        }

        public EtaSubmissionReceipt? Find(string idempotencyKey)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
                return null;
            lock (_gate)
            {
                EtaSubmissionReceipt? receipt;
                return _byKey.TryGetValue(idempotencyKey.Trim(), out receipt) ? receipt : null;
            }
        }

        private static EtaSubmissionBeginResult Conflict(
            EtaSubmissionReceipt? receipt, string message) =>
            new EtaSubmissionBeginResult(false, true, receipt, message);
    }
}

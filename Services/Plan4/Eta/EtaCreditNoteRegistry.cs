
namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>
    /// سجل إشعارات دائنة ETA بسقف: مجموع الإشعارات الدائنة الفعّالة ضد
    /// فاتورة أصلية مقبولة لا يتجاوز إجماليها أبدًا، تراكميًا عبر كل
    /// الإشعارات لا لكل إشعار وحده.
    /// الفعّال = كل إشعار مسجَّل لم يُرفض (مسودة/موقعة/مرسلة/مقبولة تحجز
    /// من السقف حتى لا يتجاوز مجموع ما سيُرسَل الإجمالي، والمرفوض يحرّر
    /// حجزه فورًا). لا إرسال فعلي هنا؛ التسجيل والحساب فقط.
    /// </summary>
    public sealed class EtaCreditNoteRegistry
    {
        private readonly Dictionary<Guid, EtaDocument> _originalByCreditNoteId =
            new Dictionary<Guid, EtaDocument>();
        private readonly Dictionary<Guid, List<EtaDocument>> _creditNotesByOriginalId =
            new Dictionary<Guid, List<EtaDocument>>();
        private readonly object _gate = new object();

        /// <summary>
        /// تسجيل إشعار دائن ضد فاتورته الأصلية مع فحص السقف التراكمي.
        /// إعادة تسجيل نفس الزوج: نجاح بلا تغيير (idempotent).
        /// </summary>
        public EtaLifecycleResult Register(EtaDocument original, EtaDocument creditNote)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            if (creditNote == null) throw new ArgumentNullException(nameof(creditNote));

            lock (_gate)
            {
                EtaDocument? alreadyLinked;
                if (_originalByCreditNoteId.TryGetValue(creditNote.Id, out alreadyLinked))
                {
                    return alreadyLinked.Id == original.Id
                        ? EtaLifecycleResult.Ok()
                        : EtaLifecycleResult.Fail(
                            "eta.credit_note_linked_elsewhere",
                            "الإشعار الدائن مرتبط أصلًا بفاتورة أصلية أخرى.");
                }

                if (original.Kind != EtaDocumentKind.Invoice)
                    return EtaLifecycleResult.Fail(
                        "eta.original_not_invoice",
                        "الإشعار الدائن يُربط بفاتورة أصلية فقط.");
                if (original.Status != EtaDocumentStatus.Accepted)
                    return EtaLifecycleResult.Fail(
                        "eta.original_not_accepted",
                        "لا إشعار دائن إلا ضد فاتورة مقبولة عند المنظومة. الحالة الحالية: " +
                        EtaDocumentLifecycleService.ArabicStatus(original.Status) + ".");
                if (creditNote.Kind != EtaDocumentKind.CreditNote)
                    return EtaLifecycleResult.Fail(
                        "eta.not_credit_note", "المستند المسجَّل ليس إشعارًا دائنًا.");
                if (!EtaMoney.IsPositiveTwoDecimals(creditNote.TotalAmount))
                    return EtaLifecycleResult.Fail(
                        "eta.credit_amount_invalid",
                        "قيمة الإشعار الدائن يجب أن تكون موجبة وبقرشين على الأكثر.");

                var remaining = RemainingCreditLocked(original);
                if (creditNote.TotalAmount > remaining)
                    return EtaLifecycleResult.Fail(
                        "eta.credit_cap_exceeded",
                        "قيمة الإشعار الدائن تتجاوز المتبقي من سقف الفاتورة الأصلية. " +
                        "المتبقي: " + remaining.ToString("0.00") + " جنيه.");

                _originalByCreditNoteId.Add(creditNote.Id, original);
                List<EtaDocument>? list;
                if (!_creditNotesByOriginalId.TryGetValue(original.Id, out list))
                {
                    list = new List<EtaDocument>();
                    _creditNotesByOriginalId.Add(original.Id, list);
                }
                list.Add(creditNote);
                return EtaLifecycleResult.Ok();
            }
        }

        /// <summary>المتبقي القابل للإشعار الدائن من إجمالي الفاتورة الأصلية.</summary>
        public decimal RemainingCredit(EtaDocument original)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            lock (_gate)
            {
                return RemainingCreditLocked(original);
            }
        }

        /// <summary>مجموع الإشعارات الدائنة الفعّالة (غير المرفوضة) ضد الأصلية.</summary>
        public decimal ActiveCreditTotal(EtaDocument original)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            lock (_gate)
            {
                return ActiveCreditTotalLocked(original);
            }
        }

        /// <summary>الإشعارات الدائنة المسجلة ضد فاتورة أصلية، بترتيب التسجيل.</summary>
        public IReadOnlyList<EtaDocument> CreditNotesOf(EtaDocument original)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            lock (_gate)
            {
                List<EtaDocument>? list;
                return _creditNotesByOriginalId.TryGetValue(original.Id, out list)
                    ? list.ToArray()
                    : Array.Empty<EtaDocument>();
            }
        }

        private decimal RemainingCreditLocked(EtaDocument original)
        {
            var remaining = original.TotalAmount - ActiveCreditTotalLocked(original);
            return remaining < 0m ? 0m : remaining;
        }

        private decimal ActiveCreditTotalLocked(EtaDocument original)
        {
            List<EtaDocument>? list;
            if (!_creditNotesByOriginalId.TryGetValue(original.Id, out list))
                return 0m;

            var total = 0m;
            foreach (var creditNote in list)
            {
                // المرفوض يحرّر حجزه؛ ما عداه يحجز من السقف ولو مسودة،
                // حتى لا يُبنى إشعاران كلٌّ منهما ضمن السقف وحدهما فوقه معًا.
                if (creditNote.Status != EtaDocumentStatus.Rejected)
                    total += creditNote.TotalAmount;
            }
            return total;
        }
    }
}

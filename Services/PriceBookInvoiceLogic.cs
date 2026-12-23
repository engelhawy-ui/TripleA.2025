using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>بند فاتورة مرشح للمطابقة مع دفتر الأسعار (إسقاط خفيف).</summary>
    public sealed record InvoicePriceCandidate(
        int InvoiceId,
        string InvoiceNumber,
        DateTime InvoiceDate,
        string? SupplierName,
        string? GeneralItem,
        string? ItemDescription,
        string? Unit,
        decimal UnitPrice);

    /// <summary>اقتراح تحديث سعر دفتر من فاتورة مطابقة.</summary>
    public sealed record PriceBookUpdateSuggestion(
        string Key,
        string NameAr,
        string UnitAr,
        double CurrentBookPrice,
        bool CurrentIsSeed,
        decimal InvoicePrice,
        int InvoiceId,
        string InvoiceNumber,
        DateTime InvoiceDate,
        string? SupplierName)
    {
        /// <summary>مصدر السعر للحفظ في الدفتر عند قبول الاقتراح.</summary>
        public string SourceText =>
            $"فاتورة {InvoiceNumber} بتاريخ {InvoiceDate:yyyy/MM/dd}" +
            (string.IsNullOrWhiteSpace(SupplierName)
                ? "" : $" — {SupplierName.Trim()}");
    }

    /// <summary>
    /// ربط دفتر الأسعار بالفواتير (بند 21) في الاتجاهين:
    /// عند إدخال بند يُقترح سعر الدفتر المطابق، ومن آخر فاتورة
    /// مطابقة يُقترح تحديث الدفتر — وفي الحالتين اقتراح صريح
    /// بتأكيد نقرة واحدة، لا كتابة صامتة في أي اتجاه.
    ///
    /// المطابقة محافظة عمدًا: تطبيع عربي (تشكيل/تطويل/همزات/ة-ه/
    /// ي-ى) ثم تطابق تام أو احتواء كلمات كاملة لاسم بند الدفتر
    /// داخل البند العام/الوصف، وشرط وحدة متوافقة إن ذُكرت وحدة
    /// الفاتورة — سعر كجم الحديد لا يُقترح لبند بالطن أبدًا.
    /// عند تعدد المطابقات يفوز الأطول اسمًا (الأكثر تحديدًا)،
    /// وعند التعادل لا اقتراح بدل تخمين قد يفسد سعرًا.
    /// </summary>
    public static class PriceBookInvoiceLogic
    {
        private const double PriceEpsilon = 0.005;

        /// <summary>تطبيع نص عربي للمطابقة فقط — لا يُعرض ولا يُحفظ (تنفيذ موحد).</summary>
        public static string Normalize(string? text) =>
            ArabicTextNormalizer.Normalize(text,
                ArabicNormalizeOptions.Trim
                | ArabicNormalizeOptions.HamzaAlef
                | ArabicNormalizeOptions.WaslaAlef
                | ArabicNormalizeOptions.TehMarbouta
                | ArabicNormalizeOptions.AlefMaksura
                | ArabicNormalizeOptions.WawHamza
                | ArabicNormalizeOptions.YehHamza
                | ArabicNormalizeOptions.DropTatweel
                | ArabicNormalizeOptions.DropDiacriticsNarrow
                | ArabicNormalizeOptions.DropBidiMarks
                | ArabicNormalizeOptions.SuperscriptDigits
                | ArabicNormalizeOptions.LowerInvariant
                | ArabicNormalizeOptions.PunctuationToSpace
                | ArabicNormalizeOptions.CollapseWhitespace);

        private static string NormalizeUnit(string? unit)
        {
            string normalized = Normalize(unit);
            return normalized switch
            {
                "كيلو" or "كيلو جرام" or "كيلوجرام" or "كغ" or "kg" => "كجم",
                "متر مكعب" or "م 3" => "م3",
                "متر مربع" or "م 2" => "م2",
                "شكاره" or "شيكاره" => "شيكاره",
                "طوب" or "طوبه" => "طوبه",
                "لتر" or "ليتر" => "لتر",
                "كرتونه" or "كرتون" => "كرتونه",
                _ => normalized.Replace(" ", string.Empty)
            };
        }

        /// <summary>هل وحدة بند الفاتورة متوافقة مع وحدة بند الدفتر؟</summary>
        public static bool UnitsCompatible(string? invoiceUnit, string? bookUnit)
        {
            string invoice = NormalizeUnit(invoiceUnit);
            string book = NormalizeUnit(bookUnit);
            // وحدة فاتورة غير مذكورة: لا دليل تعارض، والاقتراح
            // يعرض وحدة الدفتر صراحة ليحكم المستخدم قبل التأكيد.
            return invoice.Length == 0 || book.Length == 0 || invoice == book;
        }

        private static bool ContainsWholePhrase(string haystack, string phrase)
        {
            if (haystack.Length == 0 || phrase.Length == 0)
                return false;
            return (" " + haystack + " ").Contains(
                " " + phrase + " ", StringComparison.Ordinal);
        }

        /// <summary>
        /// بند الدفتر المطابق لبند فاتورة، أو null عند غياب مطابقة
        /// واثقة أو تعادل أكثر من بند بنفس التحديد.
        /// </summary>
        public static PriceBookService.PriceBookItem? Match(
            IEnumerable<PriceBookService.PriceBookItem> bookItems,
            string? generalItem, string? itemDescription, string? unit)
        {
            string general = Normalize(generalItem);
            string description = Normalize(itemDescription);
            if (general.Length == 0 && description.Length == 0)
                return null;

            var matches = new List<(PriceBookService.PriceBookItem Item, int Score)>();
            foreach (var item in bookItems)
            {
                if (!UnitsCompatible(unit, item.UnitAr))
                    continue;
                string name = Normalize(item.NameAr);
                if (name.Length < 3)
                    continue;
                int score = 0;
                if (general == name || description == name)
                    score = 1000 + name.Length;
                else if (ContainsWholePhrase(general, name))
                    score = 500 + name.Length;
                else if (ContainsWholePhrase(description, name))
                    score = 250 + name.Length;
                else if (general.Length >= 3 && ContainsWholePhrase(name, general))
                    score = 100 + general.Length;
                if (score > 0)
                    matches.Add((item, score));
            }

            if (matches.Count == 0)
                return null;
            int best = matches.Max(m => m.Score);
            var winners = matches.Where(m => m.Score == best).ToList();
            return winners.Count == 1 ? winners[0].Item : null;
        }

        /// <summary>
        /// اقتراحات تحديث الدفتر من بنود فاتورة واحدة: لكل بند دفتر
        /// مطابق سعر فاتورة موجب مختلف عن سعر الدفتر الحالي.
        /// عند تكرار البند نفسه في الفاتورة يؤخذ آخر بند وارد.
        /// </summary>
        public static IReadOnlyList<PriceBookUpdateSuggestion> BuildUpdateSuggestions(
            IReadOnlyList<PriceBookService.PriceBookItem> bookItems,
            IEnumerable<InvoicePriceCandidate> invoiceItems)
        {
            var byKey = new Dictionary<string, PriceBookUpdateSuggestion>(StringComparer.Ordinal);
            foreach (var candidate in invoiceItems)
            {
                if (candidate.UnitPrice <= 0m)
                    continue;
                var match = Match(bookItems, candidate.GeneralItem,
                    candidate.ItemDescription, candidate.Unit);
                if (match == null)
                    continue;
                if (Math.Abs(match.LastPrice - (double)candidate.UnitPrice) <= PriceEpsilon
                    && !match.IsSeed)
                {
                    byKey.Remove(match.Key);
                    continue;
                }
                byKey[match.Key] = new PriceBookUpdateSuggestion(
                    match.Key, match.NameAr, match.UnitAr,
                    match.LastPrice, match.IsSeed, candidate.UnitPrice,
                    candidate.InvoiceId, candidate.InvoiceNumber,
                    candidate.InvoiceDate, candidate.SupplierName);
            }
            return byKey.Values
                .OrderBy(s => s.NameAr, StringComparer.CurrentCulture)
                .ToList();
        }

        /// <summary>
        /// آخر بند فاتورة مطابق لبند دفتر (الأحدث تاريخًا ثم الأعلى
        /// معرفًا): إسقاط خفيف مرتب في SQL يُقرأ متدفقًا ويتوقف
        /// عند أول مطابقة، فلا تُحمَّل كل بنود الفواتير ولا مرفقاتها.
        /// </summary>
        public static InvoicePriceCandidate? FindLastMatchingInvoiceItem(
            AppDbContext context, PriceBookService.PriceBookItem bookItem)
        {
            var query = context.PurchaseInvoiceItems
                .AsNoTracking()
                .Where(item => item.UnitPrice.HasValue && item.UnitPrice.Value > 0m
                               && item.PurchaseInvoice != null)
                .OrderByDescending(item => item.PurchaseInvoice!.InvoiceDate)
                .ThenByDescending(item => item.PurchaseInvoiceId)
                .ThenByDescending(item => item.ID)
                .Select(item => new InvoicePriceCandidate(
                    item.PurchaseInvoiceId,
                    item.PurchaseInvoice!.InvoiceNumber,
                    item.PurchaseInvoice.InvoiceDate,
                    item.PurchaseInvoice.SupplierOrContractor != null
                        ? item.PurchaseInvoice.SupplierOrContractor.Name
                        : null,
                    item.GeneralItem,
                    item.ItemDescription,
                    item.Unit,
                    item.UnitPrice!.Value));

            foreach (var candidate in query)
            {
                var match = Match(new[] { bookItem }, candidate.GeneralItem,
                    candidate.ItemDescription, candidate.Unit);
                if (match != null)
                    return candidate;
            }
            return null;
        }

        /// <summary>
        /// اقتراح تحديث بند دفتر واحد من آخر فاتورة مطابقة له،
        /// أو null إن لم توجد فاتورة مطابقة أو كان السعر نفسه مؤكدًا.
        /// </summary>
        public static PriceBookUpdateSuggestion? SuggestUpdateFromLastInvoice(
            AppDbContext context, PriceBookService.PriceBookItem bookItem)
        {
            var last = FindLastMatchingInvoiceItem(context, bookItem);
            if (last == null)
                return null;
            return BuildUpdateSuggestions(new[] { bookItem }, new[] { last })
                .FirstOrDefault();
        }
    }
}

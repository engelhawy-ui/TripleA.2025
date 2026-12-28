using System.Globalization;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.ShadowRehearsal
{
    /// <summary>
    /// تقرير عربي حتمي للتمرين: الحكم أولًا موسومًا
    /// REHEARSAL، ثم أرقام كل شهر وفروقه ومطابقات
    /// أطرافه، ثم بوابة الخروج سطرًا سطرًا، ثم حزمة
    /// القطع وقائمتها وما يبقى بوابة زمن/بيانات حقيقية.
    /// لا رقم في التقرير إلا من نتيجة التشغيل نفسها.
    /// </summary>
    public static class ShadowRehearsalReport
    {
        public static string BuildArabicReport(
            ShadowRehearsalResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            var sb = new StringBuilder();
            sb.AppendLine("محاكاة إقفالات ظلية متتالية — Shadow Rehearsal");
            sb.AppendLine(ShadowRehearsalResult.RehearsalLabelAr);
            sb.AppendLine(
                "البذرة " + result.Options.Seed
                + " | البداية " + result.Options.StartYear + "-"
                + result.Options.StartMonth.ToString("00",
                    CultureInfo.InvariantCulture)
                + " | شهور " + result.Options.Months
                + " | حجم " + result.Options.ScalePercent + "%");
            if (result.FaultInjectedAr is not null)
                sb.AppendLine(result.FaultInjectedAr);
            sb.AppendLine(result.Verdict switch
            {
                ShadowRehearsalVerdict.ReadyForRealParallelRun =>
                    "الحكم: التمرين ناجح — جاهز لبدء تشغيل متوازٍ "
                    + "حقيقي على بيانات حية (لا تفعيل رسمي).",
                ShadowRehearsalVerdict.NotReady =>
                    "الحكم: التمرين غير ناجح — لا تبدأ الشهور "
                    + "الحقيقية قبل إصلاح أسباب بوابة الخروج.",
                _ => "الحكم: خيارات غير صالحة — لا تمرين."
            });
            foreach (var error in result.OptionErrors)
                sb.AppendLine("- خطأ خيار: " + error);
            sb.AppendLine(
                "إجمالي المستندات الوهمية " + result.TotalDocuments
                + " | قيود مرحّلة ظليًا " + result.TotalEntriesPosted
                + " | حجم أعمال وهمي " + Money(result.TotalTurnover)
                + " | تغطية أنواع " + result.KindsExercised + "/"
                + result.KindsTotal);
            sb.AppendLine();

            foreach (var month in result.Months)
            {
                sb.AppendLine(
                    "شهر " + month.Label + ": مستندات "
                    + month.DocumentsGenerated + "، مرحّل "
                    + month.EntriesPosted + "، أخطاء تحويل "
                    + month.ConversionErrors + "، تعارض "
                    + month.IngestConflicts + "، مرفوض "
                    + month.IngestRejected + "، إقفال "
                    + (month.Close.IsClosed
                        ? "مقفل بصمة " + month.Close.Fingerprint
                        : "مرفوض"));
                foreach (var blocker in month.Close.Blockers)
                    sb.AppendLine("  - مانع إقفال: " + blocker);
                sb.AppendLine(
                    "  ميزان مدين " + Money(month.TrialBalanceDebitTotal)
                    + " | صافي " + Money(month.TrialBalanceNet)
                    + " | خزينة " + Money(month.TreasuryCash)
                    + " | بنك " + Money(month.TreasuryBank)
                    + " | محفظة " + Money(month.TreasuryWallet)
                    + " | وسيط " + Money(month.Close.SuspenseBalance));
                sb.AppendLine(
                    "  فروق الحسابات: " + month.Differences.Count
                    + " حسابًا، بها فرق " + month.DifferenceCount
                    + "، أكبر فرق مطلق "
                    + Money(month.MaxAbsDifference));
                foreach (var line in month.Differences
                             .Where(d => !d.IsMatch))
                    sb.AppendLine(
                        "  - فرق " + line.AccountCode + " ("
                        + line.AccountNameAr + "): ظلي "
                        + Money(line.ShadowBalance) + " | تشغيلي "
                        + Money(line.OperationalBalance) + " | فرق "
                        + Money(line.Difference));
                sb.AppendLine(
                    "  مطابقة أطراف الرقابيات: "
                    + month.PartyTieOuts.Count + " رقابيًا، أكبر فرق "
                    + Money(month.MaxAbsPartyTieOutDifference));
                foreach (var tie in month.PartyTieOuts)
                    sb.AppendLine(
                        "  - " + tie.AccountCode + " ("
                        + tie.AccountNameAr + "): أطراف تشغيلية "
                        + tie.LegacyPartyCount + " مجموعها "
                        + Money(tie.LegacyPartyTotal)
                        + " | رقابي ظلي "
                        + Money(tie.ShadowControlBalance)
                        + " | فرق " + Money(tie.Difference));
                sb.AppendLine();
            }

            sb.AppendLine("بوابة الخروج الكمية (معايير مكتوبة قبل التشغيل):");
            foreach (var check in result.GateChecks)
                sb.AppendLine(
                    (check.Passed ? "[ناجح] " : "[فاشل] ")
                    + check.LabelAr + " | الحد " + check.Threshold
                    + " | الفعلي " + check.Actual
                    + " | " + check.EvidenceAr);
            sb.AppendLine();

            if (result.CutoverPack is { } pack)
            {
                sb.AppendLine(
                    "حزمة قطع افتتاحي جاهزة للتوقيع — غير موقّعة "
                    + "(REHEARSAL): قطع " + pack.CutoverDate.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture)
                    + "، أرصدة " + pack.OpeningBalances.Count
                    + " سطرًا، مدين " + Money(pack.TotalDebit)
                    + "، دائن " + Money(pack.TotalCredit)
                    + "، وسيط " + Money(pack.SuspenseAfter)
                    + "، نتيجة فترة مرحّلة لأرباح مرحّلة "
                    + Money(pack.PeriodResultCarriedToRetained)
                    + "، بصمة " + pack.Fingerprint);
                sb.AppendLine("قائمة القطع:");
                foreach (var item in pack.Checklist)
                    sb.AppendLine(
                        "- " + item.LabelAr + " | المسؤول "
                        + item.OwnerAr + " | الحالة " + item.StatusAr
                        + " | الدليل " + item.EvidenceAr);
                sb.AppendLine(
                    "ما يبقى بوابة زمن/بيانات حقيقية وتوقيع "
                    + "(لا يختصره التمرين):");
                foreach (var blocker in pack.RealCutoverBlockers)
                    sb.AppendLine("- " + blocker);
                sb.AppendLine();
            }

            sb.AppendLine(
                "إعادة تشغيل بلا ازدواج: متخطى مطابق "
                + result.IdempotentRerunSkipped + "، مرحّل جديد "
                + result.IdempotentRerunPosted
                + " | ترحيل متأخر لشهر مقفل مرفوض: "
                + (result.LatePostingRejected ? "نعم" : "لا"));
            sb.AppendLine(ShadowRehearsalResult.RehearsalLabelAr);
            sb.AppendLine("بصمة التمرين: " + result.Fingerprint);
            return sb.ToString().TrimEnd();
        }

        private static string Money(decimal value) =>
            ShadowRehearsalRunner.Money(value);
    }
}

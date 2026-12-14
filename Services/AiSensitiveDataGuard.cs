using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// حارس البيانات الحساسة لمسار الذكاء الاصطناعي (Gemini): أعمدة كلمات
    /// المرور والرقم القومي لا تظهر في المخطط المرسل، ولا يقبلها SQL
    /// المولّد قراءةً أو كتابةً حتى لو طُلبت صراحة أو بأسماء مستعارة،
    /// وتُحذف من أي نتيجة تنفيذ قبل إرسالها للنموذج أو عرضها (يشمل
    /// SELECT * والنتائج المخزنة مؤقتاً من قبل هذا الحارس).
    /// </summary>
    internal static class AiSensitiveDataGuard
    {
        // جداول لا تصل للذكاء الاصطناعي أبداً (حسابات، أسرار القاعدة، إعدادات).
        internal static readonly string[] SensitiveTables =
        {
            "Users", "UserAccounts", "Logins", "Passwords",
            "Licenses", "Settings", "SystemLog", "_SyncMeta", "_MergeConflicts",
            // مرفقات الموظفين داخل القاعدة (بطاقة/عقد/صورة BLOB) لا تصل للذكاء الاصطناعي
            "EmployeeFiles",
            // بيانات الشركاء (v02.16.00): توزيعات أرباح وأرصدة جارٍ
            // ومسحوبات — داخلية للمدير فقط، لا مخططها ولا صفوفها
            // تصل للذكاء الاصطناعي. الصيغتان مفرد/جمع احتياطًا لاسم
            // الجدول الفعلي عند إنشاء النماذج.
            "Partners", "Partner",
            "PartnerSharePeriods", "PartnerSharePeriod",
            "PartnerProjectMemberships", "PartnerProjectMembership",
            "PartnerDistributions", "PartnerDistribution",
            "PartnerDistributionLines", "PartnerDistributionLine",
            "PartnerCurrentEntries", "PartnerCurrentEntry",
            "PartnerSharePeriods", "PartnerSharePeriod",
            "PartnerProjectMemberships", "PartnerProjectMembership",
        };

        private static readonly string[] SensitiveColumnExact =
        {
            "urbanpassword", "idcardnumber", "password", "passwordhash",
            "nationalid", "nationalnumber", "clientsecretkeyv1",
        };

        private static readonly string[] SensitiveColumnSubstrings =
        {
            "password", "passwd", "idcard", "nationalid",
        };

        // أسماء عربية قد تظهر كأسماء مستعارة في النتائج.
        private static readonly string[] SensitiveArabicNames =
        {
            "كلمة المرور", "كلمه المرور", "الرقم القومي", "رقم البطاقة",
            "رقم بطاقة", "كلمة سر", "كلمه سر",
        };

        internal static string NormalizeIdentifier(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var trimmed = name.Trim().Trim('"', '`', '[', ']', '\'');
            int dot = trimmed.LastIndexOf('.');
            if (dot >= 0) trimmed = trimmed.Substring(dot + 1).Trim('"', '`', '[', ']');
            return trimmed.ToLowerInvariant();
        }

        internal static bool IsSensitiveColumn(string? columnName)
        {
            if (string.IsNullOrWhiteSpace(columnName)) return false;
            var normalized = NormalizeIdentifier(columnName);
            if (SensitiveColumnExact.Contains(normalized)) return true;
            if (SensitiveColumnSubstrings.Any(s => normalized.Contains(s))) return true;
            return SensitiveArabicNames.Any(a => columnName.Contains(a));
        }

        internal static bool IsSensitiveTable(string? tableName) =>
            tableName != null
            && SensitiveTables.Contains(NormalizeIdentifier(tableName),
                StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// هل يشير SQL إلى عمود/جدول حساس أو إلى بنية القاعدة الداخلية؟
        /// تُزال النصوص الحرفية أولاً حتى لا يُرفض بحث عن اسم يحتوي كلمة
        /// حساسة داخل قيمة، بينما يبقى اسم العمود نفسه مكشوفاً بأي صيغة
        /// اقتباس أو اسم مستعار أو دالة حوله.
        /// </summary>
        internal static bool SqlReferencesSensitive(string? sql, out string reason)
        {
            reason = string.Empty;
            if (string.IsNullOrWhiteSpace(sql)) return false;

            var withoutLiterals = Regex.Replace(sql, @"'(?:[^']|'')*'", "''");

            if (Regex.IsMatch(withoutLiterals,
                    @"\b(sqlite_master|sqlite_schema|pragma_\w+)\b",
                    RegexOptions.IgnoreCase))
            {
                reason = "الوصول لبنية قاعدة البيانات الداخلية غير مسموح.";
                return true;
            }

            foreach (Match match in Regex.Matches(withoutLiterals,
                         @"[A-Za-z_][A-Za-z0-9_]*"))
            {
                var token = match.Value;
                if (IsSensitiveTable(token))
                {
                    reason = $"الوصول لجدول '{token}' غير مسموح.";
                    return true;
                }
                if (IsSensitiveColumn(token))
                {
                    reason = "الوصول لأعمدة كلمات المرور أو الرقم القومي غير مسموح.";
                    return true;
                }
            }

            foreach (var arabic in SensitiveArabicNames)
            {
                if (withoutLiterals.Contains(arabic))
                {
                    reason = "الوصول لأعمدة كلمات المرور أو الرقم القومي غير مسموح.";
                    return true;
                }
            }
            return false;
        }

        /// <summary>حذف الأعمدة الحساسة من نتيجة تنفيذ قبل أي إرسال أو عرض.</summary>
        internal static DataTable? SanitizeTable(DataTable? table)
        {
            if (table == null) return null;
            var toRemove = table.Columns.Cast<DataColumn>()
                .Where(c => IsSensitiveColumn(c.ColumnName))
                .ToList();
            foreach (var column in toRemove)
                table.Columns.Remove(column);
            return table;
        }

        /// <summary>تنقية نص نتيجة (عناوين مفصولة بـ |) من أعمدة حساسة إن وُجدت.</summary>
        internal static string SanitizeResultText(string? text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
            var lines = text.Split('\n');
            if (lines.Length == 0) return text;
            var headers = lines[0].Split('|').Select(h => h.Trim()).ToList();
            var keep = headers
                .Select((h, i) => (h, i))
                .Where(x => !IsSensitiveColumn(x.h))
                .Select(x => x.i)
                .ToList();
            if (keep.Count == headers.Count) return text;
            if (keep.Count == 0) return "(لا توجد نتائج قابلة للعرض)";

            var rebuilt = new List<string>();
            foreach (var line in lines)
            {
                var cells = line.Split('|');
                if (cells.Length != headers.Count)
                {
                    rebuilt.Add(line.TrimEnd('\r'));
                    continue;
                }
                rebuilt.Add(string.Join(" | ", keep.Select(i => cells[i].Trim())));
            }
            return string.Join("\n", rebuilt);
        }
    }
}

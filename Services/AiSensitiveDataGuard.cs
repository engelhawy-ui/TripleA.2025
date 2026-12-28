using System.Data;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// حارس البيانات الحساسة لمسار الذكاء الاصطناعي (Gemini): أعمدة كلمات
    /// المرور والرقم القومي لا تظهر في المخطط المرسل، ولا يقبلها SQL
    /// المولّد قراءةً أو كتابةً حتى لو طُلبت صراحة أو بأسماء مستعارة،
    /// وتُحذف من أي نتيجة تنفيذ قبل إرسالها للنموذج أو عرضها (يشمل
    /// SELECT * والنتائج المخزنة مؤقتاً من قبل هذا الحارس).
    ///
    /// ورواتب الموظفين وبياناتهم البنكية (BaseSalary/NetSalary/
    /// BankAccountNumber) محجوبة عن الذكاء الاصطناعي لغير المدير:
    /// صفحة الموظفين نفسها تحجبها عمّن لا يملك ManageEmployees
    /// (المحاسب يدخلها لمرفقاتهم فقط)، فلا يجوز أن يكشفها المساعد
    /// للمحاسب ويرسلها لخدمة خارجية. المدير (Admin/Manager) تبقى
    /// قراءته المشروعة كما هي. غياب الدور = محجوب (فشل مغلق).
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
            // سجلات التدقيق وميتا التطبيق: قيم قديمة/جديدة وبصمات
            // أجهزة ومفاتيح داخلية — لا مخططها ولا صفوفها للمساعد
            "AuditEntries", "AuditEntry",
            "SiteAuditLogs", "SiteAuditLog",
            "AppMetaEntries", "AppMetaEntry",
            // مرفقات وتواقيع (مسارات/BLOB) كـEmployeeFiles تمامًا
            "WorkflowAttachments", "WorkflowAttachment",
            "SiteAttachments", "SiteAttachment",
            "SnagReportSignatures", "SnagReportSignature",
        };

        // دوال/كلمات SQLite خطرة لا حاجة عمل لها في استعلام مساعد:
        // writefile/readfile كتابة وقراءة ملفات الجهاز من داخل
        // SELECT «للقراءة فقط»، وload_extension تحميل كود،
        // وzeroblob/randomblob وprintf/format تضخيم ذاكرة،
        // وRECURSIVE حلقة CTE لا نهائية. تُحظر في القراءة
        // والكتابة معًا لأن الحارس واحد لمساريهما.
        private static readonly string[] DangerousSqlTokens =
        {
            "writefile", "readfile", "load_extension",
            "fts3_tokenizer", "zeroblob", "randomblob",
            "printf", "format", "recursive",
            "dbstat", "sqlite_dbpage", "sqlite_dbdata",
        };


        // قائمة سماح سطح SQL الذكاء الاصطناعي (2026-12-26): بدل
        // قائمة حظر وحدها كان أي جدول جديد يدخل المخطط المرسل
        // للنموذج وقابلًا للاستعلام تلقائيًا حتى يُكتشف ويُحظر.
        // الآن لا مخطط ولا SQL إلا لجدول أعمال مسمّى هنا صراحة؛
        // جدول جديد في القاعدة يبقى خارج سطح المساعد حتى يُضاف
        // هنا بقرار واعٍ. المستبعد عمدًا: المستخدمون، الشركاء،
        // التدقيق والميتا، المرفقات والتواقيع، الإشعارات
        // المستبعَدة، وقوالب/إعدادات داخلية — وكل جدول قديم أو
        // داخلي لا اسم له هنا (إعدادات/مزامنة/ترحيلات).
        internal static readonly string[] AllowedAiTables =
        {
            "Authorities", "BoqLines", "BrickMaterials", "CashFlowPlanItems",
            "CertificateDeductions", "CertificateEvents", "CertificateLines", "CertificatePaymentAllocations",
            "ChangeOrderEvents", "ChangeOrderLines", "ChangeOrders", "Clients",
            "ContractPayments", "ContractorAgreements", "ContractorCertificateInvoices", "DocumentExpiries",
            "DocumentExpiryEvents", "Employees", "Engineers", "LandLicenseContracts",
            "LicenseActivities", "LicenseCities", "LicenseCostCalculationSnapshots", "LicenseCostItems",
            "LicenseDetails", "MaterialMovements", "MaterialReservationPayments", "MaterialReservations",
            "NewContracts", "Notifications", "OfficeExpenses", "OwnersAssociations",
            "OwnersChargeLines", "OwnersCharges", "OwnersExpenses", "OwnersFeePlans",
            "OwnersPayments", "OwnersUnits", "ProfessionalLicenseContracts", "ProfessionalSupervisionContracts",
            "ProgressCertificates", "PurchaseInvoiceItems", "PurchaseInvoices", "QuantityTakeoffs",
            "RetentionEvents", "SiteDailyLogs", "SiteNoteEvents", "SiteNotes",
            "SiteProjectExpenses", "SiteProjectStages", "SiteProjectTypes", "SiteProjects",
            "SiteStagePauses", "SiteWorkflowTemplateStages", "SiteWorkflowTemplates", "SnagReports",
            "SupervisionContracts", "SupervisionFeeAccruals", "SupervisionFeeCollections", "SupervisionFeeItems",
            "SupervisionFeeTermsHistory", "SupervisionItems", "SupplierPayments", "SupplierQuoteEvents",
            "SupplierQuoteLines", "SupplierQuoteRequests", "SupplierQuotes", "SuppliersOrContractors",
            "TodoItems", "Transactions", "TreasuryAccounts", "TreasuryTransactions",
            "WallDeductions", "Walls", "WorkflowHistory", "WorkflowMovements",
            "WorkflowStages", "WorkflowSteps", "WorkflowTemplateStages", "WorkflowTemplateSteps",
            "WorkflowTemplates", "WorkflowTypes", "Workflows",
        };

        private static readonly HashSet<string> AllowedAiTableSet =
            new(AllowedAiTables, StringComparer.OrdinalIgnoreCase);

        /// <summary>هل الجدول داخل قائمة سماح المساعد الذكي؟</summary>
        internal static bool IsAllowedAiTable(string? tableName) =>
            tableName != null
            && AllowedAiTableSet.Contains(NormalizeIdentifier(tableName));

        // دوال SQLite المسموحة للمساعد: تجميع وحساب ونص وتاريخ
        // ونوافذ فقط. أي دالة أخرى (ملفات/امتدادات/JSON/ترميز
        // BLOB/تضخيم) خارج القائمة فتُرفض ولو لم تُسمَّ في قائمة
        // الخطر أعلاه — القائمتان معًا: سماح صريح وحظر صريح.
        private static readonly HashSet<string> AllowedSqlFunctions =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "count", "sum", "avg", "min", "max", "total",
                "group_concat", "abs", "round", "coalesce",
                "ifnull", "nullif", "iif", "cast", "typeof",
                "length", "substr", "instr", "replace", "trim",
                "ltrim", "rtrim", "upper", "lower",
                "date", "time", "datetime", "julianday",
                "strftime", "unixepoch",
                "ceil", "ceiling", "floor", "pow", "power",
                "sqrt", "exp", "ln", "log", "log10", "mod",
                "sin", "cos", "tan", "asin", "acos", "atan",
                "atan2", "sinh", "cosh", "tanh", "degrees",
                "radians", "pi",
                "row_number", "rank", "dense_rank", "ntile",
                "lag", "lead", "first_value", "last_value",
                "nth_value",
            };

        // كلمات SQL قد يليها قوس وليست دوالًا.
        private static readonly HashSet<string> NonFunctionKeywords =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "in", "exists", "select", "values", "case",
                "when", "and", "or", "not", "between", "like",
                "glob", "is", "over", "filter", "as", "on",
                "using", "check", "primary", "unique",
            };

        private static readonly string[] SensitiveColumnExact =
        {
            "urbanpassword", "idcardnumber", "password", "passwordhash",
            "nationalid", "nationalnumber", "clientsecretkeyv1",
            // محتوى ثنائي (أدلة/مستندات موقعة) لا يحتاجه المساعد
            // ولا يخرج لخدمة خارجية ولو كان جدوله مسموحًا
            "evidencebytes", "documentpdfbytes", "pdfbytes", "filebytes",
            "content",
        };

        private static readonly string[] SensitiveColumnSubstrings =
        {
            "password", "passwd", "idcard", "nationalid",
            // مسارات ملفات الجهاز وأرقام مستندات رسمية وهوية
            // المزامنة الداخلية: لا قراءة ولا كتابة عبر المساعد
            "filepath", "documentnumber", "syncid",
        };

        // أسماء عربية قد تظهر كأسماء مستعارة في النتائج.
        private static readonly string[] SensitiveArabicNames =
        {
            "كلمة المرور", "كلمه المرور", "الرقم القومي", "رقم البطاقة",
            "رقم بطاقة", "كلمة سر", "كلمه سر",
        };

        // أعمدة رواتب وبنكية للموظفين: محجوبة لغير المدير وحده.
        private static readonly string[] PayrollColumnExact =
        {
            "basesalary", "netsalary", "salary",
            "bankaccountnumber", "bankaccount", "iban",
        };

        private static readonly string[] PayrollColumnSubstrings =
        {
            "salary", "bankaccount", "iban",
        };

        // أسماء عربية للرواتب/البنكية قد تظهر مستعارة في SQL أو النتائج.
        private static readonly string[] PayrollArabicNames =
        {
            "الراتب الأساسي", "الراتب الاساسي", "الراتب الصافي",
            "راتب الموظف", "رواتب الموظفين", "الحساب البنكي للموظف",
            "رقم الحساب البنكي", "الآيبان", "الايبان",
        };

        /// <summary>
        /// هل للدور قراءة رواتب الموظفين وبياناتهم البنكية عبر
        /// الذكاء الاصطناعي؟ المدير فقط (ManageEmployees)، بنفس
        /// حجب صفحة الموظفين؛ المحاسب والموظف والعارض وغياب
        /// الجلسة محجوبون.
        /// </summary>
        internal static bool CanSeeEmployeePayroll(UserRole? role) =>
            PermissionService.Can(role, AppPermission.ManageEmployees);

        /// <summary>عمود راتب/بنكي للموظفين بصرف النظر عن الدور.</summary>
        internal static bool IsPayrollColumn(string? columnName)
        {
            if (string.IsNullOrWhiteSpace(columnName)) return false;
            var normalized = NormalizeIdentifier(columnName);
            if (PayrollColumnExact.Contains(normalized)) return true;
            if (PayrollColumnSubstrings.Any(s => normalized.Contains(s)))
                return true;
            return PayrollArabicNames.Any(a => columnName.Contains(a));
        }

        /// <summary>
        /// حساسية العمود لهذا الدور: الحساس دائمًا (مرور/قومي)
        /// للجميع، والرواتب/البنكية لغير المدير فقط.
        /// </summary>
        internal static bool IsSensitiveColumnForRole(
            string? columnName, UserRole? role) =>
            IsSensitiveColumn(columnName)
            || (!CanSeeEmployeePayroll(role) && IsPayrollColumn(columnName));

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
            => SqlReferencesSensitiveForRole(sql, null, out reason);

        /// <summary>
        /// كفحص SQL الحساس، وبإضافة حجب أعمدة الرواتب/البنكية
        /// لغير المدير (طلب صريح أو مستعار أو داخل دالة أو تجميع).
        /// SELECT * من Employees يمر هنا لأن أعمدته لا تُسمى، لكن
        /// تنقية النتائج حسب الدور تحذف الرواتب/البنكية قبل أي
        /// إرسال للنموذج أو عرض، فلا تخرج القيم.
        /// </summary>
        internal static bool SqlReferencesSensitiveForRole(
            string? sql, UserRole? role, out string reason)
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
                if (DangerousSqlTokens.Contains(token,
                        StringComparer.OrdinalIgnoreCase)
                    || token.StartsWith("sqlite_",
                        StringComparison.OrdinalIgnoreCase))
                {
                    reason = "دالة أو بنية داخلية في قاعدة البيانات غير مسموحة من المساعد الذكي.";
                    return true;
                }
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
                if (!CanSeeEmployeePayroll(role) && IsPayrollColumn(token))
                {
                    reason = "رواتب الموظفين وبياناتهم البنكية للمدير فقط، " +
                             "ولا تُقرأ عبر المساعد الذكي بدورك الحالي.";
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

            if (!CanSeeEmployeePayroll(role))
            {
                foreach (var arabic in PayrollArabicNames)
                {
                    if (withoutLiterals.Contains(arabic))
                    {
                        reason = "رواتب الموظفين وبياناتهم البنكية للمدير فقط، " +
                                 "ولا تُقرأ عبر المساعد الذكي بدورك الحالي.";
                        return true;
                    }
                }
            }

            // قائمة السماح أخيرًا حتى تبقى رسائل الحظر الصريح
            // (حساس/خطر) هي الأسبق والأوضح.
            if (SqlOutsideAllowlist(withoutLiterals, out reason))
                return true;
            return false;
        }


        /// <summary>
        /// قائمة السماح على SQL نفسه: كل مرجع جدول (FROM/JOIN/
        /// INTO/UPDATE، بما فيه فواصل FROM والاقتباس وبادئة
        /// المخطط) يجب أن يكون جدول أعمال مسمّى في
        /// <see cref="AllowedAiTables"/> أو اسم CTE معرَّفًا في
        /// الاستعلام نفسه، وكل دالة مستدعاة من قائمة الدوال
        /// الآمنة. جدول/دالة خارج القائمتين = رفض، فلا يتسع
        /// السطح صامتًا مع جداول أو دوال جديدة.
        /// </summary>
        internal static bool SqlOutsideAllowlist(
            string sqlWithoutLiterals, out string reason)
        {
            reason = string.Empty;
            string sql = sqlWithoutLiterals;

            var cteNames = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(sql,
                         @"(?i)(?:\bWITH\b|,)\s*[""`\[]?([A-Za-z_][A-Za-z0-9_]*)[""`\]]?\s*(?:\([^)]*\)\s*)?AS\s*\("))
                cteNames.Add(m.Groups[1].Value);

            // مراجع الجداول ومواضعها (الموضع يميز اسم الجدول
            // المتبوع بقوس أعمدة INSERT عن استدعاء دالة).
            var tableRefEnds = new HashSet<int>();
            foreach (Match m in Regex.Matches(sql,
                         @"(?i)\b(FROM|JOIN|INTO|UPDATE)\s+(?:[""`\[]?([A-Za-z_][A-Za-z0-9_]*)[""`\]]?\s*\.\s*)?[""`\[]?([A-Za-z_][A-Za-z0-9_]*)"))
            {
                string schema = m.Groups[2].Value;
                string table = m.Groups[3].Value;
                tableRefEnds.Add(m.Index + m.Length);
                // مخطط ملحق/آخر غير main خارج سطح المساعد ولو
                // حمل اسم جدول مسموحًا
                if (schema.Length > 0
                    && !string.Equals(schema, "main",
                        StringComparison.OrdinalIgnoreCase))
                {
                    reason = $"مخطط قاعدة البيانات '{schema}' خارج قائمة المساعد الذكي المسموحة.";
                    return true;
                }
                if (!cteNames.Contains(table)
                    && !IsAllowedAiTable(table))
                {
                    reason = $"جدول '{table}' خارج قائمة جداول المساعد الذكي المسموحة.";
                    return true;
                }
            }

            // فواصل FROM: FROM أ, ب — مرجع ب لا يسبقه FROM/JOIN.
            // تُفحص فقط داخل مقطع FROM حتى كلمة إغلاق المقطع،
            // فلا تُحسب فواصل قائمة SELECT أو الدوال.
            foreach (Match from in Regex.Matches(sql, @"(?i)\bFROM\b"))
            {
                int start = from.Index + from.Length;
                string segment = sql.Substring(start);
                var end = Regex.Match(segment,
                    @"(?i)\b(WHERE|GROUP|ORDER|LIMIT|HAVING|UNION|INTERSECT|EXCEPT|WINDOW)\b");
                if (end.Success)
                    segment = segment.Substring(0, end.Index);
                // إزالة الاستعلامات الفرعية حتى لا تُحسب فواصلها
                segment = Regex.Replace(segment,
                    @"\((?:[^()]|\([^()]*\))*\)", "()");
                foreach (Match comma in Regex.Matches(segment,
                             @",\s*(?:[""`\[]?([A-Za-z_][A-Za-z0-9_]*)[""`\]]?\s*\.\s*)?[""`\[]?([A-Za-z_][A-Za-z0-9_]*)"))
                {
                    string schema = comma.Groups[1].Value;
                    string table = comma.Groups[2].Value;
                    if (NonFunctionKeywords.Contains(table))
                        continue;
                    if (schema.Length > 0
                        && !string.Equals(schema, "main",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        reason = $"مخطط قاعدة البيانات '{schema}' خارج قائمة المساعد الذكي المسموحة.";
                        return true;
                    }
                    if (!cteNames.Contains(table)
                        && !IsAllowedAiTable(table))
                    {
                        reason = $"جدول '{table}' خارج قائمة جداول المساعد الذكي المسموحة.";
                        return true;
                    }
                }
            }

            foreach (Match m in Regex.Matches(sql,
                         @"([A-Za-z_][A-Za-z0-9_]*)\s*\("))
            {
                string fn = m.Groups[1].Value;
                if (NonFunctionKeywords.Contains(fn)
                    || cteNames.Contains(fn)
                    || tableRefEnds.Contains(
                        m.Index + m.Groups[1].Length))
                    continue;
                if (!AllowedSqlFunctions.Contains(fn))
                {
                    reason = $"دالة '{fn}' خارج قائمة دوال المساعد الذكي المسموحة.";
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// هل قد يكشف SQL مخزن (كاش إجابات/أمثلة) رواتب لغير
        /// المدير؟ يشمل ذكر جدول الموظفين نفسه لأن إجابة مخزنة
        /// من SELECT * قد تحمل الرواتب نثرًا لا أعمدة قابلة
        /// للحذف. يُستخدم لرفض خدمة الكاش/الأمثلة لغير المدير.
        /// </summary>
        internal static bool SqlMayExposePayroll(string? sql, UserRole? role)
        {
            if (CanSeeEmployeePayroll(role) || string.IsNullOrWhiteSpace(sql))
                return false;
            if (SqlReferencesSensitiveForRole(sql, role, out _))
                return true;
            var withoutLiterals = Regex.Replace(sql, @"'(?:[^']|'')*'", "''");
            return Regex.IsMatch(withoutLiterals,
                @"\b(Employees|Employee)\b", RegexOptions.IgnoreCase);
        }

        // كلمات سؤال/إجابة قد تحمل رواتب نثرًا ولو لم يذكر SQL
        // جدول الموظفين (راتب من مصروفات المكتب مثلًا).
        private static readonly string[] PayrollTextKeywords =
        {
            "راتب", "رواتب", "مرتب", "مرتبات", "اجور", "ايبان",
            "حساب بنكي", "الحساب البنكي",
        };

        /// <summary>
        /// هل قد يحمل سؤال رواتب موظفين؟ يُستخدم لمنع خدمة/حفظ
        /// كاش الإجابات النثرية: إجابة مدير مخزنة عن «راتب فلان»
        /// لا تُخدم لغير المدير ولو كان SQLها من مصروفات المكتب
        /// لا من جدول الموظفين.
        /// </summary>
        internal static bool QuestionMayExposePayroll(string? question)
        {
            string normalized = ArabicTextNormalizer.NormalizeForSearch(question);
            return PayrollTextKeywords.Any(k => normalized.Contains(k));
        }

        /// <summary>
        /// هل قد تحمل إجابة نثرية مبلغ راتب؟ كلمة رواتب مع رقم
        /// في النص نفسه — عندها لا تُخزَّن في الكاش أصلًا لأي دور.
        /// </summary>
        internal static bool TextMayExposePayroll(string? text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string normalized = ArabicTextNormalizer.NormalizeForSearch(text);
            return normalized.Any(char.IsDigit)
                && PayrollTextKeywords.Any(k => normalized.Contains(k));
        }

        /// <summary>حذف الأعمدة الحساسة من نتيجة تنفيذ قبل أي إرسال أو عرض (بلا دور = محجوب الرواتب أيضًا).</summary>
        internal static DataTable? SanitizeTable(DataTable? table)
            => SanitizeTable(table, null);

        /// <summary>حذف الأعمدة الحساسة لهذا الدور من نتيجة تنفيذ قبل أي إرسال أو عرض.</summary>
        internal static DataTable? SanitizeTable(DataTable? table, UserRole? role)
        {
            if (table == null) return null;
            var toRemove = table.Columns.Cast<DataColumn>()
                .Where(c => IsSensitiveColumnForRole(c.ColumnName, role))
                .ToList();
            foreach (var column in toRemove)
                table.Columns.Remove(column);
            return table;
        }

        /// <summary>تنقية نص نتيجة (عناوين مفصولة بـ |) من أعمدة حساسة إن وُجدت (بلا دور = محجوب الرواتب أيضًا).</summary>
        internal static string SanitizeResultText(string? text)
            => SanitizeResultText(text, null);

        /// <summary>تنقية نص نتيجة من الأعمدة الحساسة لهذا الدور إن وُجدت.</summary>
        internal static string SanitizeResultText(string? text, UserRole? role)
        {
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
            var lines = text.Split('\n');
            if (lines.Length == 0) return text;
            var headers = lines[0].Split('|').Select(h => h.Trim()).ToList();
            var keep = headers
                .Select((h, i) => (h, i))
                .Where(x => !IsSensitiveColumnForRole(x.h, role))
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

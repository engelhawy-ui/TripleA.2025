// ArabicInput.cs
// تعميم الإدخال العربي على كل خانات البرنامج مركزيًا بدل
// معالجة كل شاشة على حدة: يُربط من App.xaml.cs بحدث Loaded
// لكل TextBox، فيُصنَّف الحقل من اسمه (أو Tag صريح:
// amount/phone/email/search/text يتغلب على الاسم) ثم:
// - مبلغ: أرقام عربية/فارسية/غربية بأي فاصل تُطبَّع عند
//   مغادرة الخانة وعند اللصق، ومعاينة فورية (مجمّعة +
//   عربية + رتبة مقدار) في التلميح ونص المساعدة لقارئ
//   الشاشة — بنفس MoneyTextParser الذي يحفظ، فما تراه
//   هو ما يُحفظ.
// - رقمي (مساحة/طول/عدد/مدة…): تطبيع الأرقام العربية
//   فقط، بلا معاينة مبلغ — «سيُسجَّل» لا معنى لها لطول.
// - هاتف/بريد: اتجاه يسار-ليمين وتطبيع أرقام الهاتف.
// التصنيف الإنجليزي بكلمات الاسم (CamelCase) لا بحروف
// فرعية: Governorate ليست Rate وAccount ليست Count
// وFeeBasis/WithdrawalNotes نص لا مبلغ، وMinAmountFilter
// مبلغ لا بحث. Tag صريح: amount/numeric/phone/email/
// search/text يتغلب على الاسم دائمًا.
// - بحث: نطاق إدخال بحث للوحة اللمس، بلا مساس بالنص
//   (تطبيع المطابقة العربية في طبقة البحث نفسها).
// خانات القراءة فقط لا تُمس. التطبيع لا يحدث أثناء الكتابة
// حتى لا يقفز المؤشر ولا تُكسر كتابة جارية.
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Services.Entry;

namespace SimpleAccountingAppNew.Services
{
    public enum ArabicInputKind
    {
        Text, Amount, Numeric, Phone, Email, Search
    }

    /// <summary>تصنيف وتطبيع نقيان قابلان للاختبار بلا WPF.</summary>
    public static class ArabicInputLogic
    {
        // كلمات مبلغ في اسم الخانة. غائب عمدًا: payment/tax/
        // value/share/basic — PaymentMethod وTaxId وCrmValue
        // ليست مبالغ، وتعميمها يدهس خانات نصية بمعاينة مبلغ.
        private static readonly string[] AmountWords =
        {
            "amount", "price", "cost", "costs", "fee", "fees",
            "balance", "quantity", "qty", "rate", "percent",
            "percentage", "discount", "deposit", "withdraw",
            "withdrawal", "salary", "total", "paid", "debit",
            "credit", "advance", "installment", "wage", "budget",
            "capital", "deduction", "deductions", "contingency",
            "exemption", "insurable", "commission", "allowance",
            "bonus", "penalty", "rent", "due", "remaining"
        };

        // مبلغ صريح يتغلب على كلمة نصية مرافقة (AmountNotes
        // مبلغ)، بينما fee/withdrawal وحدهما مع notes/basis
        // نص (FeeBasisDescription وWithdrawalNotes).
        private static readonly string[] StrongAmountWords =
        {
            "amount", "price", "total", "balance", "salary"
        };

        private static readonly string[] TextWords =
        {
            "notes", "note", "basis", "description", "method",
            "reference", "schedule", "title", "reason", "details",
            "lines", "name"
        };

        private static readonly string[] NumericWords =
        {
            "area", "length", "width", "height", "count",
            "copies", "duration", "floors", "floor", "rooms",
            "room", "months", "month", "days", "minutes",
            "coefficient", "factor", "weight", "thickness",
            "diameter", "volume", "waste", "parts", "coats",
            "openings", "carton", "kg", "cm", "mm", "rebar"
        };

        public static ArabicInputKind Classify(string? name, string? tag)
        {
            switch (tag?.Trim().ToLowerInvariant())
            {
                case "amount": return ArabicInputKind.Amount;
                case "numeric": return ArabicInputKind.Numeric;
                case "phone": return ArabicInputKind.Phone;
                case "email": return ArabicInputKind.Email;
                case "search": return ArabicInputKind.Search;
                case "text": return ArabicInputKind.Text;
            }
            string n = name ?? string.Empty;
            var words = NameWords(n);
            bool Has(params string[] needles) =>
                words.Any(w => needles.Contains(w));

            // بحث صريح قبل كل شيء إلا فلتر مبلغ (MinAmountFilter)
            if (Has("search") || n.Contains("بحث"))
                return ArabicInputKind.Search;
            if (Has("phone", "mobile")
                || n.Contains("WhatsApp",
                    StringComparison.OrdinalIgnoreCase)
                || ContainsAny(n, "هاتف", "جوال", "موبايل"))
                return ArabicInputKind.Phone;
            if (Has("email", "username") || n.Contains("بريد"))
                return ArabicInputKind.Email;
            bool amount = Has(AmountWords)
                || n.Contains("DownPayment",
                    StringComparison.OrdinalIgnoreCase)
                || ContainsAny(n,
                    "مبلغ", "سعر", "تكلفة", "أتعاب", "رصيد",
                    "كمية", "نسبة", "خصم", "راتب", "إجمالي",
                    "مدفوع", "قسط", "إيجار", "أجر", "ميزانية",
                    "قيمة", "استقطاع", "دفعة", "عربون", "مستحق",
                    "متبقي", "صافي", "مجموع");
            if (amount && !(Has(TextWords)
                    && !Has(StrongAmountWords)))
                return ArabicInputKind.Amount;
            if (Has("filter") || n.Contains("فلتر"))
                return ArabicInputKind.Search;
            if (Has(NumericWords)
                || ContainsAny(n,
                    "مساحة", "طول", "عرض", "ارتفاع", "عدد", "مدة"))
                return ArabicInputKind.Numeric;
            return ArabicInputKind.Text;
        }

        /// <summary>
        /// كلمات اسم CamelCase صغيرة: AmountTextBox ←
        /// amount/text/box، وtxtCalcWallHeightCm ←
        /// txt/calc/wall/height/cm. الأرقام فواصل.
        /// </summary>
        internal static string[] NameWords(string name)
        {
            var words = new System.Collections.Generic.List<string>();
            var current = new System.Text.StringBuilder();
            void Flush()
            {
                if (current.Length > 0)
                {
                    words.Add(current.ToString()
                        .ToLowerInvariant());
                    current.Clear();
                }
            }
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                if (!char.IsLetter(ch))
                {
                    Flush();
                    continue;
                }
                bool boundary = current.Length > 0
                    && char.IsUpper(ch)
                    && (char.IsLower(name[i - 1])
                        || (i + 1 < name.Length
                            && char.IsLower(name[i + 1])
                            && char.IsUpper(name[i - 1])));
                if (boundary)
                    Flush();
                current.Append(ch);
            }
            Flush();
            return words.ToArray();
        }

        public static string Normalize(ArabicInputKind kind, string? text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            return kind switch
            {
                ArabicInputKind.Amount or ArabicInputKind.Numeric =>
                    AmountEntryPreview.NormalizeTypedDigits(text.Trim()),
                ArabicInputKind.Phone => NormalizePhone(text),
                ArabicInputKind.Email => text.Trim(),
                _ => text
            };
        }

        /// <summary>هاتف: أرقام غربية، بلا مسافات/شرطات، و+ البادئة تبقى.</summary>
        public static string NormalizePhone(string text)
        {
            string digits = AmountEntryPreview.NormalizeTypedDigits(text);
            var builder = new System.Text.StringBuilder(digits.Length);
            foreach (char ch in digits.Trim())
            {
                if (char.IsDigit(ch))
                    builder.Append(ch);
                else if (ch == '+' && builder.Length == 0)
                    builder.Append(ch);
            }
            return builder.ToString();
        }

        /// <summary>نص معاينة المبلغ للتلميح/قارئ الشاشة، أو null.</summary>
        public static string? AmountPreviewText(string? text)
        {
            var preview = AmountEntryPreview.Preview(text);
            return preview.State switch
            {
                AmountPreviewState.Ready =>
                    $"سيُسجَّل: {preview.GroupedText} ({preview.ArabicDigitsText})"
                    + (preview.MagnitudeHint != null
                        ? $" — {preview.MagnitudeHint}" : string.Empty),
                AmountPreviewState.Unreadable => preview.MagnitudeHint,
                _ => null
            };
        }

        /// <summary>
        /// حارس ضغطة خانة مبلغ: أرقام بأي نظام (عربية/فارسية/
        /// غربية — char.IsDigit يشملها) وفاصل عشري واحد بأي
        /// صورة (. أو ٫ أو فاصلة) — التطبيع عند مغادرة الخانة
        /// يوحّدها، فلا تُرفض كتابة عربية صحيحة عند الضغطة.
        /// </summary>
        public static bool IsAmountKeystroke(
            string? typed, string? currentText)
        {
            if (string.IsNullOrEmpty(typed))
                return false;
            bool hasSeparator = (currentText ?? string.Empty)
                .Any(c => c is '.' or '٫' or ',');
            foreach (char c in typed)
            {
                if (char.IsDigit(c))
                    continue;
                if (c is '.' or '٫' or ',')
                {
                    if (hasSeparator)
                        return false;
                    hasSeparator = true;
                    continue;
                }
                return false;
            }
            return true;
        }

        private static bool ContainsAny(string text, params string[] needles)
        {
            foreach (string needle in needles)
                if (text.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }

    /// <summary>ربط الإدخال العربي وإمكانية الوصول بعنصر واحد.</summary>
    public static class ArabicInput
    {
        private sealed class State
        {
            public string? OurToolTip;
            public string? OurHelpText;
        }

        private static readonly ConditionalWeakTable<TextBox, State> Attached = new();

        /// <summary>يُستدعى مركزيًا عند تحميل كل TextBox (App.xaml.cs).</summary>
        public static void Attach(TextBox box)
        {
            AttachAccessibility(box);
            if (box.IsReadOnly || Attached.TryGetValue(box, out _))
                return;
            var kind = ArabicInputLogic.Classify(
                box.Name, box.Tag as string);
            if (kind == ArabicInputKind.Text)
                return;
            var state = new State();
            Attached.Add(box, state);

            box.InputScope = new InputScope
            {
                Names = { new InputScopeName(kind switch
                {
                    ArabicInputKind.Amount or ArabicInputKind.Numeric
                        => InputScopeNameValue.Number,
                    ArabicInputKind.Phone => InputScopeNameValue.TelephoneNumber,
                    ArabicInputKind.Email => InputScopeNameValue.EmailSmtpAddress,
                    _ => InputScopeNameValue.Default
                }) }
            };

            if (kind is ArabicInputKind.Phone or ArabicInputKind.Email)
            {
                box.FlowDirection = FlowDirection.LeftToRight;
                box.HorizontalContentAlignment = HorizontalAlignment.Left;
            }

            box.LostFocus += (_, _) =>
            {
                string normalized =
                    ArabicInputLogic.Normalize(kind, box.Text);
                if (normalized != box.Text)
                    box.Text = normalized;
            };
            DataObject.AddPastingHandler(box, (_, e) =>
            {
                if (e.DataObject.GetData(DataFormats.Text) is string pasted)
                {
                    string normalized =
                        ArabicInputLogic.Normalize(kind, pasted);
                    if (normalized != pasted)
                    {
                        e.DataObject = new DataObject(
                            DataFormats.Text, normalized);
                    }
                }
            });

            if (kind == ArabicInputKind.Amount)
            {
                void UpdatePreview()
                {
                    string? preview =
                        ArabicInputLogic.AmountPreviewText(box.Text);
                    // لا ندهس تلميحًا خاصًا كتبه المطوّر للخانة،
                    // نصًا كان أو عنصرًا (ToolTip غير نصي كان
                    // يُستبدل لأن as string يعيد null = OurToolTip)
                    if (box.ToolTip == null
                        || (box.ToolTip is string tip
                            && tip == state.OurToolTip))
                    {
                        box.ToolTip = preview;
                        state.OurToolTip = preview;
                    }
                    string? help =
                        AutomationProperties.GetHelpText(box);
                    if (string.IsNullOrEmpty(help)
                        || help == state.OurHelpText)
                    {
                        // HelpText يرفض null بمدقق IsNotNull
                        // (ArgumentException عند مسح خانة مبلغ
                        // بإلغاء نموذج مثلًا): الفراغ نص فارغ
                        string helpText = preview ?? string.Empty;
                        AutomationProperties.SetHelpText(
                            box, helpText);
                        state.OurHelpText = helpText;
                    }
                }
                box.TextChanged += (_, _) => UpdatePreview();
                // قيمة محمّلة عند الفتح لها معاينة فورًا،
                // لا بعد أول تعديل فقط
                UpdatePreview();
            }
        }

        /// <summary>
        /// اسم لقارئ الشاشة لكل عنصر تفاعلي بلا اسم: من نص
        /// الزر، أو التلميح، أو عنوان الحقل السابق له في
        /// نفس الحاوية — بدل اسم برمجي إنجليزي أو لا شيء.
        /// </summary>
        public static void AttachAccessibility(FrameworkElement element)
        {
            if (!string.IsNullOrEmpty(
                    AutomationProperties.GetName(element)))
                return;
            string? name = element switch
            {
                Button button => CleanLabel(button.Content as string)
                    ?? CleanLabel(button.ToolTip as string),
                // محتوى خانة الاختيار/الراديو هو اسمها الطبيعي
                System.Windows.Controls.Primitives.ToggleButton toggle
                    => CleanLabel(toggle.Content as string)
                        ?? CleanLabel(toggle.ToolTip as string)
                        ?? FindPrecedingLabel(element),
                MenuItem menu => CleanLabel(menu.Header as string)
                    ?? CleanLabel(menu.ToolTip as string),
                TabItem tab => CleanLabel(tab.Header as string)
                    ?? CleanLabel(tab.ToolTip as string),
                _ => CleanLabel((element as Control)?.ToolTip as string)
                    ?? FindPrecedingLabel(element)
            };
            if (!string.IsNullOrEmpty(name))
                AutomationProperties.SetName(element, name);
            if (element is Control control
                && control.ToolTip is string tip
                && string.IsNullOrEmpty(
                    AutomationProperties.GetHelpText(element)))
                AutomationProperties.SetHelpText(element, tip);
        }

        /// <summary>تنظيف عنوان: بلا رموز تعبيرية ولا نقطتين أخيرتين.</summary>
        internal static string? CleanLabel(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var builder = new System.Text.StringBuilder(text.Length);
            foreach (char ch in text)
            {
                // حروف وأرقام ومسافات وعلامات ترقيم عادية فقط
                if (char.IsLetterOrDigit(ch) || ch == ' '
                    || ch is '،' or '.' or '/' or '-' or '(' or ')'
                        or '+' or '%' or ':')
                    builder.Append(ch);
            }
            string cleaned = builder.ToString().Trim()
                .TrimEnd(':', '：', ' ').Trim();
            return cleaned.Length > 0 ? cleaned : null;
        }

        private static string? FindPrecedingLabel(FrameworkElement element)
        {
            if (element.Parent is not Panel panel)
                return null;
            string? label = null;
            foreach (UIElement child in panel.Children)
            {
                if (child == element)
                    break;
                string? text = child switch
                {
                    TextBlock block => block.Text,
                    Label lbl => lbl.Content as string,
                    _ => null
                };
                if (!string.IsNullOrWhiteSpace(text))
                    label = text;
            }
            return CleanLabel(label);
        }
    }
}

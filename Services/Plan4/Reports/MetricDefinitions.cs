using SimpleAccountingAppNew.Services.Plan4.Foundations;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Plan4.Reports
{
    /// <summary>
    /// خطة 4 — مهمة 37: محرك تقارير واحد بتعريفات مقاييس.
    /// المقياس يُعرَّف مرة واحدة (مفتاح/عنوان/صيغة/مصدر/وحدة)
    /// ثم تقرأه كل الأسطح (بطاقات الرئيسية، لوحة اليوم،
    /// التصدير) من لقطة واحدة، فلا يختلف الرقم ولا تعريفه بين
    /// شاشة وأخرى. المحرك لا يحسب أرقامًا بنفسه ولا يمس قاعدة
    /// البيانات: المزوّدون يقرأون من الخدمات القائمة الموثوقة
    /// (MorningBoardService وغيرها) والمحرك يوحّد النتيجة
    /// ويعزل فشل كل مقياس عن باقي المقاييس.
    /// </summary>
    public enum MetricKind
    {
        Money = 0,
        Count = 1,
        Percent = 2,
        Number = 3
    }

    /// <summary>حالة قيمة مقياس: جاهزة، بلا بيانات، مقفولة، أو خطأ صريح.</summary>
    public enum MetricState
    {
        Ready = 0,
        NoData = 1,
        Locked = 2,
        Error = 3
    }

    /// <summary>
    /// تعريف مقياس واحد قابل للمراجعة: الصيغة والمصدر نصان
    /// إلزاميان حتى لا يوجد رقم بلا تعريف معلن، ورقم إصدار
    /// التعريف يتغير عند تغير الصيغة لا عند تغير القيمة.
    /// </summary>
    public sealed record MetricDefinition
    {
        public MetricDefinition(string key, string title, MetricKind kind,
            string unit, string formula, string source,
            string? routeKey = null, int order = 0, int version = 1,
            bool? higherIsBetter = null)
        {
            Key = ModuleKeyRules.Normalize(key, nameof(key));
            Title = Require(title, nameof(title));
            Kind = kind;
            Unit = Require(unit, nameof(unit));
            Formula = Require(formula, nameof(formula));
            Source = Require(source, nameof(source));
            RouteKey = string.IsNullOrWhiteSpace(routeKey)
                ? null : routeKey.Trim();
            Order = order;
            if (version < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(version), version,
                    "إصدار تعريف المقياس يبدأ من 1.");
            Version = version;
            HigherIsBetter = higherIsBetter;
        }

        public string Key { get; }
        public string Title { get; }
        public MetricKind Kind { get; }
        public string Unit { get; }

        /// <summary>الصيغة بلغة مقروءة كما تُعرض في التقرير.</summary>
        public string Formula { get; }

        /// <summary>مصدر الحساب القائم (خدمة/جدول) — لا حساب موازٍ.</summary>
        public string Source { get; }

        /// <summary>وجهة النقر في Shell إن وجدت.</summary>
        public string? RouteKey { get; }
        public int Order { get; }
        public int Version { get; }
        public bool? HigherIsBetter { get; }

        private static string Require(string? value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(
                    "قيمة مطلوبة في تعريف المقياس.", paramName);
            return value.Trim();
        }
    }

    /// <summary>قيمة مقياس في لقطة واحدة، بحالتها الصريحة.</summary>
    public sealed record MetricValue
    {
        private MetricValue(string key, decimal? value, MetricState state,
            string supportText, string? errorText)
        {
            Key = ModuleKeyRules.Normalize(key, nameof(key));
            Value = value;
            State = state;
            SupportText = supportText ?? string.Empty;
            ErrorText = errorText;
        }

        public string Key { get; }
        public decimal? Value { get; }
        public MetricState State { get; }
        public string SupportText { get; }
        public string? ErrorText { get; }

        public static MetricValue Ready(string key, decimal value,
            string supportText = "") =>
            new(key, value, MetricState.Ready, supportText, null);

        /// <summary>لا أساس للحساب (مثل نسبة على مقام صفر) — لا صفر مخترع.</summary>
        public static MetricValue NoData(string key, string reason) =>
            new(key, null, MetricState.NoData, reason, null);

        public static MetricValue Locked(string key, string reason) =>
            new(key, null, MetricState.Locked, reason, null);

        public static MetricValue Error(string key, string errorText) =>
            new(key, null, MetricState.Error, string.Empty,
                string.IsNullOrWhiteSpace(errorText)
                    ? "تعذر حساب المقياس." : errorText.Trim());
    }

    /// <summary>سياق تقييم واحد: الأسس المفككة (مهمة 40) ولحظة القياس.</summary>
    public sealed record MetricContext
    {
        public MetricContext(FoundationContext foundation, DateTime asOf)
        {
            Foundation = foundation
                ?? throw new ArgumentNullException(nameof(foundation));
            AsOf = asOf;
        }

        public FoundationContext Foundation { get; }
        public DateTime AsOf { get; }
    }

    /// <summary>
    /// مزوّد قيم لمجموعة مفاتيح معلنة. التنفيذ يقرأ من خدمة
    /// قائمة؛ لا يكتب ولا يغيّر حالة.
    /// </summary>
    public interface IMetricProvider
    {
        IReadOnlyCollection<string> Keys { get; }
        MetricValue Compute(string key, MetricContext context);
    }

    /// <summary>سجل تعريفات المقاييس: مفتاح واحد = تعريف واحد.</summary>
    public sealed class MetricRegistry
    {
        private readonly Dictionary<string, MetricDefinition> _byKey =
            new(StringComparer.Ordinal);

        public MetricRegistry Register(MetricDefinition definition)
        {
            if (definition is null)
                throw new ArgumentNullException(nameof(definition));
            if (_byKey.TryGetValue(definition.Key, out var existing))
                throw new InvalidOperationException(
                    $"المقياس «{definition.Key}» معرّف مرتين: " +
                    $"«{existing.Title}» و«{definition.Title}». " +
                    "غيّر المفتاح أو وحّد التعريف.");
            _byKey.Add(definition.Key, definition);
            return this;
        }

        public MetricRegistry RegisterRange(
            IEnumerable<MetricDefinition> definitions)
        {
            if (definitions is null)
                throw new ArgumentNullException(nameof(definitions));
            foreach (var definition in definitions) Register(definition);
            return this;
        }

        public bool TryGet(string key, out MetricDefinition definition)
        {
            var normalized = ModuleKeyRules.Normalize(key, nameof(key));
            if (_byKey.TryGetValue(normalized, out var found))
            {
                definition = found;
                return true;
            }
            definition = null!;
            return false;
        }

        public MetricDefinition Get(string key)
        {
            if (TryGet(key, out var definition)) return definition;
            throw new KeyNotFoundException(
                $"لا تعريف للمقياس «{key}». المعرفة: " +
                string.Join("، ", _byKey.Keys.OrderBy(k => k)) + ".");
        }

        /// <summary>كل التعريفات بترتيب العرض ثم المفتاح (ثابت).</summary>
        public IReadOnlyList<MetricDefinition> All => _byKey.Values
            .OrderBy(d => d.Order).ThenBy(d => d.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>لقطة قيم مقاييس لحظة واحدة لشركة واحدة.</summary>
    public sealed class MetricSnapshot
    {
        private readonly Dictionary<string, MetricValue> _byKey;

        internal MetricSnapshot(DateTime asOf, string companyId,
            IReadOnlyList<MetricValue> values)
        {
            AsOf = asOf;
            CompanyId = companyId;
            Values = values;
            _byKey = values.ToDictionary(v => v.Key, StringComparer.Ordinal);
        }

        public DateTime AsOf { get; }
        public string CompanyId { get; }
        public IReadOnlyList<MetricValue> Values { get; }

        public MetricValue Get(string key)
        {
            var normalized = ModuleKeyRules.Normalize(key, nameof(key));
            if (_byKey.TryGetValue(normalized, out var value)) return value;
            throw new KeyNotFoundException(
                $"المقياس «{normalized}» ليس في هذه اللقطة.");
        }

        public bool TryGet(string key, out MetricValue value)
        {
            var normalized = ModuleKeyRules.Normalize(key, nameof(key));
            if (_byKey.TryGetValue(normalized, out var found))
            {
                value = found;
                return true;
            }
            value = null!;
            return false;
        }
    }

    /// <summary>
    /// محرك التقييم الموحد: يطلب كل مقياس من مزوّده، ويعزل
    /// الفشل (استثناء مزوّد أو مفتاح راجع غلط = قيمة Error
    /// صريحة لذلك المقياس وحده)، وغياب المزوّد = NoData
    /// معلنة لا صفر صامت. طلب مفتاح بلا تعريف خطأ برمجي يرمي.
    /// </summary>
    public static class MetricEngine
    {
        public static MetricSnapshot Evaluate(MetricRegistry registry,
            IEnumerable<IMetricProvider> providers, MetricContext context,
            IEnumerable<string>? onlyKeys = null)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));
            if (providers is null)
                throw new ArgumentNullException(nameof(providers));
            if (context is null)
                throw new ArgumentNullException(nameof(context));

            var providerByKey = new Dictionary<string, IMetricProvider>(
                StringComparer.Ordinal);
            foreach (var provider in providers)
            {
                if (provider is null)
                    throw new ArgumentException(
                        "مزوّد مقاييس فارغ في القائمة.", nameof(providers));
                foreach (var rawKey in provider.Keys)
                {
                    var key = ModuleKeyRules.Normalize(rawKey, "providerKey");
                    if (providerByKey.ContainsKey(key))
                        throw new InvalidOperationException(
                            $"المقياس «{key}» له مزوّدان؛ مصدر واحد فقط " +
                            "حتى لا يختلف الرقم بين سطحين.");
                    providerByKey.Add(key, provider);
                }
            }

            var definitions = onlyKeys is null
                ? registry.All
                : onlyKeys.Select(k => registry.Get(k))
                    .GroupBy(d => d.Key, StringComparer.Ordinal)
                    .Select(g => g.First())
                    .ToList();

            var values = new List<MetricValue>(definitions.Count);
            foreach (var definition in definitions)
            {
                if (!providerByKey.TryGetValue(definition.Key, out var provider))
                {
                    values.Add(MetricValue.NoData(definition.Key,
                        "لا مزوّد مسجل لهذا المقياس بعد."));
                    continue;
                }
                try
                {
                    var value = provider.Compute(definition.Key, context);
                    if (value is null)
                        values.Add(MetricValue.Error(definition.Key,
                            "المزوّد أرجع قيمة فارغة."));
                    else if (value.Key != definition.Key)
                        values.Add(MetricValue.Error(definition.Key,
                            $"المزوّد أرجع مفتاح «{value.Key}» بدل " +
                            $"«{definition.Key}»."));
                    else
                        values.Add(value);
                }
                catch (Exception ex)
                {
                    values.Add(MetricValue.Error(definition.Key,
                        "تعذر حساب المقياس: " + ex.Message));
                }
            }

            return new MetricSnapshot(context.AsOf,
                context.Foundation.Company.Id, values);
        }
    }
}

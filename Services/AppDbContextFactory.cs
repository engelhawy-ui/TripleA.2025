using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// مصنع سياق موحد (معمارية كاتب 4): تنفيذ
    /// IDbContextFactory&lt;AppDbContext&gt; القياسي من EF Core
    /// بدل إنشاء السياق المباشر المبعثر في الشاشات/الخدمات، حتى
    /// يصبح إنشاء السياق قابلًا للحقن والاستبدال (اختبارات،
    /// بوابة ويب لاحقًا، قاعدة شركة أخرى) من نقطة واحدة.
    /// لا حزمة DI جديدة: الواجهة من Microsoft.EntityFrameworkCore
    /// المرجعة أصلًا، ولا حاوية في البرنامج اليوم.
    ///
    /// التبني تدريجي بلا كسر: Default يفوض
    /// DbContextManager.CreateContext القائم (فيجري تحويل عقود
    /// النظام القديم مرة واحدة كما صُمم، وهو ما كان يتجاوزه
    /// new المباشر)، والسياق المشترك القائم ومسارات
    /// الإغلاق/المزامنة/النسخ لا تُلمس هنا. كل سياق من المصنع
    /// ملك منشئه: قصير العمر بـusing، وطويل عمر النافذة يُغلق
    /// معها — المصنع لا يحتفظ ولا يشارك ولا يتخلص نيابة عنه.
    /// </summary>
    public sealed class AppDbContextFactory
        : IDbContextFactory<AppDbContext>
    {
        private readonly Func<AppDbContext> _create;

        /// <summary>المصنع الإنتاجي الافتراضي للكود بلا حقن.</summary>
        public static AppDbContextFactory Default { get; } =
            new AppDbContextFactory();

        /// <summary>إنتاج: نفس مسار DbContextManager القائم.</summary>
        public AppDbContextFactory()
            : this(DbContextManager.CreateContext)
        {
        }

        /// <summary>
        /// خيارات صريحة (اختبار InMemory/SQLite مؤقت، بوابة ويب):
        /// لا يمر بـDbContextManager فلا تحويل قديم ولا مسار
        /// قاعدة الإنتاج.
        /// </summary>
        public AppDbContextFactory(
            DbContextOptions<AppDbContext> options)
            : this(() => new AppDbContext(
                options ?? throw new ArgumentNullException(
                    nameof(options))))
        {
        }

        /// <summary>منشئ مخصص (اختبار/تركيب مستقبلي).</summary>
        public AppDbContextFactory(Func<AppDbContext> create)
        {
            _create = create
                ?? throw new ArgumentNullException(nameof(create));
        }

        public AppDbContext CreateDbContext()
            => _create()
                ?? throw new InvalidOperationException(
                    "مصنع السياق أعاد null — راجع منشئ المصنع.");

        public ValueTask<AppDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(CreateDbContext());
        }
    }
}

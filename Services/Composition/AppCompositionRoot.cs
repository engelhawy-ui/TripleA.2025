using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SimpleAccountingAppNew.Services.Contracts;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.Composition
{
    /// <summary>
    /// جذر تركيب البرنامج (Composition Root) الواحد: المكان
    /// الوحيد الذي تُربط فيه عقود خدمات النواة المختارة
    /// بتنفيذاتها وأعمارها، بدل إنشاء مبعثر أو تسجيلات
    /// ساكنة جديدة. الخريطة والحدود وما تبقى:
    /// docs/MODULES-DI-MAP.md.
    ///
    /// حدود مقصودة بأقل تغيير آمن:
    /// - لا إعادة كتابة: المستدعون القائمون (new ExportService،
    ///   AppDbContextFactory.Default، AppDialogs، منفذ الإشعار
    ///   الساكن) يعملون كما هم؛ الجذر يضيف مسار حقن للكود
    ///   الجديد والمنقول عند لمسه، ولا يغيّر سلوكًا قائمًا.
    /// - تنفيذات المضيف (إشعار/حوارات WPF اليوم، بوابة ويب
    ///   لاحقًا) لا تعرفها طبقة الخدمات: المضيف يمرّرها في
    ///   configureHostServices، فلا مرجع من Services إلى Views.
    /// - كل تسجيل نواة TryAdd: ما سجّله المضيف/الاختبار قبل
    ///   النواة يغلب، فيُستبدل مصنع السياق أو مصرف التدقيق
    ///   في الاختبارات دون لمس قاعدة حقيقية.
    /// - سجلّ المديولات (ModuleRegistry) غير مسجّل هنا عمدًا:
    ///   بوابة الشل تملك نسختها وحالة تفعيلها، ونسخة ثانية
    ///   من الجذر كانت ستتباعد عنها. يُسجَّل فقط عندما تقرأ
    ///   البوابة والصفحة من نسخة الجذر نفسها.
    /// </summary>
    public static class AppCompositionRoot
    {
        private static readonly object Gate = new();
        private static IServiceProvider? _current;

        /// <summary>مزود العملية الحالي بعد Initialize، أو null قبلها.</summary>
        public static IServiceProvider? Current
        {
            get { lock (Gate) return _current; }
        }

        /// <summary>
        /// بناء مزود مستقل (اختبارات/مضيف بديل) دون لمس
        /// Current. validateOnBuild للاختبارات: يثبت أن كل
        /// تسجيل قابل للبناء؛ بدء التشغيل لا يفعّله حتى لا
        /// يتحول خطأ تسجيل مستقبلي إلى منع إقلاع قبل بواباته.
        /// ValidateScopes مفعّل دائمًا: خدمة النطاق (المهام)
        /// لا تُحلّ من الجذر أبدًا.
        /// </summary>
        public static IServiceProvider Build(
            Action<IServiceCollection>? configureHostServices = null,
            bool validateOnBuild = false)
        {
            var services = new ServiceCollection();
            configureHostServices?.Invoke(services);
            RegisterCoreServices(services);
            return services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = validateOnBuild,
            });
        }

        /// <summary>
        /// تهيئة مزود العملية مرة واحدة من مضيف بدء التشغيل.
        /// نداء ثانٍ يعيد القائم ولا يبني مزودًا موازيًا
        /// تتباعد مفرداته (مصنع/تدقيق) عن الأول.
        /// </summary>
        public static IServiceProvider Initialize(
            Action<IServiceCollection>? configureHostServices = null)
        {
            lock (Gate)
            {
                _current ??= Build(configureHostServices);
                return _current;
            }
        }

        /// <summary>للاختبارات فقط: إغلاق المزود وإعادة ما قبل التهيئة.</summary>
        public static void ResetForTests()
        {
            lock (Gate)
            {
                (_current as IDisposable)?.Dispose();
                _current = null;
            }
        }

        private static void RegisterCoreServices(IServiceCollection services)
        {
            // مصنع سياق واحد للعملية: نفس Default القائم
            // (تحويل العقود القديمة مرة واحدة كما صُمم)،
            // وكل سياق منه ملك منشئه قصير العمر.
            services.TryAddSingleton<IDbContextFactory<AppDbContext>>(
                _ => AppDbContextFactory.Default);

            // منافذ نواة بلا حالة: محوّلات فوق القائم حرفيًا.
            services.TryAddSingleton<IAppLogger, RotatingAppLogger>();
            services.TryAddSingleton<IPermissionChecker, PermissionChecker>();

            // مصرف تدقيق التصدير الواحد القائم (ملف محلي أو
            // صامت بمتغير البيئة)؛ لا يُبنى ملف عند التسجيل.
            services.TryAddSingleton<IExportAuditSink>(
                _ => ExportAuditLog.DefaultSink);

            // التصدير عابر: كتّاب صيغ لكل عملية كما في
            // new ExportService القائم، بمصرف ومسجّل محقونين
            // بدل الافتراضيين الساكنين — نفس الوجهتين.
            services.TryAddTransient<IExportService>(provider =>
            {
                var logger = provider.GetRequiredService<IAppLogger>();
                return new ExportService(
                    logger: (source, exception) =>
                        logger.Error(source, exception.Message, exception),
                    auditSink: provider
                        .GetRequiredService<IExportAuditSink>());
            });

            // المهام نطاقية: سياق واحد لكل نطاق عمل، وإغلاق
            // النطاق يغلق الخدمة فسياقها (TodoService.Dispose).
            // لا تُحلّ من الجذر (ValidateScopes).
            services.TryAddScoped<ITodoService>(provider => new TodoService(
                provider.GetRequiredService<IDbContextFactory<AppDbContext>>()
                    .CreateDbContext()));
        }
    }
}

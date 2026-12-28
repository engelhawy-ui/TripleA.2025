// مسار Blazor للبوابة: خدمة جلسة الواجهة الوحيدة بين
// مكونات Blazor وخدمة البوابة. لا منطق أعمال هنا إطلاقًا:
// المصادقة وحد المعدل من PortalHttpHandler نفسه (نفس مسار
// API)، وكل قراءة عبر PortalApiService بعقودها وصلاحياتها
// الصفية وتدقيقها. الرمز لا يُحفظ هنا ولا يُسجَّل؛ يعيش في
// ذاكرة دائرة Blazor عند المستخدم وحده ويُمرَّر لكل طلب،
// والمنح تُعاد قراءتها في كل مصادقة فلا تعيش صلاحية مسحوبة.
using SimpleAccountingAppNew.Services.Plan4.Portal;

namespace TripleA.PortalHost.Blazor
{
    /// <summary>
    /// نتيجة شاشة ملف العميل: رأس الملف وكشف الحساب كما
    /// أعادتهما خدمة البوابة، بلا أي حساب أو إعادة تفسير.
    /// الكشف فارغ إن فشلت قراءة الرأس أصلًا.
    /// </summary>
    public sealed record PortalClientFileView(
        PortalResult<PortalClientHomeDto> Home,
        PortalResult<PortalPageResult<PortalStatementLineDto>>?
            Statement);

    /// <summary>
    /// جسر Blazor إلى البوابة: رمز جلسة قائم (صدر من دخول
    /// المكتب أو إصدار رمز عميل/عضو عبر API) ← فاعل متحقق
    /// منه بنفس مصادقة المعالج ← قراءات PortalApiService.
    /// تسجيل دخول ذاتي بكلمة مرور داخل Blazor (كوكي/جلسة
    /// متصفح) قرار أمني لاحق منفصل، لا يُخترع هنا.
    /// </summary>
    public sealed class PortalWebSessionService
    {
        private readonly PortalApiHostComponents _components;

        public PortalWebSessionService(
            PortalApiHostComponents components) =>
            _components = components
                ?? throw new ArgumentNullException(
                    nameof(components));

        /// <summary>
        /// ملف عميل واحد لفاعل الرمز: رأس وكشف (أول 50 سطرًا).
        /// عميل غيرك يرجع NotFound من الخدمة نفسها كما في
        /// API، فلا تكشف الشاشة وجوده ولا تفرّع القاعدة.
        /// </summary>
        public async Task<PortalClientFileView>
            GetClientFileAsync(
                string? token, string? clientId,
                CancellationToken cancellationToken = default)
        {
            PortalPrincipal? principal = await _components.Handler
                .AuthenticateTokenAsync(token, cancellationToken)
                .ConfigureAwait(false);
            if (principal == null)
                return new PortalClientFileView(
                    PortalResult<PortalClientHomeDto>.Fail(
                        PortalErrorCode.Unauthorized,
                        Correlation()),
                    null);
            if (!_components.Handler.TryAllowRead(principal))
                return new PortalClientFileView(
                    PortalResult<PortalClientHomeDto>.Fail(
                        PortalErrorCode.RateLimited,
                        Correlation()),
                    null);

            string corr = Correlation();
            PortalResult<PortalClientHomeDto> home =
                await _components.Api.GetClientHomeAsync(
                    principal, clientId, corr, cancellationToken)
                    .ConfigureAwait(false);
            if (!home.Success)
                return new PortalClientFileView(home, null);

            PortalResult<PortalPageResult<PortalStatementLineDto>>
                statement = await _components.Api
                    .GetClientStatementAsync(
                        principal, clientId,
                        new PortalPageRequest(1, 50), corr,
                        cancellationToken)
                    .ConfigureAwait(false);
            return new PortalClientFileView(home, statement);
        }

        private static string Correlation() =>
            "blazor-" + Guid.NewGuid().ToString("N");
    }
}

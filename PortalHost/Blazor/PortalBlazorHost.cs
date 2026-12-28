// مسار Blazor للبوابة: مضيف ASP.NET Core واحد يخدم
// واجهة Blazor Server (الشاشات الجديدة) ويفوّض مسارات
// API القائمة (/api/v1 و/health) كما هي إلى
// PortalHttpHandler نفسه، فلا تتفرع المصادقة ولا حد
// المعدل ولا عدم التكرار ولا التدقيق بين واجهة وAPI.
//
// حدود صريحة:
// - نفس ربط المضيف القائم (Loopback افتراضيًا، والأوسع
//   بعلم صريح وبلا TLS من هنا)؛ Blazor لا يفتح منفذًا
//   ثانيًا ولا يغيّر حدود التعريض.
// - لا أصول خارجية (لا CDN ولا خطوط شبكية) ولا أسرار في
//   الواجهة؛ التنسيق مضمّن في App.razor حتى يقوم نظام
//   تصميم ويب مستقل.
// - WPF لا يُلمس: الشاشات الجديدة وحدها تولد هنا، وكل
//   شاشة تقرأ/تكتب عبر PortalApiService وعقودها فقط.
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimpleAccountingAppNew.Services.Plan4.Portal;
using TripleA.PortalHost.Components;

namespace TripleA.PortalHost.Blazor
{
    /// <summary>
    /// تركيب تطبيق الويب: Blazor تفاعلي على الخادم +
    /// تفويض API للمعالج القائم. لا بدء هنا؛ البدء
    /// والإيقاف بيد PortalHostInstance كما كان.
    /// </summary>
    public static class PortalBlazorHost
    {
        // نفس سقف جسم الطلب الذي فرضه مستمع HttpListener
        // السابق (413 فوقه)، حتى لا يتسع سطح API بنقل
        // وسيلة النقل إلى Kestrel.
        private const int MaxBodyBytes = 262144;

        public static WebApplication Build(
            PortalHostOptions options,
            PortalApiHostComponents components,
            PortalWebSessionService webSession)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(components);
            ArgumentNullException.ThrowIfNull(webSession);

            var builder = WebApplication.CreateBuilder(
                new WebApplicationOptions
                {
                    // جذر المحتوى مجلد التجميع لا مجلد
                    // التشغيل: بيان أصول Blazor الثابتة
                    // يُكتشف بجانب المضيف أينما شُغّل
                    // (ومنها اختبارات داخل العملية نفسها).
                    ContentRootPath = AppContext.BaseDirectory,
                    ApplicationName = "TripleA.PortalHost",
                    Args = Array.Empty<string>()
                });
            builder.WebHost.UseUrls(
                options.Prefix.TrimEnd('/'));
            // أصول إطار Blazor (blazor.web.js) من بيان
            // البناء نفسه في أي بيئة، لا في Development
            // وحدها؛ بلا بيان (نشر مكتمل) تُخدم فيزيائيًا.
            string manifest = Path.Combine(
                AppContext.BaseDirectory,
                "TripleA.PortalHost"
                + ".staticwebassets.runtime.json");
            if (File.Exists(manifest))
                builder.WebHost.UseStaticWebAssets();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);

            // مفاتيح حماية البيانات (antiforgery/وصف دائرة
            // Blazor) في ذاكرة العملية فقط: جلسات البوابة
            // أصلًا ذاكرية وتنتهي بإعادة التشغيل، فلا يُكتب
            // مفتاح غير مشفر على قرص ولا يُدار سر جديد هنا.
            // النشر الحقيقي لاحقًا يقرر مخزن مفاتيح دائمًا.
            builder.Services.AddDataProtection()
                .UseEphemeralDataProtectionProvider();
            builder.Services.AddRazorComponents()
                .AddInteractiveServerComponents();
            builder.Services.AddSingleton(options);
            builder.Services.AddSingleton(components);
            builder.Services.AddSingleton(webSession);

            WebApplication app = builder.Build();

            // ترويسات أمان أساسية لكل رد (واجهة وAPI):
            // بيانات بوابة لا تُخزَّن ولا تُضمَّن في إطار.
            app.Use(async (context, next) =>
            {
                context.Response.Headers["X-Content-Type-Options"]
                    = "nosniff";
                context.Response.Headers["X-Frame-Options"]
                    = "DENY";
                context.Response.Headers["Referrer-Policy"]
                    = "no-referrer";
                context.Response.Headers["Cache-Control"]
                    = "no-store";
                await next().ConfigureAwait(false);
            });

            // API القائم بلا تغيير: ترجمة نقل فقط من
            // HttpContext إلى عقد المعالج وبالعكس.
            app.Use(async (context, next) =>
            {
                string path = context.Request.Path.Value
                    ?? string.Empty;
                if (path != "/health"
                    && !path.StartsWith(
                        "/api/", StringComparison.Ordinal))
                {
                    await next().ConfigureAwait(false);
                    return;
                }
                await DelegateApiAsync(
                        components.Handler, context)
                    .ConfigureAwait(false);
            });

            app.UseAntiforgery();
            app.MapRazorComponents<App>()
                .AddInteractiveServerRenderMode();
            return app;
        }

        private static async Task DelegateApiAsync(
            PortalHttpHandler handler, HttpContext context)
        {
            if (context.Request.ContentLength > MaxBodyBytes)
            {
                context.Response.StatusCode = 413;
                return;
            }
            string? body = null;
            if (context.Request.ContentLength is > 0
                || context.Request.Headers.ContainsKey(
                    "Transfer-Encoding"))
            {
                using var buffer = new MemoryStream();
                byte[] chunk = new byte[8192];
                int read;
                while ((read = await context.Request.Body
                           .ReadAsync(chunk, context.RequestAborted)
                           .ConfigureAwait(false)) > 0)
                {
                    if (buffer.Length + read > MaxBodyBytes)
                    {
                        context.Response.StatusCode = 413;
                        return;
                    }
                    buffer.Write(chunk, 0, read);
                }
                body = Encoding.UTF8.GetString(buffer.ToArray());
            }

            var headers = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string,
                         Microsoft.Extensions.Primitives
                             .StringValues> header
                     in context.Request.Headers)
                headers[header.Key] =
                    string.Join(",", header.Value.ToArray());
            var query = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string,
                         Microsoft.Extensions.Primitives
                             .StringValues> item
                     in context.Request.Query)
                query[item.Key] =
                    string.Join(",", item.Value.ToArray());

            var request = new PortalHttpRequest(
                context.Request.Method,
                context.Request.Path.Value ?? string.Empty,
                query, headers, body);
            using PortalHttpResponse response = await handler
                .HandleAsync(request, context.RequestAborted)
                .ConfigureAwait(false);
            context.Response.StatusCode = response.StatusCode;
            context.Response.ContentType = response.ContentType;
            foreach (KeyValuePair<string, string> header
                     in response.Headers)
                context.Response.Headers[header.Key] = header.Value;
            if (response.BodyStream != null)
            {
                await response.BodyStream.CopyToAsync(
                        context.Response.Body,
                        context.RequestAborted)
                    .ConfigureAwait(false);
            }
            else if (response.BodyBytes.Length > 0)
            {
                context.Response.ContentLength =
                    response.BodyBytes.Length;
                await context.Response.Body.WriteAsync(
                        response.BodyBytes,
                        context.RequestAborted)
                    .ConfigureAwait(false);
            }
        }
    }
}

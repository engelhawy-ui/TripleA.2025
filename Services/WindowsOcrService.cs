using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نتيجة قراءة صورة بمحرك OCR المدمج في ويندوز.</summary>
    public sealed class WindowsOcrOutcome
    {
        public bool Success { get; set; }
        public string Text { get; set; } = string.Empty;
        /// <summary>لغة المحرك المستخدم فعليًا (مثل ar-EG أو en-US).</summary>
        public string? LanguageTag { get; set; }
        /// <summary>هل توجد لغة OCR عربية مثبتة على الجهاز؟</summary>
        public bool ArabicAvailable { get; set; }
        /// <summary>سبب فشل/تنبيه بالعربية يُعرض للمستخدم كما هو.</summary>
        public string? MessageArabic { get; set; }
    }

    /// <summary>
    /// قراءة نص صورة فاتورة بمحرك Windows.Media.Ocr المدمج في نظام
    /// التشغيل نفسه: مجاني، محلي بالكامل، الصورة لا تغادر الجهاز ولا
    /// تُرسل لأي خدمة خارجية، ولا مكتبة طرف ثالث. جودة العربية تعتمد
    /// على تثبيت لغة OCR العربية في ويندوز؛ إن غابت نستخدم لغة الملف
    /// الشخصي/الإنجليزية للأرقام وننبّه المستخدم صراحة.
    /// </summary>
    public static class WindowsOcrService
    {
        public static async Task<WindowsOcrOutcome> RecognizeAsync(byte[] imageBytes)
        {
            var outcome = new WindowsOcrOutcome();
            if (imageBytes == null || imageBytes.Length == 0)
            {
                outcome.MessageArabic = "لا توجد صورة لقراءتها.";
                return outcome;
            }
            if (!OperatingSystem.IsWindows())
            {
                outcome.MessageArabic = "قراءة الصور متاحة على ويندوز فقط.";
                return outcome;
            }

            try
            {
                outcome.ArabicAvailable = OcrEngine.AvailableRecognizerLanguages
                    .Any(l => l.LanguageTag.StartsWith(
                        "ar", StringComparison.OrdinalIgnoreCase));

                OcrEngine? engine =
                    TryCreate("ar-EG") ?? TryCreate("ar")
                    ?? OcrEngine.TryCreateFromUserProfileLanguages()
                    ?? TryCreate("en-US");
                if (engine == null)
                {
                    outcome.MessageArabic =
                        "محرك قراءة الصور (OCR) غير متاح على هذا الجهاز. " +
                        "ثبّت اللغة العربية من إعدادات ويندوز: الوقت واللغة ← اللغة والمنطقة ← إضافة لغة «العربية» مع ميزة التعرف على النص، ثم أعد المحاولة. يمكنك إدخال الفاتورة يدويًا الآن.";
                    return outcome;
                }
                outcome.LanguageTag = engine.RecognizerLanguage.LanguageTag;
                if (!outcome.ArabicAvailable)
                {
                    outcome.MessageArabic =
                        "تنبيه: لغة قراءة النصوص العربية (OCR) غير مثبتة على هذا الجهاز، " +
                        $"فقرأنا الصورة بلغة {outcome.LanguageTag}؛ الأرقام قد تُقرأ لكن أسماء البنود العربية غالبًا لن تُقرأ صحيحة. " +
                        "لتفعيل العربية: إعدادات ويندوز ← الوقت واللغة ← اللغة والمنطقة ← إضافة «العربية» مع ميزة التعرف على النص.";
                }

                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(imageBytes);
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                    writer.DetachStream();
                }
                stream.Seek(0);

                BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);

                // تصغير فقط إن تجاوزت الصورة حد المحرك، مع احترام
                // اتجاه EXIF حتى لا تُقرأ صور الهاتف مقلوبة/مدوّرة.
                var transform = new BitmapTransform();
                uint maxDimension = OcrEngine.MaxImageDimension;
                uint longest = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
                if (maxDimension > 0 && longest > maxDimension)
                {
                    double scale = (double)maxDimension / longest;
                    transform.ScaledWidth =
                        Math.Max(1u, (uint)Math.Round(decoder.PixelWidth * scale));
                    transform.ScaledHeight =
                        Math.Max(1u, (uint)Math.Round(decoder.PixelHeight * scale));
                    transform.InterpolationMode = BitmapInterpolationMode.Fant;
                }

                using SoftwareBitmap bitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    transform,
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage);

                OcrResult ocr = await engine.RecognizeAsync(bitmap);
                outcome.Text = string.Join(
                    Environment.NewLine,
                    ocr.Lines.Select(l => l.Text).Where(t => !string.IsNullOrWhiteSpace(t)));
                outcome.Success = !string.IsNullOrWhiteSpace(outcome.Text);
                if (!outcome.Success && outcome.MessageArabic == null)
                {
                    outcome.MessageArabic =
                        "لم يستخرج محرك القراءة أي نص من الصورة. جرّب صورة أقرب وأوضح بإضاءة جيدة وبلا ميلان، أو أدخل الفاتورة يدويًا.";
                }
                return outcome;
            }
            catch (Exception ex)
            {
                outcome.Success = false;
                outcome.MessageArabic =
                    "تعذّرت قراءة الصورة محليًا: " + ex.Message +
                    "\nيمكنك إدخال الفاتورة يدويًا؛ الصورة المرفقة محفوظة مع النموذج كما هي.";
                return outcome;
            }
        }

        private static OcrEngine? TryCreate(string languageTag)
        {
            try
            {
                return OcrEngine.TryCreateFromLanguage(new Language(languageTag));
            }
            catch
            {
                return null;
            }
        }
    }
}

// نداء Gemini وإعادة المحاولة والبث واستخراج النص.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Data;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    public partial class GeminiAIService
    {
        /// <summary>
        /// طبقة إعادة المحاولة الوحيدة: محاولتان كحد أقصى على نموذج
        /// مثبت (AiSpeedPolicy)، للأخطاء العابرة فقط، وكلها داخل
        /// مهلة السؤال الإجمالية. البثّ محاولة أولى عند وجود
        /// onPartialAnswer وفشله قبل أي نص يجعل المحاولة الثانية
        /// طلبًا عاديًا — لا بثّ ثم طلب عادي ثم إعادة فوقهما.
        /// </summary>
        private async Task<(string? text, string? error)> CallGeminiAsync(
            string prompt, double temperature, AiCallContext ctx,
            List<AiAttachment>? attachments, string model, bool sqlMode,
            Action<string>? onPartialAnswer = null)
        {
            var json = await BuildRequestJsonAsync(prompt, temperature, ctx, attachments, sqlMode);
            if (json == null)
                return (null, ctx.UserToken.IsCancellationRequested
                    ? AiSpeedPolicy.CancelledMessage : AiSpeedPolicy.TimeoutMessage);

            string currentModel = model;
            string lastError = AiSpeedPolicy.SlowServiceMessage;

            for (int attempt = 0; attempt < AiSpeedPolicy.MaxAttemptsPerCall; attempt++)
            {
                if (ctx.UserToken.IsCancellationRequested)
                    return (null, AiSpeedPolicy.CancelledMessage);
                if (ctx.DeadlineExceeded || ctx.Remaining <= TimeSpan.Zero)
                    return (null, AiSpeedPolicy.TimeoutMessage);

                var result = onPartialAnswer != null && attempt == 0
                    ? await TryStreamAsync(currentModel, json, ctx, onPartialAnswer)
                    : await SendGenerateContentAsync(currentModel, json, ctx);

                if (result.text != null)
                    return (result.text, null);
                if (result.error != null && !result.transient)
                    return (null, result.error);
                lastError = result.error ?? lastError;

                if (!AiSpeedPolicy.ShouldRetry(attempt, result.statusCode, ctx.Remaining))
                    break;

                if (result.statusCode == 404)
                    currentModel = AiSpeedPolicy.AlternateModel(currentModel);
                ctx.Stage(AiSpeedPolicy.StageRetrying);
                try
                {
                    await Task.Delay(
                        AiSpeedPolicy.RetryDelay(result.statusCode, result.retryAfter),
                        ctx.DeadlineToken);
                }
                catch (OperationCanceledException)
                {
                    return (null, ctx.UserToken.IsCancellationRequested
                        ? AiSpeedPolicy.CancelledMessage
                        : AiSpeedPolicy.TimeoutMessage);
                }
            }

            if (ctx.UserToken.IsCancellationRequested)
                return (null, AiSpeedPolicy.CancelledMessage);
            if (ctx.DeadlineExceeded)
                return (null, AiSpeedPolicy.TimeoutMessage);
            return (null, lastError);
        }

        private sealed class GeminiAttemptResult
        {
            public string? text;
            public string? error;
            public int? statusCode;
            public bool transient;
            public TimeSpan? retryAfter;
        }

        private static GeminiAttemptResult AttemptError(string error,
            int? statusCode = null, bool transient = true, TimeSpan? retryAfter = null) =>
            new GeminiAttemptResult
            {
                error = error,
                statusCode = statusCode,
                transient = transient,
                retryAfter = retryAfter
            };

        /// <summary>بناء جسم الطلب مرة واحدة وإعادة استخدامه في المحاولة الثانية.</summary>
        private async Task<string?> BuildRequestJsonAsync(string prompt, double temperature,
            AiCallContext ctx, List<AiAttachment>? attachments, bool sqlMode)
        {
            var messageParts = new List<object> { new { text = prompt } };

            // المرفقات البصرية: صور وPDF تذهب inline_data لرؤية Gemini.
            // الصور الكبيرة تُصغَّر قبل الإرسال (سرعة + تكلفة) مع بقاء النص مقروءًا.
            if (attachments != null)
            {
                foreach (var att in attachments.Where(a => a.IsImage || a.IsPdf))
                {
                    if (string.IsNullOrEmpty(att.FilePath) || !File.Exists(att.FilePath)) continue;
                    try
                    {
                        var bytes = await File.ReadAllBytesAsync(att.FilePath, ctx.DeadlineToken);
                        var mime = att.IsPdf ? "application/pdf" : att.MimeType;
                        if (att.IsImage && bytes.Length > 400_000)
                        {
                            var compressed = await _optimizationService.CompressImageAsync(bytes, 1600, 82);
                            if (compressed.Length < bytes.Length)
                            {
                                bytes = compressed;
                                mime = "image/jpeg";
                            }
                        }
                        messageParts.Add(new
                        {
                            inline_data = new
                            {
                                mime_type = mime,
                                data = Convert.ToBase64String(bytes)
                            }
                        });
                    }
                    catch (OperationCanceledException) { return null; }
                    catch (Exception ex)
                    {
                        LogError($"Error loading attachment {att.FileName}: {ex.Message}");
                    }
                }
            }

            var requestBody = new
            {
                systemInstruction = sqlMode ? new { parts = new[] { new { text = BuildSystemInstruction() } } } : null,
                contents = new[] { new { parts = messageParts.ToArray() } },
                generationConfig = new { temperature, thinkingConfig = new { thinkingBudget = 0 } }
            };
            return JsonSerializer.Serialize(requestBody);
        }

        private async Task<GeminiAttemptResult> SendGenerateContentAsync(
            string modelName, string json, AiCallContext ctx)
        {
            try
            {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.DeadlineToken);
                attemptCts.CancelAfter(AiSpeedPolicy.AttemptBudget(ctx.Remaining));
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var request = NewRequest(HttpMethod.Post, $"{BaseUrl}{modelName}:generateContent", content);
                using var response = await _httpClient.SendAsync(request, attemptCts.Token);
                var body = await response.Content.ReadAsStringAsync(attemptCts.Token);

                if (response.IsSuccessStatusCode)
                {
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var result = JsonSerializer.Deserialize<GeminiResponse>(body, options);
                    var parts = result?.candidates?.FirstOrDefault()?.content?.parts;
                    var text = parts == null ? null : string.Concat(parts.Select(p => p.text));
                    return string.IsNullOrWhiteSpace(text)
                        ? AttemptError("لم أتمكن من الحصول على إجابة. جرّب مرة أخرى.")
                        : new GeminiAttemptResult { text = text.Trim() };
                }

                LogError($"Model={modelName} Status={(int)response.StatusCode} Body={Truncate(body, 500)}");
                int code = (int)response.StatusCode;
                return AttemptError(FriendlyError(response.StatusCode), code,
                    transient: AiSpeedPolicy.IsTransientStatus(code) || code == 404,
                    retryAfter: response.Headers.RetryAfter?.Delta);
            }
            catch (OperationCanceledException) when (ctx.UserToken.IsCancellationRequested)
            {
                return AttemptError(AiSpeedPolicy.CancelledMessage, transient: false);
            }
            catch (OperationCanceledException) when (ctx.DeadlineExceeded)
            {
                return AttemptError(AiSpeedPolicy.TimeoutMessage, transient: false);
            }
            catch (OperationCanceledException)
            {
                // مهلة المحاولة وحدها: خطأ عابر يستحق المحاولة الثانية
                return AttemptError(AiSpeedPolicy.SlowServiceMessage);
            }
            catch (HttpRequestException ex)
            {
                LogError($"HTTP error Model={modelName}: {ex.Message}");
                return AttemptError("تعذر الاتصال بخدمة الذكاء الاصطناعي. تحقق من الإنترنت ثم حاول مرة أخرى.");
            }
        }

        /// <summary>
        /// بثّ الإجابة عبر streamGenerateContent (SSE): كل جزء يصل يُمرَّر فورًا
        /// إلى onPartialAnswer بالنص المتراكم. فشل قبل أي نص خطأ عابر
        /// يجعل المحاولة الثانية طلبًا عاديًا، ونص جزئي وصل فعلًا
        /// يُعتمد كما هو بدل إعادة توليده من الصفر.
        /// </summary>
        private async Task<GeminiAttemptResult> TryStreamAsync(
            string modelName, string json, AiCallContext ctx, Action<string> onPartialAnswer)
        {
            var accumulated = new StringBuilder();
            try
            {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.DeadlineToken);
                attemptCts.CancelAfter(AiSpeedPolicy.AttemptBudget(ctx.Remaining));
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var request = NewRequest(HttpMethod.Post,
                    $"{BaseUrl}{modelName}:streamGenerateContent?alt=sse", content);
                using var response = await _httpClient.SendAsync(request,
                    HttpCompletionOption.ResponseHeadersRead, attemptCts.Token);

                if (!response.IsSuccessStatusCode)
                {
                    var errBody = await response.Content.ReadAsStringAsync(attemptCts.Token);
                    LogError($"Stream Model={modelName} Status={(int)response.StatusCode} Body={Truncate(errBody, 500)}");
                    int code = (int)response.StatusCode;
                    return AttemptError(FriendlyError(response.StatusCode), code,
                        transient: AiSpeedPolicy.IsTransientStatus(code) || code == 404,
                        retryAfter: response.Headers.RetryAfter?.Delta);
                }

                using var stream = await response.Content.ReadAsStreamAsync(attemptCts.Token);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                string? line;
                while ((line = await reader.ReadLineAsync(attemptCts.Token)) != null)
                {
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    var payload = line.Substring(5).Trim();
                    if (payload.Length == 0 || payload == "[DONE]") continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(payload);
                        if (doc.RootElement.TryGetProperty("candidates", out var cands) &&
                            cands.GetArrayLength() > 0 &&
                            cands[0].TryGetProperty("content", out var contentEl) &&
                            contentEl.TryGetProperty("parts", out var parts))
                        {
                            foreach (var part in parts.EnumerateArray())
                            {
                                if (part.TryGetProperty("text", out var textEl))
                                {
                                    accumulated.Append(textEl.GetString());
                                }
                            }
                            if (accumulated.Length > 0)
                                onPartialAnswer(accumulated.ToString());
                        }
                    }
                    catch (JsonException) { /* جزء غير مكتمل — نتجاهله */ }
                }

                var finalText = accumulated.ToString().Trim();
                return finalText.Length > 0
                    ? new GeminiAttemptResult { text = finalText }
                    : AttemptError("لم أتمكن من الحصول على إجابة. جرّب مرة أخرى.");
            }
            catch (OperationCanceledException) when (ctx.UserToken.IsCancellationRequested)
            {
                return AttemptError(AiSpeedPolicy.CancelledMessage, transient: false);
            }
            catch (OperationCanceledException) when (ctx.DeadlineExceeded)
            {
                var partial = accumulated.ToString().Trim();
                return partial.Length > 0
                    ? new GeminiAttemptResult { text = partial }
                    : AttemptError(AiSpeedPolicy.TimeoutMessage, transient: false);
            }
            catch (Exception ex)
            {
                LogError($"Stream error: {ex.Message}");
                var partial = accumulated.ToString().Trim();
                return partial.Length > 0
                    ? new GeminiAttemptResult { text = partial }
                    : AttemptError(AiSpeedPolicy.SlowServiceMessage);
            }
        }

        private static string Truncate(string value, int max) =>
            value.Length <= max ? value : value.Substring(0, max) + "...";

        /// <summary>استخراج نص صورة برؤية Gemini (بديل OCR المحلي الميت).</summary>
        public async Task<string> ExtractImageTextAsync(string imagePath)
        {
            if (!_hasKey || !File.Exists(imagePath)) return string.Empty;
            _cancellationTokenSource = new CancellationTokenSource();
            using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(
                _cancellationTokenSource.Token);
            deadlineCts.CancelAfter(AiSpeedPolicy.OverallDeadline);
            var ctx = new AiCallContext
            {
                UserToken = _cancellationTokenSource.Token,
                DeadlineToken = deadlineCts.Token,
                DeadlineUtc = DateTimeOffset.UtcNow + AiSpeedPolicy.OverallDeadline
            };
            try
            {
                var attachments = new List<AiAttachment>
                {
                    new AiAttachment
                    {
                        FilePath = imagePath,
                        FileName = Path.GetFileName(imagePath),
                        MimeType = GetMimeType(imagePath),
                        IsImage = true
                    }
                };
                // استخراج نص صورة على Flash الكامل لدقة الرؤية،
                // وبنفس مهلة وطبقة إعادة محاولة السؤال الواحد
                var (text, error) = await CallGeminiAsync(
                    "استخرج كل النص المكتوب في هذه الصورة حرفيًا كما هو، سطرًا بسطر، دون أي شرح أو تعليق. إن لم يوجد نص أجب بـ: لا يوجد نص.",
                    0.0, ctx, attachments, AiSpeedPolicy.SqlModel, sqlMode: false);
                return error == null ? (text ?? string.Empty) : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string FriendlyError(HttpStatusCode status)
        {
            switch ((int)status)
            {
                case 400: return "الطلب غير صالح أو المفتاح غير صحيح. تحقق من المفتاح.";
                case 401:
                case 403: return "المفتاح غير مصرح له باستخدام هذه الخدمة. تحقق من المفتاح وإعداداته.";
                case 404: return "لم يتم العثور على نموذج متاح لحسابك.";
                case 429: return "تم تجاوز حد الاستخدام. انتظر قليلاً ثم حاول مرة أخرى.";
                case 503: return "النموذج مشغول حالياً بسبب الطلب العالي. حاول مرة أخرى بعد قليل.";
                default:
                    return (int)status >= 500
                        ? "خدمة Google غير متاحة مؤقتاً. حاول لاحقاً."
                        : $"حدث خطأ ({(int)status}). التفاصيل محفوظة في ملف السجل.";
            }
        }

        private static void LogError(string message) =>
            // سجل تشخيصي واحد مدوّر (بند 20) بدل ai-errors.log منفصل؛
            // سجل تدقيق كتابة AI يبقى مستقلًا عمدًا.
            RotatingLogService.WriteError("AI", Truncate(message, 2000));

        private static string GetMimeType(string filePath)
        {
            var extension = Path.GetExtension(filePath).ToLowerInvariant();
            return extension switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".webp" => "image/webp",
                _ => "image/jpeg"
            };
        }

        private static string? ExtractJsonFromText(string text)
        {
            try
            {
                // البحث عن JSON بين علامات { و }
                var startIdx = text.IndexOf('{');
                var endIdx = text.LastIndexOf('}');

                if (startIdx >= 0 && endIdx > startIdx)
                {
                    var jsonText = text.Substring(startIdx, endIdx - startIdx + 1);
                    return jsonText;
                }
            }
            catch (Exception ex) { App.LogException(ex, "ReadExamplesFile"); }

            return null;
        }
    }
}

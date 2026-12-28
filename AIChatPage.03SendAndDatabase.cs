// إرسال السؤال وتأكيد تعديل قاعدة البيانات وتنفيذه وإضافة عميل.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AIChatPage
    {

        private async Task SendCurrentAsync()
        {
            if (_isBusy) return;

            string question = QuestionTextBox.Text.Trim();
            var attachments = new List<AttachedFile>(_attachedFiles);
            if (string.IsNullOrEmpty(question) && attachments.Count == 0)
            {
                AppDialogs.Show("اكتب سؤالًا أو أرفق ملفًا أولاً.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                QuestionTextBox.Focus();
                return;
            }
            if (string.IsNullOrEmpty(question))
                question = "حلّل المرفقات المرسلة واشرح لي محتواها وأهم ما فيها.";

            _isBusy = true;
            _requestDiscarded = false;
            SetBusyUi(true);

            AddMessage(question, true, null, null, null, null, attachments);
            QuestionTextBox.Text = string.Empty;
            _attachedFiles.Clear();
            UpdateAttachedFilesPanel();

            var (loadingBorder, loadingText) = AddLoadingMessage();
            StartLoadingAnimation(loadingBorder);

            try
            {
                // استخراج نص المستندات خارج خيط الواجهة
                string? attachmentContext = null;
                var docs = attachments.Where(a => !a.IsImage && !a.IsPdf).ToList();
                if (docs.Count > 0)
                {
                    loadingText.Text = "جاري قراءة المستندات المرفقة";
                    attachmentContext = await Task.Run(() =>
                    {
                        var sb = new StringBuilder();
                        foreach (var doc in docs)
                        {
                            sb.AppendLine($"===== بداية محتوى الملف: {doc.FileName} =====");
                            try
                            {
                                sb.AppendLine(ExtractDocumentText(doc));
                            }
                            catch (Exception ex)
                            {
                                sb.AppendLine("(تعذر استخراج نص هذا الملف.)");
                            }
                            sb.AppendLine($"===== نهاية محتوى الملف: {doc.FileName} =====");
                            sb.AppendLine();
                        }
                        return sb.ToString();
                    });
                }

                var aiAttachments = attachments
                    .Where(a => a.IsImage || a.IsPdf)
                    .Select(a => new AiAttachment
                    {
                        FilePath = a.FilePath,
                        FileName = a.FileName,
                        IsImage = a.IsImage,
                        IsPdf = a.IsPdf,
                        MimeType = a.IsPdf ? "application/pdf" : MimeTypeOf(a.FilePath)
                    }).ToList();

                loadingText.Text = attachments.Count > 0
                    ? "جاري تحليل المرفقات والإجابة"
                    : "جاري معالجة سؤالك";

                // بثّ تدريجي: النص يظهر كلمة كلمة في فقاعة التحميل نفسها،
                // وقبل بدئه تعرض الفقاعة رسالة المرحلة الحقيقية الحالية
                var lastStreamUpdate = DateTime.MinValue;
                bool streamingStarted = false;
                void OnPartial(string partial)
                {
                    streamingStarted = true;
                    var now = DateTime.UtcNow;
                    if ((now - lastStreamUpdate).TotalMilliseconds < 80) return;
                    lastStreamUpdate = now;
                    Dispatcher.BeginInvoke(() =>
                    {
                        StopLoadingAnimation(loadingBorder);
                        loadingText.Text = partial;
                        ScrollToBottomIfNear();
                    });
                }
                void OnStage(string stage)
                {
                    if (streamingStarted) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!streamingStarted) loadingText.Text = stage;
                    });
                }

                var (answer, table, sql, extractedJson) = await _aiService.AskAsync(
                    question, aiAttachments, attachmentContext, OnPartial, OnStage);

                StopLoadingAnimation(loadingBorder);
                RemoveLoadingMessage(loadingBorder);
                AddMessage(answer, false, table, sql, extractedJson,
                    attachments.Where(a => a.IsImage).Select(a => a.FilePath).ToList(), null);
            }
            catch (Exception ex)
            {
                StopLoadingAnimation(loadingBorder);
                RemoveLoadingMessage(loadingBorder);
                AddMessage(ArabicError.Format("معالجة سؤالك", ex), false);
            }
            finally
            {
                _isBusy = false;
                _requestDiscarded = false;
                SetBusyUi(false);
                UpdateConnectionStatus();
                QuestionTextBox.Focus();
            }
        }

        private static string MimeTypeOf(string path) =>
            Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".pdf" => "application/pdf",
                _ => "application/octet-stream"
            };

        // ================== التأكيد قبل التعديل ==================
        private async Task<bool> ConfirmDatabaseChangeAsync(string sql, string description)
        {
            return await Dispatcher.InvokeAsync(() =>
            {
                var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المساعد الذكي يريد تنفيذ العملية التالية:\n\n{description}\n\nالاستعلام:\n{sql}\n\n" + "قبل التنفيذ ستُنشأ نسخة أمان تلقائية من قاعدة البيانات، وسيُسجَّل الإجراء في سجل تدقيق كتابة الذكاء الاصطناعي، " + $"وأي عملية تؤثر في أكثر من {GeminiAIService.MaxAiWriteRows} صفًا ستُلغى كاملة.\n\nهل توافق على تنفيذ هذه العملية؟", "تأكيد تعديل قاعدة البيانات");
                return result;
            });
        }

        private async Task ExecuteDatabaseChangeAsync(string sql, string description, Button? executeButton = null)
        {
            // حصر كتابة AI بالمسؤول/المدير في الواجهة أيضًا؛ الخدمة
            // تفرضه مجددًا عند التنفيذ فلا يعتمد على إخفاء الزر.
            if (!GeminiAIService.CurrentUserCanWriteViaAi)
            {
                AddMessage(GeminiAIService.AiWriteDeniedMessage(
                    PermissionService.CurrentRole), false);
                return;
            }

            if (await ConfirmDatabaseChangeAsync(sql, description))
            {
                AddMessage("جاري إنشاء نسخة الأمان ثم تنفيذ التعديل...", false);
                var (success, message) = await _aiService.ExecuteNonQueryAsync(sql);
                if (success)
                {
                    // منع إعادة التنفيذ بالخطأ (تكرار INSERT عند الضغط مرتين)
                    if (executeButton != null)
                    {
                        executeButton.IsEnabled = false;
                        executeButton.Content = "تم التنفيذ ✓";
                    }
                    // رسالة الخدمة تحمل عدد الصفوف واسم نسخة الأمان
                    AddMessage(message ?? "تم تنفيذ التعديل بنجاح!", false);
                }
                else
                {
                    AddMessage($"لم يُنفَّذ التعديل:\n{message}", false);
                }
            }
        }

        private async Task AddClientFromJsonAsync(string json, List<string>? images = null)
        {
            // كتابة من بيانات استخرجها الذكاء الاصطناعي: نفس حصر
            // المدير ونسخة الأمان والتدقيق ككتابة SQL، لا مسار جانبي.
            if (!GeminiAIService.CurrentUserCanWriteViaAi)
            {
                AddMessage(GeminiAIService.AiWriteDeniedMessage(
                    PermissionService.CurrentRole), false);
                return;
            }

            try
            {
                // استخراج نص الصور برؤية Gemini عند الحاجة
                string extractedText = string.Empty;
                if (images != null && images.Count > 0)
                {
                    AddMessage("جاري قراءة بيانات الصورة...", false);
                    foreach (var imagePath in images)
                    {
                        var text = await _aiService.ExtractImageTextAsync(imagePath);
                        if (!string.IsNullOrWhiteSpace(text))
                            extractedText += text + "\n";
                    }
                    if (!string.IsNullOrWhiteSpace(extractedText))
                        AddMessage($"النص المستخرج من الصورة:\n{extractedText}", false);
                }

                var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string Get(string key) =>
                    root.TryGetProperty(key, out var p) ? p.GetString() ?? string.Empty : string.Empty;

                string name = Get("اسم_العميل");
                string clientCode = Get("رقم_العميل");
                string address = Get("العنوان");
                string phone = Get("رقم_الهاتف");
                string idCard = Get("رقم_البطاقة");

                if (string.IsNullOrEmpty(name))
                {
                    AddMessage("لم يتم استخراج اسم العميل من الصورة. جرّب صورة أوضح أو اكتب الاسم في رسالتك.", false);
                    return;
                }

                var client = new Client
                {
                    OwnerName = name,
                    ClientCode = string.IsNullOrEmpty(clientCode) ? GenerateClientCode() : clientCode,
                    Address = address,
                    PhoneNumber = phone,
                    IDCardNumber = idCard
                };

                if (await ConfirmDatabaseChangeAsync("", $"إضافة العميل: {name} (كود {client.ClientCode})"))
                {
                    AddMessage("جاري إنشاء نسخة الأمان ثم إضافة العميل...", false);

                    // سجل التدقيق ونسخة الأمان قبل الكتابة، كمسار SQL تمامًا
                    var auditUser = CurrentUser.LoggedInUser;
                    AiWriteAuditEntry AuditEntry(string outcome, string? backup, string? detail)
                        => new AiWriteAuditEntry
                        {
                            Username = auditUser?.Username ?? string.Empty,
                            Role = auditUser?.Role.ToString() ?? string.Empty,
                            Operation = "ADD_CLIENT",
                            Sql = $"إضافة عميل من استخراج صورة: {name} (كود {client.ClientCode})",
                            Outcome = outcome,
                            RowsAffected = outcome == "Committed" ? 1 : null,
                            SafetyBackupPath = backup,
                            Detail = detail
                        };
                    try
                    {
                        GeminiAIService.AppendAiWriteAudit(AuditEntry("Started", null, null));
                    }
                    catch (Exception auditEx)
                    {
                        AddMessage($"تعذّرت كتابة سجل تدقيق كتابة الذكاء الاصطناعي، فلم يُضف العميل: {auditEx.Message}", false);
                        return;
                    }

                    var (backupPath, backupError) =
                        await GeminiAIService.CreateAiWriteSafetyBackupAsync();
                    if (backupPath == null)
                    {
                        try { GeminiAIService.AppendAiWriteAudit(AuditEntry("BackupFailed", null, backupError)); } catch { }
                        AddMessage($"تعذّر إنشاء نسخة الأمان قبل الكتابة، فلم يُضف العميل: {backupError}", false);
                        return;
                    }

                    using var context =
                        AppDbContextFactory.Default.CreateDbContext();
                    context.Clients.Add(client);
                    await context.SaveChangesAsync();

                    string auditWarning = string.Empty;
                    try
                    {
                        GeminiAIService.AppendAiWriteAudit(AuditEntry("Committed", backupPath, null));
                    }
                    catch (Exception auditEx)
                    {
                        auditWarning = $"\nتحذير: تعذّرت كتابة سطر إتمام سجل التدقيق: {auditEx.Message}";
                    }
                    AddMessage($"تم إضافة العميل '{name}' بنجاح بكود {client.ClientCode}! " +
                        $"نسخة الأمان قبل التنفيذ: {Path.GetFileName(backupPath)}{auditWarning}", false);
                }
            }
            catch (Exception ex)
            {
                AddMessage(ArabicError.Format("معالجة البيانات", ex), false);
            }
        }

        /// <summary>نفس ترقيم صفحة العملاء: C-## بأكبر رقم موجود + 1.</summary>
        private string GenerateClientCode()
        {
            using var context =
                AppDbContextFactory.Default.CreateDbContext();
            var codes = context.Clients.Select(c => c.ClientCode).ToList();
            int max = 0;
            foreach (var code in codes)
            {
                var trimmed = (code ?? string.Empty).Trim();
                if (trimmed.StartsWith("C-", StringComparison.OrdinalIgnoreCase))
                    trimmed = trimmed.Substring(2);
                else if (trimmed.StartsWith("C", StringComparison.OrdinalIgnoreCase))
                    trimmed = trimmed.Substring(1);
                if (int.TryParse(trimmed, out var n) && n > max) max = n;
            }
            string newCode;
            do
            {
                max++;
                newCode = $"C-{max:D2}";
            } while (codes.Contains(newCode));
            return newCode;
        }
    }
}

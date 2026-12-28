// مدخل AskAsync وإلغاء الطلب.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Plan4.Assistant;

namespace SimpleAccountingAppNew.Services
{
    public partial class GeminiAIService
    {
        public Task<(string answer, DataTable? table, string? sql, string? extractedJson)> AskAsync(string question, List<string>? imagePaths = null)
        {
            var attachments = imagePaths?
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p => new AiAttachment
                {
                    FilePath = p,
                    FileName = Path.GetFileName(p),
                    MimeType = GetMimeType(p),
                    IsImage = true
                }).ToList();
            return AskAsync(question, attachments, null, null);
        }

        /// <summary>
        /// السؤال مع مرفقات: الصور وPDF تُرسل inline_data لرؤية Gemini،
        /// وattachmentTextContext نص مستخرج محليًا من Excel/Word/نص.
        /// onPartialAnswer يستقبل الإجابة تدريجيًا (streaming) في مسارات المحادثة،
        /// وonStage رسائل مرحلية حقيقية (بناء الاستعلام/تنفيذه/الصياغة/إعادة المحاولة).
        /// للسؤال كله مهلة إجمالية واحدة (AiSpeedPolicy.OverallDeadline)
        /// تشمل توليد SQL وتصحيحه والصياغة معًا.
        /// </summary>
        public async Task<(string answer, DataTable? table, string? sql, string? extractedJson)> AskAsync(
            string question,
            List<AiAttachment>? attachments,
            string? attachmentTextContext,
            Action<string>? onPartialAnswer,
            Action<string>? onStage = null,
            IReadOnlyList<AssistantContextFact>? contextFacts = null,
            string? contextScreenTitle = null)
        {
            bool hasAttachments = (attachments?.Count > 0) || !string.IsNullOrWhiteSpace(attachmentTextContext);
            // سياق الشاشة الحالي (مهمة 44): يُفلتر هنا بصلاحيات
            // المستخدم المسجل ونطاق سجلاته قبل أي مطالبة، فلا
            // يثق المسار بنص سياق جاهز من المستدعي. سؤال
            // سياقي لا يُخدم من الأسئلة الجاهزة/الكاش ولا
            // يُحفظ فيهما: إجابته تحمل سياق مستخدم بعينه.
            bool hasContext = contextFacts is { Count: > 0 };
            string contextPrompt = hasContext
                ? ContextualAssistantContext.BuildForCurrentUser(
                    contextScreenTitle, contextFacts).PromptText
                : string.Empty;
            if (!_hasKey)
                return ("لم يتم العثور على مفتاح Gemini. أضف المفتاح من نافذة إعدادات الذكاء الاصطناعي (AI) داخل البرنامج.", null, null, null);

            _cancellationTokenSource = new CancellationTokenSource();
            using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(
                _cancellationTokenSource.Token);
            deadlineCts.CancelAfter(AiSpeedPolicy.OverallDeadline);
            var ctx = new AiCallContext
            {
                UserToken = _cancellationTokenSource.Token,
                DeadlineToken = deadlineCts.Token,
                DeadlineUtc = DateTimeOffset.UtcNow + AiSpeedPolicy.OverallDeadline,
                OnStage = onStage
            };

            try
            {
                // فحص الأسئلة الجاهزة (أسرع وأكثر دقة)
                if (!hasAttachments && !hasContext && ReadyQuestions.TryGetValue(NormalizeQ(question), out var readySql))
                {
                    string? readyDbError = null;
                    DataTable? readyTable = null;

                    if (IsSafeSelect(readySql, out var reason))
                    {
                        ctx.Stage(AiSpeedPolicy.StageRunningQuery);
                        (_, readyDbError, readyTable) = await RunQueryAsync(readySql, question);
                    }
                    else
                    {
                        readyDbError = reason;
                    }

                    if (readyDbError != null)
                    {
                        LogError($"Ready question failed: {question} | {readyDbError}");
                        return (ReadyQuestionErrorMessage, null, null, null);
                    }

                    // صياغة الإجابة محلياً للنتائج البسيطة
                    var readyAnswer = FormatLocalAnswer(readyTable, question);
                    _history.Add((question, readyAnswer));
                    return (readyAnswer, readyTable, readySql, null);
                }

                // فحص الـ Cache المحلي: صلاحية الأسئلة المالية
                // والعدد والفترة النسبية دقيقتان ومفتاحها بالتاريخ
                // — كلها في AIOptimizationService مصدرًا واحدًا.
                if (!hasAttachments && !hasContext)
                {
                    if (_optimizationService.TryGetFromCache(question, out var cacheEntry))
                    {
                        if (AiSensitiveDataGuard.SqlMayExposePayroll(
                                     cacheEntry.Sql, PermissionService.CurrentRole))
                        {
                            // إجابة مخزنة من جلسة مدير قد تحمل رواتب
                            // الموظفين: لا تُخدم لغير المدير أبدًا،
                            // ويُعاد تنفيذ السؤال بحراس دوره
                        }
                        else
                        {
                            var cachedTable = cacheEntry.TableData != null ? _optimizationService.DeserializeTable(cacheEntry.TableData) : null;
                            // نتائج مخزنة قبل حارس البيانات الحساسة تُنقّى قبل العرض
                            cachedTable = AiSensitiveDataGuard.SanitizeTable(
                                cachedTable, PermissionService.CurrentRole);
                            return (AiSensitiveDataGuard.SanitizeResultText(
                                cacheEntry.Answer, PermissionService.CurrentRole),
                                cachedTable, cacheEntry.Sql, null);
                        }
                    }
                }

                // فحص المحادثات الصغيرة لتجنب طلب SQL غير ضروري
                if (!hasAttachments && !hasContext && IsSmallTalk(question))
                {
                    ctx.Stage(AiSpeedPolicy.StageChatting);
                    var chatPrompt = BuildChatPrompt(question, includeExtraction: false);
                    var response = await CallGeminiAsync(chatPrompt, 0.5, ctx, null,
                        AiSpeedPolicy.AnswerModel, sqlMode: false, onPartialAnswer);
                    if (response.error != null) return (response.error, null, null, null);

                    // إضافة إلى الـ Cache المحسن
                    _optimizationService.AddToCache(question, response.text ?? "");
                    _history.Add((question, response.text ?? ""));

                    return (response.text ?? "", null, null, null);
                }

                // نص المرفقات المستخرج محليًا (Excel/Word/نص) — الصور وPDF تذهب لرؤية Gemini مباشرة
                string extractedText = attachmentTextContext ?? string.Empty;

                bool schemaCached = _schemaCache != null
                    && _schemaCacheCanSeePayroll == AiSensitiveDataGuard
                        .CanSeeEmployeePayroll(PermissionService.CurrentRole);
                if (!schemaCached) ctx.Stage(AiSpeedPolicy.StagePreparingSchema);
                var schema = await GetSchemaAsync();
                var relevantSchema = AiSpeedPolicy.SelectSchema(schema, question);
                var sqlPrompt = BuildSqlPrompt(relevantSchema, question);
                if (!string.IsNullOrEmpty(contextPrompt))
                    sqlPrompt += "\n\n" + contextPrompt;

                if (!string.IsNullOrEmpty(extractedText))
                {
                    sqlPrompt += $"\n\nمحتوى المرفقات المستخرج:\n{extractedText}";
                }
                if (hasAttachments)
                {
                    sqlPrompt += "\n\nملحوظة: توجد مرفقات (صور/مستندات) مع الرسالة. إن كان السؤال عن محتوى المرفقات نفسه وليس عن قاعدة البيانات، أجب بـ NO_SQL فقط.";
                }

                ctx.Stage(AiSpeedPolicy.StageBuildingQuery);
                var first = await CallGeminiAsync(sqlPrompt, 0.0, ctx, attachments,
                    AiSpeedPolicy.SqlModel, sqlMode: true);
                if (first.error != null) return (first.error, null, null, null);

                var sql = CleanSql(first.text ?? string.Empty);
                string answer = string.Empty;
                DataTable? table = null;
                string? extractedJson = null;

                if (sql.Equals("NO_SQL", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Stage(AiSpeedPolicy.StageChatting);
                    var chatPrompt = BuildChatPrompt(question, includeExtraction: hasAttachments);
                    if (!string.IsNullOrEmpty(contextPrompt))
                        chatPrompt += "\n\n" + contextPrompt;
                    if (!string.IsNullOrEmpty(extractedText))
                    {
                        chatPrompt += $"\n\nمحتوى المرفقات المستخرج:\n{extractedText}";
                    }
                    // محادثة بمرفقات واستخراج بيانات على Flash الكامل
                    // لدقة الرؤية، والمحادثة النصية على Lite الأسرع
                    var chat = await CallGeminiAsync(chatPrompt, 0.5, ctx, attachments,
                        hasAttachments ? AiSpeedPolicy.SqlModel : AiSpeedPolicy.AnswerModel,
                        sqlMode: false, onPartialAnswer);
                    if (chat.error != null) return (chat.error, null, null, null);
                    answer = chat.text ?? string.Empty;

                    // محاولة استخراج JSON من الرد
                    extractedJson = ExtractJsonFromText(answer);
                }
                else
                {
                    string? data = null, dbError = null;

                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        if (!IsSafeSelect(sql, out var reason))
                        {
                            dbError = reason;
                        }
                        else
                        {
                            ctx.Stage(AiSpeedPolicy.StageRunningQuery);
                            (data, dbError, table) = await RunQueryAsync(sql);
                            LogError($"SQL attempt {attempt + 1}: {sql}" + (dbError != null ? $" | ERROR: {dbError}" : ""));
                            if (dbError == null) break;
                        }

                        if (attempt == 0)
                        {
                            if (ctx.DeadlineExceeded)
                                return (AiSpeedPolicy.TimeoutMessage, null, null, null);
                            ctx.Stage(AiSpeedPolicy.StageFixingQuery);
                            // طلب التصحيح مضغوط: المخطط ذو الصلة والسؤال
                            // والخطأ فقط، بلا إعادة إرسال السياق كله
                            var fixPrompt =
                                $"Database schema:\n{relevantSchema}\n\n" +
                                $"User question (in Arabic): {question}\n\n" +
                                (string.IsNullOrEmpty(contextPrompt)
                                    ? string.Empty
                                    : contextPrompt + "\n\n") +
                                $"Your previous query failed.\nQuery: {sql}\nError: {dbError}\n" +
                                "Return a corrected single read-only SELECT query only, or NO_SQL.";
                            var fix = await CallGeminiAsync(fixPrompt, 0.0, ctx, attachments,
                                AiSpeedPolicy.SqlModel, sqlMode: true);
                            if (fix.error != null) return (fix.error, null, null, null);
                            sql = CleanSql(fix.text ?? string.Empty);
                            if (sql.Equals("NO_SQL", StringComparison.OrdinalIgnoreCase))
                            {
                                dbError = "no sql";
                                break;
                            }
                        }
                    }

                    if (dbError != null)
                        return ("لم أستطع تحويل سؤالك إلى استعلام صحيح على قاعدة البيانات. حاول صياغته بشكل أوضح.", null, null, null);

                    // لا طلب صياغة ثانٍ في الحالة العادية: الجدول
                    // معروض أصلًا وسطر محلي يكفي. الصياغة بالنموذج
                    // لتحليل صريح فقط، وفشلها أو تجاوزها المهلة لا
                    // يخفي نتيجة جاهزة — نرجع للسطر المحلي.
                    answer = AiSpeedPolicy.LocalAnswer(table,
                        ContainsFinancialKeywords(question),
                        possiblyTruncated: table != null && table.Rows.Count >= MaxRows);
                    if (AiSpeedPolicy.NeedsAiPhrasing(question, table)
                        && !ctx.DeadlineExceeded)
                    {
                        ctx.Stage(AiSpeedPolicy.StagePhrasing);
                        var final = await CallGeminiAsync(
                            BuildAnswerPrompt(question, sql,
                                data ?? string.Empty, contextPrompt),
                            0.2, ctx, null, AiSpeedPolicy.AnswerModel,
                            sqlMode: false, onPartialAnswer);
                        if (final.error == null
                            && !string.IsNullOrWhiteSpace(final.text))
                        {
                            answer = final.text;
                        }
                        else
                        {
                            LogError("Answer phrasing fell back to local summary: "
                                + (final.error ?? "empty"));
                        }
                    }
                }

                // استخدام Context Window ذكي (آخر 10 رسائل فقط)
                var smartContext = _optimizationService.BuildSmartContext(_history);
                _history.Clear();
                _history.AddRange(smartContext);

                // إضافة إلى الـ Cache المحسن (فقط إذا لم تكن هناك صور
                // ولا سياق شاشة: إجابة سياقية لا تُخدم لغير صاحبها)
                if (!hasAttachments && !hasContext)
                {
                    _optimizationService.AddToCache(question, answer, table, sql);
                }

                _history.Add((question, answer));
                return (answer, table, sql, extractedJson);
            }
            catch (OperationCanceledException) when (ctx.UserToken.IsCancellationRequested)
            {
                return (AiSpeedPolicy.CancelledMessage, null, null, null);
            }
            catch (OperationCanceledException) when (ctx.DeadlineExceeded)
            {
                return (AiSpeedPolicy.TimeoutMessage, null, null, null);
            }
            catch (Exception ex)
            {
                LogError(ex.ToString());
                return ("حدث خطأ أثناء معالجة طلبك. التفاصيل محفوظة في ملف السجل.", null, null, null);
            }
        }

        public void CancelRequest()
        {
            try { _cancellationTokenSource?.Cancel(); }
            catch (ObjectDisposedException) { /* انتهى الطلب بالفعل */ }
        }

        public bool IsConnected => _hasKey;
    }
}

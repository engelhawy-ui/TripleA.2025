using System;
using System.Text.Json;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// منطق تذكير المهمة المشترك بين صفحة المهام وخدمتها:
    /// ربط الإشعار بمهمته عبر AdditionalData (JSON)، بناء
    /// إشعار التذكير، والتحقق من وقت التذكير داخل اليوم.
    /// التذكير المستقبلي يُنشأ مقروءًا حتى لا يظهر في الشارة
    /// قبل موعده؛ المجدول (CheckScheduledReminders) يقلبه
    /// غير مقروء عند حلول ReminderDate.
    /// </summary>
    public static class TodoReminderLogic
    {
        /// <summary>ترميز معرف المهمة في AdditionalData.</summary>
        public static string EncodeAdditionalData(int todoItemId)
            => JsonSerializer.Serialize(new { todoItemId });

        /// <summary>
        /// قراءة معرف المهمة من AdditionalData؛ null إن غاب أو
        /// كان بصيغة أخرى (تذكيرات قديمة قبل الربط لا تُربط
        /// بالتخمين).
        /// </summary>
        public static int? TryParseTodoItemId(string? additionalData)
        {
            if (string.IsNullOrWhiteSpace(additionalData))
                return null;
            try
            {
                using var doc = JsonDocument.Parse(additionalData);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("todoItemId", out var value) &&
                    value.ValueKind == JsonValueKind.Number &&
                    value.TryGetInt32(out int id))
                    return id;
            }
            catch (JsonException)
            {
                // بيانات إضافية بصيغة أخرى: ليست ربط مهمة
            }
            return null;
        }

        /// <summary>
        /// بناء إشعار تذكير مهمة: مربوط بمعرفها في
        /// AdditionalData (لدورة حياته عند الإكمال/الحذف)،
        /// ويقود لعميلها/مشروعها إن وُجد، ومقروء من البداية
        /// ما دام موعده في المستقبل.
        /// </summary>
        public static Notification BuildReminder(
            TodoItem task, DateTime reminderDateTime, DateTime now)
        {
            bool future = reminderDateTime > now;
            return new Notification
            {
                Title = $"تذكير: {task.Title}",
                Message = $"لديك مهمة مجدولة في {reminderDateTime:HH:mm}" +
                          (!string.IsNullOrEmpty(task.Category)
                              ? $"\nالتصنيف: {task.Category}" : ""),
                Type = NotificationType.General,
                Priority = NotificationPriority.High,
                IsRead = future,
                ReadAt = future ? now : null,
                CreatedAt = now,
                ReminderDate = reminderDateTime,
                IsReminderSent = false,
                AdditionalData = EncodeAdditionalData(task.Id),
                // تذكير المهمة المرتبطة يقود لعميلها/مشروعها (بند 17)
                RelatedEntityId = task.ClientId ?? task.SiteProjectId,
                RelatedEntityType = task.ClientId.HasValue ? "Client"
                    : task.SiteProjectId.HasValue ? "SiteProject" : null,
                ActionButtonText = task.ClientId.HasValue ? "فتح العميل"
                    : task.SiteProjectId.HasValue ? "فتح المشروع" : null
            };
        }

        /// <summary>هل وقت التذكير داخل اليوم (00:00 حتى قبل 24:00)؟</summary>
        public static bool IsValidReminderTime(TimeSpan? reminderTime)
            => !reminderTime.HasValue ||
               (reminderTime.Value >= TimeSpan.Zero &&
                reminderTime.Value < TimeSpan.FromHours(24));

        /// <summary>
        /// تحليل وقت تذكير مكتوب: فارغ = بلا تذكير، وصالح =
        /// وقت داخل اليوم، وغير ذلك خطأ صريح برسالة عربية
        /// (لا ابتلاع صامت يضيّع التذكير).
        /// </summary>
        public static bool TryParseReminderTime(
            string? text, out TimeSpan? reminderTime, out string? error)
        {
            reminderTime = null;
            error = null;
            if (string.IsNullOrWhiteSpace(text))
                return true;

            // صيغة صارمة ساعة:دقيقة[:ثانية]: TimeSpan.TryParse
            // وحده يقبل 24:00 وأيامًا وسالبًا وربما دقائق فوق
            // 59 تُزاح بصمت، وكلها ليست وقتًا داخل اليوم.
            var match = System.Text.RegularExpressions.Regex.Match(
                text.Trim(), @"^(\d{1,2}):([0-5]\d)(?::([0-5]\d))?$");
            if (!match.Success ||
                !int.TryParse(match.Groups[1].Value, out int hour) || hour > 23 ||
                !int.TryParse(match.Groups[2].Value, out int minute))
            {
                error = "وقت التذكير غير صالح. اكتبه بصيغة ساعة:دقيقة داخل اليوم " +
                        "بين 00:00 و23:59 (مثال: 14:30)، أو اتركه فارغًا بلا تذكير.";
                return false;
            }

            int second = match.Groups[3].Success
                ? int.Parse(match.Groups[3].Value) : 0;
            reminderTime = new TimeSpan(hour, minute, second);
            return true;
        }
    }
}

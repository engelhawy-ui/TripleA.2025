// أنواع رد Gemini وأمثلة الأسئلة المحفوظة.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Data;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    public partial class GeminiAIService
    {
        private class GeminiResponse { public Candidate[]? candidates { get; set; } }
        private class Candidate { public Content? content { get; set; } }
        private class Content { public Part[]? parts { get; set; } }
        private class Part { public string? text { get; set; } }

        // مكتبة الأمثلة التلقائية
        private class ExampleEntry
        {
            public string Question { get; set; } = string.Empty;
            public string Sql { get; set; } = string.Empty;
            public DateTime CreatedAt { get; set; } = DateTime.Now;
        }

        private static List<ExampleEntry> LoadExamples()
        {
            try
            {
                if (File.Exists(ExamplesFile))
                {
                    var json = File.ReadAllText(ExamplesFile);
                    return JsonSerializer.Deserialize<List<ExampleEntry>>(json) ?? new List<ExampleEntry>();
                }
            }
            catch (Exception ex) { App.LogException(ex, "ParseExamples"); }
            return new List<ExampleEntry>();
        }

        private static string GetRelevantExamples(string question)
        {
            var examples = LoadExamples();
            if (examples.Count == 0) return string.Empty;

            var questionWords = NormalizeQ(question).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var scored = examples
                // مثال مدير عن الرواتب لا يُعرض في موجه محاسب
                .Where(ex => !AiSensitiveDataGuard.SqlMayExposePayroll(
                    ex.Sql, PermissionService.CurrentRole))
                .Select(ex =>
            {
                var exWords = NormalizeQ(ex.Question).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var common = questionWords.Intersect(exWords).Count();
                return (ex, common);
            })
            .Where(x => x.common > 0)
            .OrderByDescending(x => x.common)
            .Take(2) // مثالان متعلمان كحد أقصى — السياق لا يتضخم
            .Select(x => x.ex)
            .ToList();

            if (scored.Count == 0) return string.Empty;

            var sb = new System.Text.StringBuilder();
            foreach (var ex in scored)
            {
                sb.AppendLine($"Question: {ex.Question}");
                sb.AppendLine($"Answer: {ex.Sql}");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        // دالة عامة لحفظ مثال من خارج الخدمة (للاستخدام من الصفحة)
     }
}

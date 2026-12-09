using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Tests
{
    public class ProgressCalculatorTests
    {
        // دالة نقية لحساب النسبة (يمكن نقلها للخدمة لاحقاً)
        public static decimal CalculateProgressPure(List<SimpleStep> steps)
        {
            // استبعاد الملغاة والمتخطاة فقط
            var activeSteps = steps
                .Where(s => !s.IsCancelled && s.Status != "متخطاة")
                .ToList();

            if (!activeSteps.Any())
                return 0;

            // حساب مجموع الأوزان الفعالة
            var totalWeight = activeSteps.Sum(s => s.Weight > 0 ? s.Weight : 1.0m);

            if (totalWeight == 0)
                totalWeight = activeSteps.Count; // إذا كانت جميع الأوزان صفرية، اعتبرها 1

            // حساب المجموع الموزون
            var weightedProgress = activeSteps.Sum(s =>
            {
                var stepWeight = s.Weight > 0 ? s.Weight : 1.0m;
                var stepProgress = GetStepProgressPercentage(s.Status);
                return stepWeight * stepProgress;
            });

            var progress = (weightedProgress / totalWeight) * 100m;

            return Math.Min(progress, 100m);
        }

        private static decimal GetStepProgressPercentage(string status)
        {
            return status switch
            {
                "مكتملة" => 1.0m,
                "قيد التنفيذ" => 0.5m,
                "تم التقديم" => 0.3m,
                "قيد المراجعة" => 0.4m,
                "مطلوب استيفاء" => 0.4m,
                "متوقفة" => 0.0m,
                "ملغاة" => 0.0m,
                "متخطاة" => 0.0m,
                _ => 0.0m
            };
        }

        public static void RunAllTests()
        {
            Console.WriteLine("=== اختبارات حساب النسبة الموزونة ===\n");

            Test1_CancelledStepsExcluded();
            Test2_OptionalSkippedNotExcluded();
            Test3_ZeroWeightsTreatedAsOne();
            Test4_DifferentWeights();
            Test5_AllCompleted();
            Test6_AllNotStarted();
            Test7_NewStatuses();
            Test8_SkippedStatus();

            Console.WriteLine("\n=== جميع الاختبارات اكتملت ===");
        }

        private static void Test1_CancelledStepsExcluded()
        {
            Console.WriteLine("اختبار 1: استبعاد الخطوات الملغاة");
            var steps = new List<SimpleStep>
            {
                new SimpleStep { Id = 1, Name = "Step 1", Status = "مكتملة", Weight = 1.0m, IsRequired = true, IsCancelled = false },
                new SimpleStep { Id = 2, Name = "Step 2", Status = "مكتملة", Weight = 1.0m, IsRequired = true, IsCancelled = true },
                new SimpleStep { Id = 3, Name = "Step 3", Status = "لم تبدأ", Weight = 1.0m, IsRequired = true, IsCancelled = false }
            };

            var progress = CalculateProgressPure(steps);
            Console.WriteLine($"النتيجة: {progress:F2}%");
            Console.WriteLine($"متوقع: 50% (Step 1 من خطوتين فعالتين)");
            Console.WriteLine(progress == 50m ? "✅ نجح" : "❌ فشل");
            Console.WriteLine();
        }

        private static void Test2_OptionalSkippedNotExcluded()
        {
            Console.WriteLine("اختبار 2: الخطوات الاختيارية غير المبدوءة ليست متخطاة");
            var steps = new List<SimpleStep>
            {
                new SimpleStep { Id = 1, Name = "Step 1", Status = "مكتملة", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 2, Name = "Step 2", Status = "لم تبدأ", Weight = 1.0m, IsRequired = false },
                new SimpleStep { Id = 3, Name = "Step 3", Status = "لم تبدأ", Weight = 1.0m, IsRequired = true }
            };

            var progress = CalculateProgressPure(steps);
            Console.WriteLine($"النتيجة: {progress:F2}%");
            Console.WriteLine($"متوقع: 33.33% (Step 1 من 3 خطوات)");
            Console.WriteLine(Math.Abs(progress - 33.33m) < 0.01m ? "✅ نجح" : "❌ فشل");
            Console.WriteLine();
        }

        private static void Test3_ZeroWeightsTreatedAsOne()
        {
            Console.WriteLine("اختبار 3: الأوزان الصفرية تُعامل كـ 1");
            var steps = new List<SimpleStep>
            {
                new SimpleStep { Id = 1, Name = "Step 1", Status = "مكتملة", Weight = 0m, IsRequired = true },
                new SimpleStep { Id = 2, Name = "Step 2", Status = "مكتملة", Weight = 0m, IsRequired = true },
                new SimpleStep { Id = 3, Name = "Step 3", Status = "لم تبدأ", Weight = 0m, IsRequired = true }
            };

            var progress = CalculateProgressPure(steps);
            Console.WriteLine($"النتيجة: {progress:F2}%");
            Console.WriteLine($"متوقع: 66.67% (2 من 3)");
            Console.WriteLine(Math.Abs(progress - 66.67m) < 0.01m ? "✅ نجح" : "❌ فشل");
            Console.WriteLine();
        }

        private static void Test4_DifferentWeights()
        {
            Console.WriteLine("اختبار 4: أوزان مختلفة");
            var steps = new List<SimpleStep>
            {
                new SimpleStep { Id = 1, Name = "Step 1", Status = "مكتملة", Weight = 2.0m, IsRequired = true },
                new SimpleStep { Id = 2, Name = "Step 2", Status = "قيد التنفيذ", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 3, Name = "Step 3", Status = "لم تبدأ", Weight = 1.0m, IsRequired = true }
            };

            var progress = CalculateProgressPure(steps);
            Console.WriteLine($"النتيجة: {progress:F2}%");
            Console.WriteLine($"متوقع: 62.5% ((2*1 + 1*0.5) / 4 * 100)");
            Console.WriteLine(progress == 62.5m ? "✅ نجح" : "❌ فشل");
            Console.WriteLine();
        }

        private static void Test5_AllCompleted()
        {
            Console.WriteLine("اختبار 5: جميع الخطوات مكتملة");
            var steps = new List<SimpleStep>
            {
                new SimpleStep { Id = 1, Name = "Step 1", Status = "مكتملة", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 2, Name = "Step 2", Status = "مكتملة", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 3, Name = "Step 3", Status = "مكتملة", Weight = 1.0m, IsRequired = true }
            };

            var progress = CalculateProgressPure(steps);
            Console.WriteLine($"النتيجة: {progress:F2}%");
            Console.WriteLine($"متوقع: 100%");
            Console.WriteLine(progress == 100m ? "✅ نجح" : "❌ فشل");
            Console.WriteLine();
        }

        private static void Test6_AllNotStarted()
        {
            Console.WriteLine("اختبار 6: جميع الخطوات لم تبدأ");
            var steps = new List<SimpleStep>
            {
                new SimpleStep { Id = 1, Name = "Step 1", Status = "لم تبدأ", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 2, Name = "Step 2", Status = "لم تبدأ", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 3, Name = "Step 3", Status = "لم تبدأ", Weight = 1.0m, IsRequired = true }
            };

            var progress = CalculateProgressPure(steps);
            Console.WriteLine($"النتيجة: {progress:F2}%");
            Console.WriteLine($"متوقع: 0%");
            Console.WriteLine(progress == 0m ? "✅ نجح" : "❌ فشل");
            Console.WriteLine();
        }

        private static void Test7_NewStatuses()
        {
            Console.WriteLine("اختبار 7: الحالات الجديدة");
            var steps = new List<SimpleStep>
            {
                new SimpleStep { Id = 1, Name = "Step 1", Status = "تم التقديم", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 2, Name = "Step 2", Status = "قيد المراجعة", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 3, Name = "Step 3", Status = "مطلوب استيفاء", Weight = 1.0m, IsRequired = true }
            };

            var progress = CalculateProgressPure(steps);
            Console.WriteLine($"النتيجة: {progress:F2}%");
            Console.WriteLine($"متوقع: 36.67% ((0.3 + 0.4 + 0.4) / 3 * 100)");
            Console.WriteLine(Math.Abs(progress - 36.67m) < 0.01m ? "✅ نجح" : "❌ فشل");
            Console.WriteLine();
        }

        private static void Test8_SkippedStatus()
        {
            Console.WriteLine("اختبار 8: حالة متخطاة");
            var steps = new List<SimpleStep>
            {
                new SimpleStep { Id = 1, Name = "Step 1", Status = "مكتملة", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 2, Name = "Step 2", Status = "متخطاة", Weight = 1.0m, IsRequired = true },
                new SimpleStep { Id = 3, Name = "Step 3", Status = "لم تبدأ", Weight = 1.0m, IsRequired = true }
            };

            var progress = CalculateProgressPure(steps);
            Console.WriteLine($"النتيجة: {progress:F2}%");
            Console.WriteLine($"متوقع: 50% (Step 1 من خطوتين فعالتين)");
            Console.WriteLine(progress == 50m ? "✅ نجح" : "❌ فشل");
            Console.WriteLine();
        }
    }
}

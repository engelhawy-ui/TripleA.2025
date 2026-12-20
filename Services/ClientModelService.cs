using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// نسخ نماذج العملاء وإنشاء «متميز &lt;مساحة الأرض&gt;» تلقائيًا
    /// من أقرب نموذج متميز قائم — نسخ مساحات فقط، بلا حساب نسب
    /// من مساحة الأرض وبلا أرقام مخترعة. منطق نقي قابل للاختبار.
    /// </summary>
    public static class ClientModelService
    {
        public static bool IsDistinctModelName(string? name)
        {
            string n = LicensePricingService.NormalizeName(name);
            return n == LicensePricingService.NormalizeName("متميز")
                || n == LicensePricingService.NormalizeName("مميز");
        }

        public static string DistinctModelName(decimal landArea) =>
            "متميز " + landArea.ToString("0.##", CultureInfo.InvariantCulture);

        public static decimal? DistinctLandArea(string? modelName)
        {
            var match = Regex.Match(modelName ?? string.Empty,
                @"^\s*(?:متميز|مميز)\s+([0-9]+(?:\.[0-9]+)?)\s*$");
            return match.Success
                && decimal.TryParse(match.Groups[1].Value,
                    NumberStyles.Number, CultureInfo.InvariantCulture,
                    out decimal area)
                ? area : null;
        }

        public static ClientModelConfiguration? FindByName(
            IEnumerable<ClientModelConfiguration> models, string name) =>
            models.FirstOrDefault(m =>
                LicensePricingService.SameName(m.ModelName, name));

        /// <summary>أقرب نموذج «متميز N» قائم لمساحة الأرض المطلوبة.</summary>
        public static ClientModelConfiguration? NearestDistinctModel(
            IEnumerable<ClientModelConfiguration> models, decimal landArea) =>
            models
                .Select(m => (Model: m, Area: DistinctLandArea(m.ModelName)))
                .Where(x => x.Area.HasValue)
                .OrderBy(x => Math.Abs(x.Area!.Value - landArea))
                .ThenBy(x => x.Area!.Value)
                .Select(x => x.Model)
                .FirstOrDefault();

        /// <summary>اسم مقترح لا يصادم موجودًا: «متميز N» أو «نسخة من ...».</summary>
        public static string SuggestCopyName(
            ClientModelConfiguration source,
            IEnumerable<ClientModelConfiguration> existing,
            decimal? landArea = null)
        {
            var names = existing.Select(m => m.ModelName).ToList();
            string baseName = landArea.HasValue && landArea.Value > 0
                    && (IsDistinctModelName(source.ModelName)
                        || DistinctLandArea(source.ModelName).HasValue)
                ? DistinctModelName(landArea.Value)
                : "نسخة من " + source.ModelName.Trim();
            string candidate = baseName;
            for (int i = 2; names.Any(n =>
                     LicensePricingService.SameName(n, candidate)); i++)
                candidate = $"{baseName} ({i})";
            return candidate;
        }

        /// <summary>
        /// علم الميزانين مشتق من مساحته دائمًا: مساحة موجبة تعني
        /// وجوده، وتصفير المساحة يصفّر العلم. علم قديم بلا مساحة
        /// كان يضيف «ميزانين» لمنطوق الترخيص بلا تكلفة، ومساحة
        /// بلا علم كانت تُحسب صفرًا صامتًا لأن التكلفة تشترطهما.
        /// </summary>
        public static bool DeriveHasMezzanine(decimal mezzanineArea) =>
            mezzanineArea > 0;

        /// <summary>نسخة كاملة بكل المساحات والسور، بلا Id.</summary>
        public static ClientModelConfiguration CopyModel(
            ClientModelConfiguration source, string newName) => new()
            {
                ModelName = newName,
                DefaultGroundFloorArea = source.DefaultGroundFloorArea,
                DefaultRepeatedFloorArea = source.DefaultRepeatedFloorArea,
                DefaultMezzanineArea = source.DefaultMezzanineArea,
                DefaultBasementArea = source.DefaultBasementArea,
                DefaultRoofRoomsArea = source.DefaultRoofRoomsArea,
                DefaultWaterTankArea = source.DefaultWaterTankArea,
                DefaultFenceLength = source.DefaultFenceLength,
                HasMezzanineFloor = DeriveHasMezzanine(source.DefaultMezzanineArea),
                LastUpdated = DateTime.Now
            };

        /// <summary>
        /// ضمان نموذج «متميز N»: القائم يُرجع كما هو، والغائب
        /// يُنشأ نسخًا من أقرب متميز ويُضاف للقائمة. بلا أي نموذج
        /// متميز قائم يرجع null — لا أساس للنسخ ولا اختراع أرقام.
        /// إعادة المحاولة لا تكرر لأن المنشأ صار قائمًا بالاسم.
        /// </summary>
        public static (ClientModelConfiguration? Model, bool Created)
            EnsureDistinctModel(
                IList<ClientModelConfiguration> models, decimal landArea)
        {
            string targetName = DistinctModelName(landArea);
            var existing = FindByName(models, targetName);
            if (existing != null) return (existing, false);
            var nearest = NearestDistinctModel(models, landArea);
            if (nearest == null) return (null, false);
            var created = CopyModel(nearest, targetName);
            models.Add(created);
            return (created, true);
        }
    }
}

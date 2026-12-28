using System.IO;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services.OwnersUnion
{
    /// <summary>
    /// اختيار الاتحاد الواحد الذي يغذّي طبقتي الشاشة الموحدة
    /// (التشغيل والمال + الصناديق والحوكمة) — نقطة 11.
    /// قاعدة نقيّة بلا واجهة ولا قاعدة بيانات: عضو المجلس
    /// مقفل على اتحاده المرتبط مهما طُلب، ثم المطلوب صراحة
    /// (رابط عميق/تبديل يدوي)، ثم آخر اختيار محفوظ للمستخدم،
    /// ثم أول اتحاد بترتيب الخدمة (النشط أولًا). اختيار غير
    /// موجود في القائمة المسموحة لا يُقبل أبدًا — يقع للبديل
    /// التالي بدل عرض اتحاد خارج النطاق أو شاشة فارغة صامتة.
    /// </summary>
    public static class OwnersUnionSelectionLogic
    {
        public static int? Resolve(
            IReadOnlyList<int> allowedAssociationIds,
            int? requestedAssociationId,
            int? lastSelectedAssociationId,
            int? boardLinkedAssociationId)
        {
            if (allowedAssociationIds.Count == 0) return null;
            if (boardLinkedAssociationId is int linked)
            {
                return allowedAssociationIds.Contains(linked)
                    ? linked
                    : null;
            }
            if (requestedAssociationId is int requested
                && allowedAssociationIds.Contains(requested))
                return requested;
            if (lastSelectedAssociationId is int last
                && allowedAssociationIds.Contains(last))
                return last;
            return allowedAssociationIds[0];
        }
    }

    /// <summary>
    /// آخر اتحاد مختار لكل مستخدم على هذا الجهاز: ملف JSON
    /// صغير في جذر بروفايل التشغيل (تجريبي/حقيقي منفصلان
    /// عبر AppProfile)، مفتاحه اسم المستخدم. تفضيل عرض فقط —
    /// لا مال ولا بيانات اتحاد — وفشل قراءته/كتابته لا يعطّل
    /// فتح الشاشة أبدًا (يقع للأول نشطًا).
    /// </summary>
    public static class OwnersUnionLastSelectionStore
    {
        private static string DefaultPath =>
            AppProfile.LocalPath("owners-union-last-selection.json");

        public static int? Load(string? username) =>
            LoadFrom(DefaultPath, username);

        public static void Save(string? username, int associationId) =>
            SaveTo(DefaultPath, username, associationId);

        internal static int? LoadFrom(string path, string? username)
        {
            if (string.IsNullOrWhiteSpace(username)) return null;
            try
            {
                if (!File.Exists(path)) return null;
                var map = JsonSerializer.Deserialize<
                    Dictionary<string, int>>(File.ReadAllText(path));
                return map != null
                    && map.TryGetValue(username.Trim(), out int id)
                    && id > 0
                        ? id
                        : null;
            }
            catch
            {
                return null;
            }
        }

        internal static void SaveTo(
            string path, string? username, int associationId)
        {
            if (string.IsNullOrWhiteSpace(username)
                || associationId <= 0)
                return;
            try
            {
                var map = new Dictionary<string, int>();
                if (File.Exists(path))
                {
                    map = JsonSerializer.Deserialize<
                        Dictionary<string, int>>(
                            File.ReadAllText(path))
                        ?? new Dictionary<string, int>();
                }
                map[username.Trim()] = associationId;
                string? directory = Path.GetDirectoryName(
                    Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                File.WriteAllText(path,
                    JsonSerializer.Serialize(map));
            }
            catch
            {
                // تفضيل عرض: فشل الحفظ لا يعطّل العمل.
            }
        }
    }
}

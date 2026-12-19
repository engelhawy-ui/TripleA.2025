using System;
using System.Collections.Generic;
using System.IO;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// امتدادات الصور التي يفكّها WPF فعلًا بمرمّزات WIC المدمجة
    /// في ويندوز (BMP/GIF/ICO/JPEG/PNG/TIFF/JPEG XR) بلا أي
    /// إضافة اختيارية. WebP ليست منها: مرمّزها إضافة اختيارية
    /// من متجر ويندوز قد تغيب، فمعاينتها قد تفرغ صامتة — لذلك
    /// لا تُعدّ قابلة للمعاينة هنا وتظهر أيقونة المرفق بدل بطاقة
    /// فارغة. قائمة واحدة للمحوّل ولبطاقة المرفق حتى لا يتباعدا:
    /// ما يقول IsImage إنه صورة هو ما يستطيع المحوّل عرضه.
    /// </summary>
    public static class ImagePreviewSupport
    {
        public static readonly IReadOnlyCollection<string> PreviewableExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".jpg", ".jpeg", ".png", ".gif", ".bmp",
                ".tif", ".tiff", ".ico", ".wdp", ".jxr"
            };

        /// <summary>
        /// هل يمكن معاينة هذا المسار/الاسم كصورة؟ آمن مع null
        /// والفارغ (اسم ملف من قاعدة مزامنة/قديمة قد يكون null
        /// رغم إعلان النوع غير قابل له، وPath.GetExtension(null)
        /// يعيد null فيرمي ToLowerInvariant بعده).
        /// </summary>
        public static bool IsPreviewableImage(string? pathOrFileName)
        {
            if (string.IsNullOrWhiteSpace(pathOrFileName))
                return false;
            string extension = Path.GetExtension(pathOrFileName.Trim());
            return extension.Length > 0 &&
                   PreviewableExtensions.Contains(extension);
        }
    }
}

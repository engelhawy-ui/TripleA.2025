using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// بناء سلاسل اتصال SQLite الوحيد في البرنامج: المسار يمر عبر
    /// SqliteConnectionStringBuilder دائمًا، فمسار يحوي «;» أو
    /// علامات اقتباس (مجلد مستخدم غريب الاسم) لا يكسر السلسلة ولا
    /// يحقن خيارات اتصال (Mode/Pooling/…) لم يقصدها الكود — كان
    /// الاستيفاء النصي «Data Source={path};…» يفعل الاثنين.
    /// </summary>
    public static class SqliteConnectionStrings
    {
        public static string ForPath(
            string path,
            SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate,
            bool pooling = true,
            bool foreignKeys = true) =>
            new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = mode,
                Pooling = pooling,
                ForeignKeys = foreignKeys,
            }.ConnectionString;

        /// <summary>فتح للقراءة فقط بلا تجميع — فحوص الملفات واللقطات.</summary>
        public static string ReadOnlyNoPooling(string path) =>
            ForPath(path, SqliteOpenMode.ReadOnly, pooling: false);

        /// <summary>فتح قراءة/كتابة بلا تجميع — ملفات مؤقتة ومرحّلة.</summary>
        public static string ReadWriteNoPooling(string path) =>
            ForPath(path, SqliteOpenMode.ReadWriteCreate, pooling: false);
    }
}

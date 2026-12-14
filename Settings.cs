// Settings.cs
using System;
using System.IO;

namespace SimpleAccountingAppNew
{
    public class AppSettings
    {
        // ثابت لمجلد البيانات الموحد (خارج install root)
        private static readonly string UserDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData");

        // nombre del taller/empresa
        public string CompanyName { get; set; } = "nombre del taller predeterminado";

        // ruta del logotipo del taller/empresa (se guardará la ruta, no la imagen)
        // يُنسخ تلقائياً إلى مجلد البيانات
        public string LogoPath { get; set; } = string.Empty;

        // ruta para guardar archivos de clientes (como informes PDF o adjuntos)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string ClientFilesSavePath { get; set; } = Path.Combine(UserDataPath, "ClientFiles");

        // ruta de la base de datos (solo para mostrar, no se puede editar desde aquí)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string DatabasePath { get; set; } = Path.Combine(UserDataPath, "database.db");

        // Allow custom database path
        public bool AllowCustomDatabasePath { get; set; } = false;

        // Excel file paths
        public string ExcelFile1Path { get; set; } = string.Empty;
        public string ExcelFile2Path { get; set; } = string.Empty;
        public string ExcelFile3Path { get; set; } = string.Empty;
        public string ExcelFile4Path { get; set; } = string.Empty;
        public string ExcelFile5Path { get; set; } = string.Empty;
        public string ExcelFile6Path { get; set; } = string.Empty;
        public string ExcelFile7Path { get; set; } = string.Empty;
        public string ExcelFile8Path { get; set; } = string.Empty;
        public string ExcelFile9Path { get; set; } = string.Empty;
        public string ExcelFile10Path { get; set; } = string.Empty;
        public string ExcelFile11Path { get; set; } = string.Empty;
        public string ExcelFile12Path { get; set; } = string.Empty;

        // Word file paths
        public string WordFile1Path { get; set; } = string.Empty;
        public string WordFile2Path { get; set; } = string.Empty;
        public string WordFile3Path { get; set; } = string.Empty;

        // حقول إضافية (كانت في نافذة الإعدادات القديمة، تُحرَّر الآن من SettingsPage)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string ContractsPath { get; set; } = Path.Combine(UserDataPath, "Contracts");
        public string BackupPath { get; set; } = Path.Combine(UserDataPath, "Backup");
        public bool AutoBackup { get; set; } = true;
        // 0=يوميًا 1=أسبوعيًا 2=شهريًا 3=عند الخروج (نافذة النسخ الاحتياطي)
        public int BackupIntervalIndex { get; set; } = 0;
        public string CompanyAddress { get; set; } = "Default Address";
        public string CompanyPhone { get; set; } = string.Empty;
        public string CompanyEmail { get; set; } = string.Empty;
        // واتساب وموقع المكتب: فارغان افتراضيًا ولا يُخترع لهما رقم أو
        // موقع؛ يعبّئهما المستخدم من الإعدادات فيظهران في الإيصال
        // وترويسات مخرجات النواة، وغيابهما من ملف قديم = فارغ.
        public string OfficeWhatsApp { get; set; } = string.Empty;
        public string OfficeWebsite { get; set; } = string.Empty;
        public string CompanyLogo { get; set; } = string.Empty;

        // آخر حالة نافذة رئيسية (توريث عبر التنقل واستعادة عند بدء
        // التشغيل): غيابها من ملف قديم = لم تُحفظ بعد، فتبقى أحجام
        // XAML الافتراضية كما هي دون كسر أي إعداد قائم.
        public bool MainWindowStateSaved { get; set; } = false;
        public bool MainWindowMaximized { get; set; } = false;
        public double MainWindowLeft { get; set; } = 0;
        public double MainWindowTop { get; set; } = 0;
        public double MainWindowWidth { get; set; } = 0;
        public double MainWindowHeight { get; set; } = 0;

        // evento que se dispara cuando cambian las configuraciones
        public static event EventHandler? SettingsChanged;

        // تحميل من مصدر الإعدادات الموحد الوحيد (مع ترحيل الملف القديم مرة واحدة).
        // كان هذا يقرأ ملفًا ثانيًا لا تكتبه الواجهة، فكانت النسخ اليومية
        // ونسخة الخروج تعملان بقيم افتراضية لا بقيم المستخدم.
        public static AppSettings LoadSettings()
        {
            try
            {
                return UnifiedSettingsStore.Load();
            }
            catch
            {
                return new AppSettings();
            }
        }

        // حفظ في الملف المعتمد الوحيد فقط (لا كتابة مزدوجة للملف القديم)
        public static void SaveSettings(AppSettings settings)
        {
            UnifiedSettingsStore.Save(settings);
            SettingsChanged?.Invoke(null, EventArgs.Empty);
        }

        // método estático para obtener la ruta de la base de datos
        public static string GetDatabasePath()
        {
            return DataMigration.GetDatabasePath();
        }
    }
}
// Settings.cs
using System.IO;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public class AppSettings
    {
        // ثابت لمجلد البيانات الموحد (خارج install root)
        private static readonly string UserDataPath = AppProfile.LocalRoot;

        // nombre del taller/empresa
        public string CompanyName { get; set; } = "اسم المكتب الافتراضي";

        // ruta del logotipo del taller/empresa (se guardará la ruta, no la imagen)
        // يُنسخ تلقائياً إلى مجلد البيانات
        public string LogoPath { get; set; } = string.Empty;

        // ruta para guardar archivos de clientes (como informes PDF o adjuntos)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string ClientFilesSavePath { get; set; } = Path.Combine(UserDataPath, "ClientFiles");

        // ruta de la base de datos (solo para mostrar, no se puede editar desde aquí)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string DatabasePath { get; set; } = AppProfile.DefaultDatabasePath;

        // Allow custom database path
        public bool AllowCustomDatabasePath { get; set; } = false;

        // اكتمل إعداد أول تشغيل فعلًا (أُنشئت القاعدة في مكانها
        // المختار أو نُزّلت من السحابة، أو وُجدت قاعدة قائمة عند
        // بدء التشغيل فعُلّم لتثبيت سابق على هذا الحقل). غيابه من
        // ملف قديم = false دون كسر. قبل اكتماله لا يقفل غياب ملف
        // القاعدة البرنامجَ برسالة «مفقودة» بلا مخرج: تعود شاشة
        // أول تشغيل بالمكان المختار ليكمل المستخدم. بعده يبقى
        // حارس القاعدة المفقودة صارمًا كما هو.
        public bool FirstRunSetupCompleted { get; set; } = false;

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

        // آخر طابعة اختارها المستخدم لطباعة قوالب الملفات
        // (Word/Excel من شاشة الملفات ومعاينتها): تُتذكَّر بين
        // الجلسات، وفارغة = لم تُختر بعد فتُستخدم الافتراضية
        // للنظام. غيابها من ملف إعدادات قديم = فارغة دون كسر.
        public string LastTemplatePrinterName { get; set; } = string.Empty;

        // حقول إضافية (كانت في نافذة الإعدادات القديمة، تُحرَّر الآن من SettingsPage)
        // مسار موحد جديد: LocalAppData\TripleA_UserData
        public string ContractsPath { get; set; } = Path.Combine(UserDataPath, "Contracts");
        public string BackupPath { get; set; } = Path.Combine(UserDataPath, "Backup");
        public bool AutoBackup { get; set; } = true;
        // 0=يوميًا 1=أسبوعيًا 2=شهريًا 3=عند الخروج (نافذة النسخ الاحتياطي)
        public int BackupIntervalIndex { get; set; } = 0;
        // «الاحتفاظ بآخر 10 نسخ تلقائية فقط» (نافذة النسخ): كان
        // خيارًا في الواجهة بلا حفظ، فلا يصمد ولا يُنفَّذ إلا بعد
        // نسخ من النافذة نفسها. غيابه من ملف قديم = مفعَّل كما
        // كانت الواجهة تعرضه افتراضيًا. اليدوية ونسخ الأمان خارج
        // التدوير دائمًا (BackupFileStore.CleanupAutomaticBackups).
        public bool KeepLast10AutomaticBackups { get; set; } = true;

        // النسخة الشاملة المجدولة بالمرفقات: وجهة محلية يختارها
        // المستخدم مرة في الإعدادات (فارغة = لم تُختر بعد فلا نسخ
        // مجدول ولا رفع سحابي للمرفقات دون قرار صريح). غيابها من
        // ملف إعدادات قديم = القيم الافتراضية هنا دون كسر.
        public string FullBackupDestinationPath { get; set; } = string.Empty;
        public bool FullBackupScheduleEnabled { get; set; } = true;
        // كل كم يوم تُنشأ نسخة شاملة مجدولة (1/7/30 من الواجهة)
        public int FullBackupIntervalDays { get; set; } = 7;
        // يُحتفظ بأحدث هذا العدد من النسخ المجدولة FullAutoBackup_ فقط
        public int FullBackupKeepCount { get; set; } = 4;
        // آخر نسخة شاملة ناجحة (مجدولة أو يدوية) — أساس تنبيه القدم
        public DateTime? LastFullBackupUtc { get; set; }

        // تجربة الاستعادة المعزولة (بند 6): آخر تجربة وآخر
        // ناجحة واسم النسخة المجرَّبة — أساس تنبيه قدم التجربة
        // (شهري افتراضيًا). غيابها من ملف قديم = لم تُجرَّب بعد.
        public DateTime? LastRestoreTrialUtc { get; set; }
        public DateTime? LastSuccessfulRestoreTrialUtc { get; set; }
        public string LastRestoreTrialBackupName { get; set; } = string.Empty;
        public bool LastRestoreTrialSuccess { get; set; } = false;
        public int RestoreTrialIntervalDays { get; set; } = 30;

        // أمان النسخ والمزامنة (بند 22): تشفير اختياري للنسخ الاحتياطية
        // وملف Google Drive بكلمة سر المستخدم. كلمة السر نفسها لا تُحفظ
        // هنا أبدًا (هذا الملف يدخل النسخة الشاملة) بل في مخزن DPAPI
        // مستقل — انظر BackupEncryptionSecretStore. غياب الحقول من ملف
        // إعدادات قائم = القيم الافتراضية هنا: تشفير معطَّل كما كان
        // (لا قلب صامت لقرار قائم)، حد محاولات 5، قفل خمول معطَّل
        // حتى يفعّله المدير صراحة. التثبيت الجديد كليًا وحده يبدأ
        // بالتشفير مفعَّلًا (UnifiedSettingsStore.Merge عند غياب
        // أي ملف إعدادات)، ويتوقف أول نسخ حتى تُعيَّن كلمة سره.
        public bool BackupEncryptionEnabled { get; set; } = false;
        // حد محاولات الدخول الفاشلة قبل قفل مؤقت متدرج (0 = معطَّل)
        public int MaxFailedLoginAttempts { get; set; } = 5;
        // قفل الجلسة بعد خمول بهذا العدد من الدقائق (0 = معطَّل)؛
        // القفل يعيد تسجيل الدخول فقط ولا يغلق النوافذ ولا يفقد عملًا
        public int IdleSessionLockMinutes { get; set; } = 0;
        public string CompanyAddress { get; set; } = "Default Address";
        public string CompanyPhone { get; set; } = string.Empty;
        public string CompanyEmail { get; set; } = string.Empty;
        // واتساب وموقع المكتب: فارغان افتراضيًا ولا يُخترع لهما رقم أو
        // موقع؛ يعبّئهما المستخدم من الإعدادات فيظهران في الإيصال
        // وترويسات مخرجات النواة، وغيابهما من ملف قديم = فارغ.
        public string OfficeWhatsApp { get; set; } = string.Empty;
        public string OfficeWebsite { get; set; } = string.Empty;

        // مدة صلاحية الرخصة الصادرة بالأشهر (بند 18): الافتراضي
        // الموثق 12 شهرًا — رخصة البناء صالحة سنة من صدورها (قانون
        // البناء 119 لسنة 2008). قابلة للتغيير من الإعدادات، وتتجاوزها
        // مدة كل رخصة على حدة، ويعلو عليهما انتهاء مكتوب صراحة.
        // غيابها من ملف إعدادات قديم = الافتراضي دون كسر.
        public int LicenseValidityMonths { get; set; } = 12;

        // أقصى عمر مسموح لعهدة مفتوحة بالأيام قبل تنبيه التجاوز
        // (بند 19): الافتراضي 30 يومًا، قابل للتغيير من الإعدادات.
        public int CustodyMaxAgeDays { get; set; } = 30;

        // الحد السالب الصلب لتجاوز الرصيد (نقطة 8): أدنى رصيد
        // ناتج مسموح به لحساب خزينة (كاش/بنك/محفظة) حتى
        // باعتماد مسؤول/مدير، وحد العهدة صفر لأن عهدة موظف لا
        // تُسحب فوق رصيدها. غيابهما من ملف قديم = الافتراضي
        // المعلن في وثيقة السيناريو، والقيم الموجبة تُحصَر عند
        // صفر في OverrunPolicyService فلا تتحول لسماح بالخطأ.
        // تُضبط من شاشة «اعتمادات تجاوز الرصيد وحدودها»
        // بصلاحية ApproveBalanceOverrun وتُتحقق قبل الحفظ.
        public decimal OverrunTreasuryHardFloor { get; set; } = -10000m;
        public decimal OverrunCustodyHardFloor { get; set; } = 0m;

        // مدد تنبيه انتهاء المستندات بالأيام (بند 11): افتراضي
        // عام 30، وبطيئة الإجراءات (رخص مكتب/بطاقة ضريبية/
        // سجل تجاري/نقابة/سجل هندسي) 60؛ قابلة للضبط من صفحة
        // المستندات، ومدة كل سجل تتجاوزهما. غيابهما من ملف
        // إعدادات قديم = الافتراضي دون كسر.
        public int DocumentExpiryDefaultLeadDays { get; set; } = 30;
        public int DocumentExpirySlowLeadDays { get; set; } = 60;
        public string CompanyLogo { get; set; } = string.Empty;

        // أسس خطة 4 (مهمة 40): إعدادات عرض الشركة الحالية
        // وهويتها المهنية، محفوظة فعليًا هنا وتُلتقط/تُطبَّق
        // لكل شركة في سجل الشركات عند التبديل فلا ترث شركة
        // عملة/لغة/مهني شركة أخرى. غيابها من ملف قديم =
        // الافتراضيات المعلنة (EGP/ar-EG/خانتان) وهوية مهنية
        // فارغة لا تُخترع.
        public string FoundationCurrency { get; set; } = "EGP";
        public string FoundationLocale { get; set; } = "ar-EG";
        public int FoundationDecimalPlaces { get; set; } = 2;
        public string FoundationDateFormat { get; set; } =
            "yyyy-MM-dd";
        public string ProfessionalName { get; set; } = string.Empty;
        public string ProfessionalTitle { get; set; } = string.Empty;
        public string ProfessionalRegistrationRef { get; set; } =
            string.Empty;

        // آخر حالة نافذة رئيسية (توريث عبر التنقل واستعادة عند بدء
        // التشغيل): غيابها من ملف قديم = لم تُحفظ بعد، فتبقى أحجام
        // XAML الافتراضية كما هي دون كسر أي إعداد قائم.
        public bool MainWindowStateSaved { get; set; } = false;
        public bool MainWindowMaximized { get; set; } = false;
        public double MainWindowLeft { get; set; } = 0;
        public double MainWindowTop { get; set; } = 0;
        public double MainWindowWidth { get; set; } = 0;
        public double MainWindowHeight { get; set; } = 0;

        // عرض قائمة العملاء الذي اختاره المستخدم بالسحب:
        // 0 = لم يُحفظ بعد فيُستخدم الافتراضي، والقيمة
        // تُحصَر عند القراءة في حدود العمود (ClientsListWidth).
        public double ClientsListWidth { get; set; } = 0;

        // تنبيه أمان الحسابات الافتراضية عُرض مرة واحدة عند أول
        // اكتشاف؛ بعدها يظهر فقط داخل إدارة المستخدمين حتى تُغيَّر
        // كلمات المرور أو تُحذف الحسابات. يُصفَّر عند زوال الحسابات
        // الافتراضية حتى يظهر تنبيه اكتشاف جديد مستقبلًا.
        public bool DefaultAccountNoticeShown { get; set; } = false;

        // التكاليف الاسترشادية للترخيص (عرض على الشاشة فقط، ليست
        // مطالبة رسمية): صيغ الجهاز والمجمعة والتنمية الصناعية
        // بقيم افتراضية قابلة للتعديل من الإعدادات ← تكاليف
        // التراخيص ← تبويب «تكاليف استرشادية». غيابها من ملف
        // إعدادات قديم = القيم الافتراضية هنا دون كسر.
        // الجهاز (موثق من أوراق العاشر من رمضان): سعر متر الأعمال
        // وسعر متر طول السور، ودمغات وإشغال كنسبة مئوية من قيمة
        // أعمال الجهاز، وإصدار وضريبة نوعية ثابتان، وإشغال طريق
        // لكل متر مربع من مساحة الأرض، وضريبة قيمة مضافة على
        // مجموع الجهاز.
        public decimal IndicativeCityWorksRatePerSqm { get; set; } = 600m;
        public decimal IndicativeCityFenceRatePerMeter { get; set; } = 150m;
        public decimal IndicativeCityStampPercent { get; set; } = 0.45m;
        public decimal IndicativeCityOccupancyPercent { get; set; } = 0.2m;
        public decimal IndicativeCityIssuanceFee { get; set; } = 1469.15m;
        public decimal IndicativeCitySpecificTax { get; set; } = 120.20m;
        public decimal IndicativeCityRoadOccupancyPerSqm { get; set; } = 25m;
        public decimal IndicativeCityVatPercent { get; set; } = 14m;
        // المجمعة تقديرية: قيمة الأعمال الحالية × المعامل + الثابت،
        // لأن أساس إعادة تقييم المجمعة غير مؤكد.
        public decimal IndicativeInsuranceFactor { get; set; } = 0.003486m;
        public decimal IndicativeInsuranceConstant { get; set; } = 502.90m;
        // التنمية الصناعية (للنشاط الصناعي فقط): إصدار وفحص ثابتان
        // وتأمين ودمغات هندسية كنسبة مئوية من قيمة الأعمال، ثم
        // ضريبة قيمة مضافة على مجموعها. القيمتان الثابتتان من خبر
        // banker.news 2026 عن الرسوم المعيارية بقانون البناء
        // 119/2008 (لا جدول رسمي منشور للهيئة) وتحتاجان تأكيدًا.
        public decimal IndicativeIndustrialIssuanceFee { get; set; } = 1343.90m;
        public decimal IndicativeIndustrialInspectionFee { get; set; } = 23m;
        public decimal IndicativeIndustrialInsurancePercent { get; set; } = 0.2m;
        public decimal IndicativeIndustrialStampPercent { get; set; } = 0.45m;
        public decimal IndicativeIndustrialVatPercent { get; set; } = 14m;
        // هيئة التنمية الصناعية هي جهة إصدار رخصة البناء للمنشآت
        // الصناعية نفسها، فقد تكون رسومها بديل رسوم الجهاز لا
        // بندًا إضافيًا فوقها. الافتراضي: لا تدخل في الإجمالي
        // العام حتى لا يحدث ازدواج صامت، وتُعرض مجموعتها منفصلة
        // مع إجمالي بديل موصوف؛ يفعّلها المستخدم من الإعدادات
        // إن ثبت أنها إضافية.
        public bool IndicativeIncludeIndustrialInGrandTotal { get; set; } = false;

        // evento que se dispara cuando cambian las configuraciones
        public static event EventHandler? SettingsChanged;

        // تحميل من مصدر الإعدادات الموحد الوحيد (مع ترحيل الملف القديم مرة واحدة).
        // كان هذا يقرأ ملفًا ثانيًا لا تكتبه الواجهة، فكانت النسخ اليومية
        // ونسخة الخروج تعملان بقيم افتراضية لا بقيم المستخدم.
        public static AppSettings LoadSettings()
        {
            // لا ابتلاع لتلف الإعدادات: الرجوع لقيم افتراضية هنا كان
            // يفتح قاعدة افتراضية فارغة تبدو كأن البيانات ضاعت.
            // CorruptSettingsException يسمي مسار الملف ويوقف بدء
            // التشغيل صراحة (App.OnStartup).
            return UnifiedSettingsStore.Load();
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
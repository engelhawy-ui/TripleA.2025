// خطة 4 — مهمتا 76 و77: سياق قاعدة مضيف البوابة المنفصل.
//
// حدود صريحة:
// - سياق مصغّر يرى الجداول التي تقرأها البوابة وتكتبها فقط
//   (عملاء/حركات/مستخدمون للقراءة، جداول الاتحاد التشغيلية،
//   وجداول Plan4Portal)، بأسماء الجداول والأعمدة نفسها في
//   AppDbContext حتى يعمل المضيف على نسخة من قاعدة المكتب
//   القائمة بلا ترحيل وبلا تغيير بنية من هنا.
// - لا EnsureCreated ولا Migration على قاعدة قائمة: إنشاء
//   المخطط مسؤولية وضع التجربة (--demo) على ملف جديد فقط،
//   والقاعدة الحقيقية تصل بجداولها من ترحيلات البرنامج.
// - خصائص التنقل لجداول خارج نطاق البوابة (موظف/فاتورة
//   شراء/نموذج عميل...) تُتجاهل في النموذج فلا يطلب EF
//   جداولها ولا يقرأ صفًا منها؛ أعمدة الربط الرقمية تبقى
//   كما هي في الجدول.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace TripleA.PortalHost
{
    /// <summary>
    /// DbContext المضيف: نفس كيانات البوابة وتهيئتها في
    /// البرنامج المكتبي، مقصورة على نطاق API المنفصل.
    /// </summary>
    public sealed class PortalHostDbContext : DbContext
    {
        public PortalHostDbContext(
            DbContextOptions<PortalHostDbContext> options)
            : base(options)
        {
        }

        public DbSet<Client> Clients => Set<Client>();
        public DbSet<Transaction> Transactions => Set<Transaction>();
        public DbSet<User> Users => Set<User>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder)
        {
            // قراءة تشغيلية: العميل وحركاته ومستخدم المكتب.
            // أسماء الجداول هي أسماء DbSets في AppDbContext.
            modelBuilder.Entity<Client>(e =>
            {
                e.ToTable("Clients");
                e.HasKey(c => c.ID);
                // تنقلات خارج نطاق البوابة: لا جداول لها هنا.
                e.Ignore(c => c.Transactions);
                e.Ignore(c => c.LicenseCity);
                e.Ignore(c => c.LicenseActivity);
                e.Ignore(c => c.Engineer);
                e.Ignore(c => c.SoilConsultantEngineer);
            });
            modelBuilder.Entity<Transaction>(e =>
            {
                e.ToTable("Transactions");
                e.HasKey(t => t.ID);
                e.Ignore(t => t.Employee);
                e.Ignore(t => t.Client);
                e.Ignore(t => t.PurchaseInvoice);
            });
            modelBuilder.Entity<User>(e =>
            {
                e.ToTable("Users");
                e.HasKey(u => u.Id);
                e.Ignore(u => u.Employee);
                e.Ignore(u => u.OwnersAssociation);
                e.HasIndex(u => u.Username).IsUnique();
            });

            // جداول اتحاد الملاك التشغيلية بتهيئة البرنامج
            // نفسها (مفاتيح وفهارس وقيود)، وجداول البوابة
            // بتهيئتها نفسها: مخطط واحد لا مخططان متوازيان.
            Plan4OwnersModelConfiguration.Configure(modelBuilder);
            modelBuilder.ConfigurePlan4PortalEntities();

            if ((Database.ProviderName ?? string.Empty).Contains(
                    "Npgsql", StringComparison.Ordinal))
            {
                modelBuilder.HasDefaultSchema("triplea");
                foreach (var entity in modelBuilder.Model
                             .GetEntityTypes())
                foreach (var property in entity.GetProperties())
                {
                    var clr = Nullable.GetUnderlyingType(
                        property.ClrType) ?? property.ClrType;
                    if (clr == typeof(DateTime))
                        property.SetColumnType(
                            "timestamp without time zone");
                    else if (clr == typeof(DateTimeOffset))
                        property.SetColumnType(
                            "timestamp with time zone");
                    else if (clr == typeof(decimal)
                             && property.GetPrecision() == null)
                    {
                        property.SetPrecision(18);
                        property.SetScale(4);
                    }
                }
            }
        }
    }
}

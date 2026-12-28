
namespace SimpleAccountingAppNew.Services.Plan4.Parties
{
    /// <summary>
    /// أدوار الطرف الموحّد (خطة 4، مسار 2/20): الشخص أو الشركة الواحدة
    /// سجلّ واحد بأدوار متعددة بدل سجل منفصل لكل صفة — فالمقاول الذي
    /// يشتري وحدة يصبح مقاولًا ومالك وحدة في الطرف نفسه، ولا تتكرر
    /// بياناته ولا تنقسم حركاته المالية بين سجلين.
    /// أعلام قابلة للجمع، وقيمها ثابتة لا تُعاد ترقيمها بعد الحفظ.
    /// </summary>
    [Flags]
    public enum PartyRole
    {
        None = 0,
        /// <summary>عميل (صاحب عمل/ترخيص/إشراف).</summary>
        Client = 1 << 0,
        /// <summary>مورد خامات أو بضائع.</summary>
        Supplier = 1 << 1,
        /// <summary>مقاول تنفيذ أعمال.</summary>
        Contractor = 1 << 2,
        /// <summary>مقدم خدمة خارجي (مساحة، معمل، نقل…).</summary>
        ServiceProvider = 1 << 3,
        /// <summary>مهندس (مصمم/مشرف/استشاري).</summary>
        Engineer = 1 << 4,
        /// <summary>شريك في المكتب أو في مشروع.</summary>
        Partner = 1 << 5,
        /// <summary>مالك وحدة في اتحاد ملاك تديره الشركة.</summary>
        UnitOwner = 1 << 6
    }

    /// <summary>مساعدات نقية لأدوار الطرف: تسميات عربية وجمع وطرح.</summary>
    public static class PartyRoles
    {
        /// <summary>كل الأدوار المفردة بترتيب العرض الثابت.</summary>
        public static readonly IReadOnlyList<PartyRole> All = new[]
        {
            PartyRole.Client,
            PartyRole.Supplier,
            PartyRole.Contractor,
            PartyRole.ServiceProvider,
            PartyRole.Engineer,
            PartyRole.Partner,
            PartyRole.UnitOwner
        };

        /// <summary>قناع كل الأدوار المعروفة؛ ما عداه بتّات غير صالحة.</summary>
        public const PartyRole KnownMask =
            PartyRole.Client | PartyRole.Supplier | PartyRole.Contractor |
            PartyRole.ServiceProvider | PartyRole.Engineer |
            PartyRole.Partner | PartyRole.UnitOwner;

        /// <summary>التسمية العربية لدور مفرد.</summary>
        public static string Label(PartyRole role) => role switch
        {
            PartyRole.Client => "عميل",
            PartyRole.Supplier => "مورد",
            PartyRole.Contractor => "مقاول",
            PartyRole.ServiceProvider => "مقدم خدمة",
            PartyRole.Engineer => "مهندس",
            PartyRole.Partner => "شريك",
            PartyRole.UnitOwner => "مالك وحدة",
            _ => throw new ArgumentOutOfRangeException(
                nameof(role), role, "دور مفرد غير معروف.")
        };

        /// <summary>تسميات كل الأدوار المفعّلة بترتيب العرض الثابت.</summary>
        public static IReadOnlyList<string> Labels(PartyRole roles)
        {
            var labels = new List<string>();
            foreach (var role in All)
            {
                if (roles.HasFlag(role))
                    labels.Add(Label(role));
            }
            return labels;
        }

        /// <summary>الأدوار المفردة المفعّلة بترتيب العرض الثابت.</summary>
        public static IReadOnlyList<PartyRole> Split(PartyRole roles)
        {
            var split = new List<PartyRole>();
            foreach (var role in All)
            {
                if (roles.HasFlag(role))
                    split.Add(role);
            }
            return split;
        }

        public static int Count(PartyRole roles) => Split(roles).Count;

        public static bool HasUnknownBits(PartyRole roles) =>
            (roles & ~KnownMask) != PartyRole.None;

        /// <summary>إضافة دور دون المساس بباقي الأدوار.</summary>
        public static PartyRole Add(PartyRole roles, PartyRole role) =>
            roles | role;

        /// <summary>
        /// إزالة دور. قد تعيد <see cref="PartyRole.None"/> إن كان الدور
        /// الأخير — ومنع ذلك مسؤولية تحقق الطرف لا هذه الدالة.
        /// </summary>
        public static PartyRole Remove(PartyRole roles, PartyRole role) =>
            roles & ~role;

        /// <summary>اتحاد أدوار طرفين عند الدمج: لا دور يضيع.</summary>
        public static PartyRole Union(PartyRole first, PartyRole second) =>
            first | second;
    }
}

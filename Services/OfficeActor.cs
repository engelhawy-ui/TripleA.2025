using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// فاعل إجراء مكتبي بمفتاحه واسمه ودوره (بندا 11 و13) —
    /// الخدمة ترفض بلا جلسة، والاعتماد الذاتي يُقاس بالمفتاح
    /// لا بالاسم كما في منع اعتماد الذات المشترك.
    /// </summary>
    public sealed record OfficeActor(
        int? UserKey, string? Username, UserRole? Role)
    {
        public static OfficeActor FromSession()
        {
            var user = CurrentUser.LoggedInUser;
            return new OfficeActor(user?.Id, user?.Username, user?.Role);
        }

        public bool HasSession =>
            UserKey.HasValue && Role.HasValue
            && !string.IsNullOrWhiteSpace(Username);
    }
}

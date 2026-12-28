using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Quantity;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Quantity
{
    /// <summary>
    /// خدمة إدارة الحصر الهندسي
    /// </summary>
    public class QuantityTakeoffService
    {
        private readonly AppDbContext _context;

        public QuantityTakeoffService(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// إنشاء حصر جديد
        /// </summary>
        public QuantityTakeoff CreateTakeoff(QuantityTakeoff takeoff)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "takeoff",
                (takeoff.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            _context.QuantityTakeoffs.Add(takeoff);
            _context.SaveChanges();
            return takeoff;
        }

        /// <summary>
        /// تحديث حصر موجود
        /// </summary>
         /// <summary>
        /// حذف حصر
        /// </summary>
        public void DeleteTakeoff(int takeoffId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "takeoff",
                takeoffId.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Delete);
            var takeoff = _context.QuantityTakeoffs.Include(t => t.Walls)
                .ThenInclude(w => w.Deductions)
                .FirstOrDefault(t => t.Id == takeoffId);
            
            if (takeoff != null)
            {
                _context.QuantityTakeoffs.Remove(takeoff);
                _context.SaveChanges();
            }
        }

        /// <summary>
        /// الحصول على حصر بالمعرف
        /// </summary>
        public QuantityTakeoff? GetTakeoff(int takeoffId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "takeoff",
                (takeoffId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.Create);
            return _context.QuantityTakeoffs
                .Include(t => t.Walls)
                .ThenInclude(w => w.Deductions)
                .FirstOrDefault(t => t.Id == takeoffId);
        }

        /// <summary>
        /// الحصول على جميع الحوائط لحصر معين
        /// </summary>
         /// <summary>
        /// إضافة حائط لحصر
        /// </summary>
        public Wall AddWall(Wall wall)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "takeoff",
                (wall.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            _context.Walls.Add(wall);
            _context.SaveChanges();
            return wall;
        }

        /// <summary>
        /// تحديث حائط
        /// </summary>
         /// <summary>
        /// حذف حائط
        /// </summary>
         /// <summary>
        /// إضافة خصم لحائط
        /// </summary>
        public WallDeduction AddDeduction(WallDeduction deduction)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "takeoff",
                (deduction.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create);
            _context.WallDeductions.Add(deduction);
            _context.SaveChanges();
            return deduction;
        }

        /// <summary>
        /// تحديث خصم
        /// </summary>
         /// <summary>
        /// حذف خصم
        /// </summary>
         /// <summary>
        /// الحصول على مواد الطوب
        /// </summary>
         /// <summary>
        /// إضافة مادة طوب
        /// </summary>
         /// <summary>
        /// تحديث مادة طوب
        /// </summary>
     }
}

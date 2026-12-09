using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Quantity;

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
            _context.QuantityTakeoffs.Add(takeoff);
            _context.SaveChanges();
            return takeoff;
        }

        /// <summary>
        /// تحديث حصر موجود
        /// </summary>
        public QuantityTakeoff UpdateTakeoff(QuantityTakeoff takeoff)
        {
            _context.QuantityTakeoffs.Update(takeoff);
            _context.SaveChanges();
            return takeoff;
        }

        /// <summary>
        /// حذف حصر
        /// </summary>
        public void DeleteTakeoff(int takeoffId)
        {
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
            return _context.QuantityTakeoffs
                .Include(t => t.Walls)
                .ThenInclude(w => w.Deductions)
                .FirstOrDefault(t => t.Id == takeoffId);
        }

        /// <summary>
        /// الحصول على جميع الحوائط لحصر معين
        /// </summary>
        public List<Wall> GetWallsByTakeoff(int takeoffId)
        {
            return _context.Walls
                .Include(w => w.Deductions)
                .Where(w => w.QuantityTakeoffId == takeoffId)
                .ToList();
        }

        /// <summary>
        /// إضافة حائط لحصر
        /// </summary>
        public Wall AddWall(Wall wall)
        {
            _context.Walls.Add(wall);
            _context.SaveChanges();
            return wall;
        }

        /// <summary>
        /// تحديث حائط
        /// </summary>
        public Wall UpdateWall(Wall wall)
        {
            _context.Walls.Update(wall);
            _context.SaveChanges();
            return wall;
        }

        /// <summary>
        /// حذف حائط
        /// </summary>
        public void DeleteWall(int wallId)
        {
            var wall = _context.Walls.Include(w => w.Deductions)
                .FirstOrDefault(w => w.Id == wallId);
            
            if (wall != null)
            {
                _context.Walls.Remove(wall);
                _context.SaveChanges();
            }
        }

        /// <summary>
        /// إضافة خصم لحائط
        /// </summary>
        public WallDeduction AddDeduction(WallDeduction deduction)
        {
            _context.WallDeductions.Add(deduction);
            _context.SaveChanges();
            return deduction;
        }

        /// <summary>
        /// تحديث خصم
        /// </summary>
        public WallDeduction UpdateDeduction(WallDeduction deduction)
        {
            _context.WallDeductions.Update(deduction);
            _context.SaveChanges();
            return deduction;
        }

        /// <summary>
        /// حذف خصم
        /// </summary>
        public void DeleteDeduction(int deductionId)
        {
            var deduction = _context.WallDeductions.FirstOrDefault(d => d.Id == deductionId);
            if (deduction != null)
            {
                _context.WallDeductions.Remove(deduction);
                _context.SaveChanges();
            }
        }

        /// <summary>
        /// الحصول على مواد الطوب
        /// </summary>
        public List<BrickMaterial> GetBrickMaterials()
        {
            return _context.BrickMaterials.Where(b => b.IsActive).ToList();
        }

        /// <summary>
        /// إضافة مادة طوب
        /// </summary>
        public BrickMaterial AddBrickMaterial(BrickMaterial material)
        {
            _context.BrickMaterials.Add(material);
            _context.SaveChanges();
            return material;
        }

        /// <summary>
        /// تحديث مادة طوب
        /// </summary>
        public BrickMaterial UpdateBrickMaterial(BrickMaterial material)
        {
            _context.BrickMaterials.Update(material);
            _context.SaveChanges();
            return material;
        }
    }
}

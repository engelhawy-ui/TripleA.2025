using System.Collections.Generic;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تعديل مصروف مدفوع «من العهدة»: صاحب العهدة من مرآة الخزينة
    /// («عهدة {الاسم}» + EmployeeId) لا من المستلم، ولا يتبدّل عند
    /// تعديل مبلغ/بيان — فقط باختيار صريح لموظف مختلف.
    /// بيانات اصطناعية فقط — لا قاعدة حقيقية ولا Drive.
    /// </summary>
    public class OfficeExpenseCustodyEditTests
    {
        // صاحب العهدة «مشرف تجريبي» (1) دفع من عهدته لمستلم آخر «مورد تجريبي»:
        // تهيئة قائمة صاحب العهدة يجب أن تقع على المشرف لا على المستلم،
        // حتى لو كان المستلم موظفًا موجودًا في القائمة (2).
        [Fact]
        public void InitialOwner_ComesFromMirror_NotReceiver()
        {
            var candidates = new List<(int, string)>
            {
                (1, "مشرف تجريبي"),
                (2, "مورد تجريبي")
            };

            var initial = OfficeExpenseCustodyEdit.ResolveInitialEmployeeId(
                candidates, mirrorFromAccount: "عهدة مشرف تجريبي", mirrorEmployeeId: 1);

            Assert.Equal(1, initial);
        }

        [Fact]
        public void InitialOwner_LegacyMirrorWithoutEmployeeId_MatchesOwnerName()
        {
            var candidates = new List<(int, string)>
            {
                (1, "مشرف تجريبي"),
                (2, "مورد تجريبي")
            };

            var initial = OfficeExpenseCustodyEdit.ResolveInitialEmployeeId(
                candidates, mirrorFromAccount: "عهدة مشرف تجريبي", mirrorEmployeeId: null);

            Assert.Equal(1, initial);
        }

        // مرآة تحمل رقم موظف غير موجود بين المرشحين: لا سقوط لمطابقة
        // الاسم حتى لا يُنسب المصروف لشخص آخر يحمل الاسم نفسه.
        [Fact]
        public void InitialOwner_UnknownMirrorEmployeeId_DoesNotFallBackToName()
        {
            var candidates = new List<(int, string)> { (2, "مشرف تجريبي") };

            var initial = OfficeExpenseCustodyEdit.ResolveInitialEmployeeId(
                candidates, mirrorFromAccount: "عهدة مشرف تجريبي", mirrorEmployeeId: 1);

            Assert.Null(initial);
        }

        // جوهر الإصلاح: فتح التعديل وتغيير المبلغ/البيان ثم الحفظ دون
        // لمس قائمة صاحب العهدة (الاختيار مهيّأ على صاحبها الحالي)
        // يبقي حساب المرآة ورقم صاحبها حرفيًا.
        [Fact]
        public void Save_AmountOrDescriptionEditOnly_KeepsCustodyOwner()
        {
            var resolution = OfficeExpenseCustodyEdit.ResolveForSave(
                selectedEmployeeId: 1,
                selectedEmployeeName: "مشرف تجريبي",
                existingMirrorFromAccount: "عهدة مشرف تجريبي",
                existingMirrorEmployeeId: 1);

            Assert.NotNull(resolution);
            Assert.Equal("عهدة مشرف تجريبي", resolution!.FromAccount);
            Assert.Equal(1, resolution.EmployeeId);
            Assert.True(resolution.PreservedExistingOwner);
        }

        // صاحب العهدة خارج القائمة (مستقيل مثلًا) فبقي الاختيار فارغًا:
        // الحفظ يبقي المرآة الأصلية ولا يجبر على اختيار بديل.
        [Fact]
        public void Save_NoSelectionWithExistingMirror_KeepsCustodyOwner()
        {
            var resolution = OfficeExpenseCustodyEdit.ResolveForSave(
                selectedEmployeeId: null,
                selectedEmployeeName: null,
                existingMirrorFromAccount: "عهدة مشرف تجريبي",
                existingMirrorEmployeeId: 1);

            Assert.NotNull(resolution);
            Assert.Equal("عهدة مشرف تجريبي", resolution!.FromAccount);
            Assert.Equal(1, resolution.EmployeeId);
            Assert.True(resolution.PreservedExistingOwner);
        }

        // تغيّر اسم الموظف بعد التسجيل: اختيار الشخص نفسه برقمه لا
        // يعيد كتابة الحساب بالاسم الجديد فينقسم رصيد عهدته على حسابين.
        [Fact]
        public void Save_SameEmployeeRenamed_KeepsOriginalAccount()
        {
            var resolution = OfficeExpenseCustodyEdit.ResolveForSave(
                selectedEmployeeId: 1,
                selectedEmployeeName: "مشرف تجريبي المعدل",
                existingMirrorFromAccount: "عهدة مشرف تجريبي",
                existingMirrorEmployeeId: 1);

            Assert.NotNull(resolution);
            Assert.Equal("عهدة مشرف تجريبي", resolution!.FromAccount);
            Assert.Equal(1, resolution.EmployeeId);
            Assert.True(resolution.PreservedExistingOwner);
        }

        // مرآة قديمة بلا رقم موظف واختيار صاحبها بالاسم: يبقى الحساب
        // والرقم الفارغ كما هما، لا يُخترع ربط جديد.
        [Fact]
        public void Save_LegacyMirrorSameOwnerByName_PreservedAsIs()
        {
            var resolution = OfficeExpenseCustodyEdit.ResolveForSave(
                selectedEmployeeId: 1,
                selectedEmployeeName: "مشرف تجريبي",
                existingMirrorFromAccount: "عهدة مشرف تجريبي",
                existingMirrorEmployeeId: null);

            Assert.NotNull(resolution);
            Assert.Equal("عهدة مشرف تجريبي", resolution!.FromAccount);
            Assert.Null(resolution.EmployeeId);
            Assert.True(resolution.PreservedExistingOwner);
        }

        // التبديل الصريح الوحيد: اختيار موظف مختلف في قائمة صاحب العهدة.
        [Fact]
        public void Save_ExplicitDifferentEmployee_ChangesCustodyOwner()
        {
            var resolution = OfficeExpenseCustodyEdit.ResolveForSave(
                selectedEmployeeId: 2,
                selectedEmployeeName: "مشرف آخر تجريبي",
                existingMirrorFromAccount: "عهدة مشرف تجريبي",
                existingMirrorEmployeeId: 1);

            Assert.NotNull(resolution);
            Assert.Equal("عهدة مشرف آخر تجريبي", resolution!.FromAccount);
            Assert.Equal(2, resolution.EmployeeId);
            Assert.False(resolution.PreservedExistingOwner);
        }

        // إضافة جديدة أو تحويل مصروف نقدي إلى عهدة: اختيار صريح مطلوب،
        // ولا يُستنتج صاحب عهدة من المستلم.
        [Fact]
        public void Save_NoSelectionNoCustodyMirror_RequiresExplicitChoice()
        {
            Assert.Null(OfficeExpenseCustodyEdit.ResolveForSave(
                selectedEmployeeId: null,
                selectedEmployeeName: null,
                existingMirrorFromAccount: null,
                existingMirrorEmployeeId: null));

            Assert.Null(OfficeExpenseCustodyEdit.ResolveForSave(
                selectedEmployeeId: null,
                selectedEmployeeName: null,
                existingMirrorFromAccount: "كاش",
                existingMirrorEmployeeId: 9));
        }

        [Fact]
        public void Save_NewCustodyExpense_UsesExplicitSelection()
        {
            var resolution = OfficeExpenseCustodyEdit.ResolveForSave(
                selectedEmployeeId: 1,
                selectedEmployeeName: "  مشرف تجريبي  ",
                existingMirrorFromAccount: null,
                existingMirrorEmployeeId: null);

            Assert.NotNull(resolution);
            Assert.Equal("عهدة مشرف تجريبي", resolution!.FromAccount);
            Assert.Equal(1, resolution.EmployeeId);
            Assert.False(resolution.PreservedExistingOwner);
        }
    }
}

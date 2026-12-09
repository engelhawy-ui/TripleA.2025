using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة بحث متخصصة للعملاء - مبنية من الصفر لتتوافق مع البيانات الفعلية
    /// </summary>
    public static class ClientSearchService
    {
        /// <summary>
        /// البحث الشامل في العملاء مع دعم جميع الحقول الفعلية
        /// </summary>
        public static IQueryable<Client> SearchClients(IQueryable<Client> source, object searchArgs)
        {
            if (source == null) return Enumerable.Empty<Client>().AsQueryable();

            // 1. البحث النصي الأساسي
            var searchText = searchArgs.GetType().GetProperty("SearchText")?.GetValue(searchArgs)?.ToString();
            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var searchField = searchArgs.GetType().GetProperty("SearchField")?.GetValue(searchArgs)?.ToString();
                source = ApplyTextSearch(source, searchText, searchField);
            }

            // 2. البحث بالتاريخ (تم إزالته لأن نموذج Client لا يحتوي على CreatedDate)
            // if (searchArgs.DateFrom.HasValue)
            // {
            //     source = source.Where(c => c.CreatedDate >= searchArgs.DateFrom.Value);
            // }

            // if (searchArgs.DateTo.HasValue)
            // {
            //     source = source.Where(c => c.CreatedDate <= searchArgs.DateTo.Value);
            // }

            // 3. البحث بالمبلغ (الرصيد)
            var amountFrom = searchArgs.GetType().GetProperty("AmountFrom")?.GetValue(searchArgs) as decimal?;
            if (amountFrom.HasValue)
            {
                source = source.Where(c => c.Balance >= amountFrom.Value);
            }
            var amountTo = searchArgs.GetType().GetProperty("AmountTo")?.GetValue(searchArgs) as decimal?;
            if (amountTo.HasValue)
            {
                source = source.Where(c => c.Balance <= amountTo.Value);
            }

            return source;
        }

        /// <summary>
        /// تطبيق البحث النصي - بالاسم المالك أو رقم القطعة
        /// </summary>
        private static IQueryable<Client> ApplyTextSearch(IQueryable<Client> source, string searchText, string searchField)
        {
            var searchLower = searchText.Trim().ToLower();

            // البحث بالحقل المحدد
            if (searchField == "رقم القطعة")
            {
                // البحث في رقم القطعة فقط
                return source.Where(c => c.PieceNumber != null && c.PieceNumber.ToLower().Contains(searchLower));
            }
            else // "الاسم" أو أي قيمة أخرى
            {
                // البحث في الاسم فقط
                return source.Where(c => c.OwnerName.ToLower().Contains(searchLower));
            }
        }

        /// <summary>
        /// الحصول على قائمة الحقول المدعومة للبحث
        /// </summary>
        public static List<string> GetSupportedSearchFields()
        {
            return new List<string>
            {
                "الاسم",
                "رقم القطعة"
            };
        }
    }
}

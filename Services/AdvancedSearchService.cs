using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public static class AdvancedSearchService
    {
        /// <summary>
        /// البحث المتقدم الشامل مع معالجة الأخطاء والتحقق من القيم الفارغة
        /// </summary>
        public static IQueryable<T> AdvancedSearch<T>(IQueryable<T> source, object searchArgs) where T : class
        {
            if (source == null) return Enumerable.Empty<T>().AsQueryable();

            // 1. البحث النصي
            var searchText = searchArgs.GetType().GetProperty("SearchText")?.GetValue(searchArgs)?.ToString();
            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var searchField = searchArgs.GetType().GetProperty("SearchField")?.GetValue(searchArgs)?.ToString();
                source = ApplyTextSearch(source, searchText, searchField);
            }

            // 2. البحث بالتاريخ (يفترض وجود خاصية تاريخ واحدة أساسية في الكيان)
            var dateFrom = searchArgs.GetType().GetProperty("DateFrom")?.GetValue(searchArgs) as DateTime?;
            if (dateFrom.HasValue) source = ApplyDateFromSearch(source, dateFrom.Value);
            var dateTo = searchArgs.GetType().GetProperty("DateTo")?.GetValue(searchArgs) as DateTime?;
            if (dateTo.HasValue) source = ApplyDateToSearch(source, dateTo.Value);

            // 3. البحث بالمبلغ (يفترض وجود خاصية مالية واحدة أساسية في الكيان)
            var amountFrom = searchArgs.GetType().GetProperty("AmountFrom")?.GetValue(searchArgs) as decimal?;
            if (amountFrom.HasValue) source = ApplyAmountFromSearch(source, amountFrom.Value);
            var amountTo = searchArgs.GetType().GetProperty("AmountTo")?.GetValue(searchArgs) as decimal?;
            if (amountTo.HasValue) source = ApplyAmountToSearch(source, amountTo.Value);

            return source;
        }

        #region Text Search Logic

        private static IQueryable<T> ApplyTextSearch<T>(IQueryable<T> source, string searchText, string searchField) where T : class
        {
            var searchLower = searchText.Trim().ToLower();
            var parameter = Expression.Parameter(typeof(T), "x");
            Expression? combinedExpression = null;

            // إذا كان الاختيار "الكل" أو لم يتم تحديد حقل
            if (string.IsNullOrWhiteSpace(searchField) || searchField == "الكل")
            {
                var textProperties = GetTextProperties<T>();
                foreach (var prop in textProperties)
                {
                    var comparison = BuildContainsExpression(parameter, prop, searchLower);
                    combinedExpression = (combinedExpression == null) ? comparison : Expression.OrElse(combinedExpression, comparison);
                }
            }
            else
            {
                // البحث في حقل محدد بناءً على اختيار المستخدم من الـ ComboBox
                var property = GetPropertyByName<T>(searchField);
                if (property != null)
                {
                    combinedExpression = BuildContainsExpression(parameter, property, searchLower);
                }
            }

            if (combinedExpression != null)
            {
                var lambda = Expression.Lambda<Func<T, bool>>(combinedExpression, parameter);
                return source.Where(lambda);
            }

            return source;
        }

        /// <summary>
        /// بناء تعبير Contains مع حماية ضد الـ Null (حل مشكلة Possible null reference)
        /// </summary>
        private static Expression BuildContainsExpression(ParameterExpression parameter, PropertyInfo prop, string searchText)
        {
            var propertyAccess = Expression.Property(parameter, prop);

            // التحقق من null: (property ?? "").ToString().ToLower()
            var coalesce = Expression.Coalesce(propertyAccess, Expression.Constant(string.Empty));

            var toStringMethod = typeof(object).GetMethod("ToString")!;
            var toLowerMethod = typeof(string).GetMethod("ToLower", Type.EmptyTypes)!;
            var containsMethod = typeof(string).GetMethod("Contains", new[] { typeof(string) })!;

            var toStringCall = Expression.Call(coalesce, toStringMethod);
            var toLowerCall = Expression.Call(toStringCall, toLowerMethod);

            return Expression.Call(toLowerCall, containsMethod, Expression.Constant(searchText));
        }

        #endregion

        #region Helper Methods & Mapping

        private static PropertyInfo? GetPropertyByName<T>(string fieldName) where T : class
        {
            if (string.IsNullOrWhiteSpace(fieldName)) return null;

            // توحيد النصوص (معالجة الهاء والتاء المربوطة والهمزات) لضمان الربط مع الـ UI
            string normalized = fieldName.Trim()
                .Replace("ة", "ه")
                .Replace("أ", "ا")
                .Replace("إ", "ا");

            var propertyName = normalized switch
            {
                "الاسم" or "اسم المالك" => "OwnerName",
                "الكود" or "كود العميل" => "ClientCode",
                "رقم الهاتف" or "رقم التليفون" => "PhoneNumber",
                "رقم القطعه" or "رقم القطعة" => "PieceNumber",
                "رقم البطاقه" or "رقم البطاقة" => "NationalId",
                "الملاحظات" => "Notes",
                "العنوان" => "Address",
                "المهنه" or "المهنة" => "JobTitle",
                "اسم الوكيل" => "AgentName",
                "التاريخ" => "CreatedDate",
                "المبلغ" => "Balance",
                _ => fieldName // استخدام الاسم كما هو إذا لم يوجد في القائمة
            };

            return typeof(T).GetProperty(propertyName, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
        }

        private static List<PropertyInfo> GetTextProperties<T>() =>
            typeof(T).GetProperties().Where(p => p.PropertyType == typeof(string) && p.CanRead).ToList();

        private static List<PropertyInfo> GetDateProperties<T>() =>
            typeof(T).GetProperties().Where(p => (p.PropertyType == typeof(DateTime) || p.PropertyType == typeof(DateTime?)) && p.CanRead).ToList();

        private static List<PropertyInfo> GetAmountProperties<T>() =>
            typeof(T).GetProperties().Where(p => (p.PropertyType == typeof(decimal) || p.PropertyType == typeof(decimal?)) && p.CanRead).ToList();

        #endregion

        #region Filters (Date & Amount)

        private static IQueryable<T> ApplyDateFromSearch<T>(IQueryable<T> source, DateTime dateFrom) where T : class
        {
            var prop = GetDateProperties<T>().FirstOrDefault();
            if (prop == null) return source;
            var param = Expression.Parameter(typeof(T), "x");
            var body = Expression.GreaterThanOrEqual(Expression.Property(param, prop), Expression.Constant(dateFrom));
            return source.Where(Expression.Lambda<Func<T, bool>>(body, param));
        }

        private static IQueryable<T> ApplyDateToSearch<T>(IQueryable<T> source, DateTime dateTo) where T : class
        {
            var prop = GetDateProperties<T>().FirstOrDefault();
            if (prop == null) return source;
            var param = Expression.Parameter(typeof(T), "x");
            var body = Expression.LessThanOrEqual(Expression.Property(param, prop), Expression.Constant(dateTo));
            return source.Where(Expression.Lambda<Func<T, bool>>(body, param));
        }

        private static IQueryable<T> ApplyAmountFromSearch<T>(IQueryable<T> source, decimal amount) where T : class
        {
            var prop = GetAmountProperties<T>().FirstOrDefault();
            if (prop == null) return source;
            var param = Expression.Parameter(typeof(T), "x");
            var body = Expression.GreaterThanOrEqual(Expression.Property(param, prop), Expression.Constant(amount));
            return source.Where(Expression.Lambda<Func<T, bool>>(body, param));
        }

        private static IQueryable<T> ApplyAmountToSearch<T>(IQueryable<T> source, decimal amount) where T : class
        {
            var prop = GetAmountProperties<T>().FirstOrDefault();
            if (prop == null) return source;
            var param = Expression.Parameter(typeof(T), "x");
            var body = Expression.LessThanOrEqual(Expression.Property(param, prop), Expression.Constant(amount));
            return source.Where(Expression.Lambda<Func<T, bool>>(body, param));
        }

        #endregion

        #region Entity Specialized Methods

        // بحث العملاء الآن يعتمد على المنطق العام الموحد لضمان عمل "رقم القطعة" و"رقم البطاقة"
        public static IQueryable<Client> SearchClients(IQueryable<Client> source, object searchArgs)
        {
            return AdvancedSearch(source, searchArgs);
        }

        public static IQueryable<SupplierOrContractor> SearchSuppliers(IQueryable<SupplierOrContractor> source, object searchArgs)
        {
            return AdvancedSearch(source, searchArgs);
        }

        #endregion
    }
}
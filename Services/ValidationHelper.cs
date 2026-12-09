using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// Helper class for validating entities using Data Annotations
    /// </summary>
    public static class ValidationHelper
    {
        /// <summary>
        /// Validates an entity and returns error messages
        /// </summary>
        /// <param name="entity">The entity to validate</param>
        /// <returns>List of error messages, empty if valid</returns>
        public static List<string> ValidateEntity(object entity)
        {
            var validationResults = new List<ValidationResult>();
            var validationContext = new ValidationContext(entity, null, null);

            bool isValid = Validator.TryValidateObject(entity, validationContext, validationResults, true);

            if (isValid)
            {
                return new List<string>();
            }

            return validationResults
                .Select(v => v.ErrorMessage ?? "خطأ في التحقق")
                .ToList();
        }

        /// <summary>
        /// Validates an entity and throws an exception if invalid
        /// </summary>
        /// <param name="entity">The entity to validate</param>
        /// <exception cref="ValidationException">Thrown when validation fails</exception>
        public static void ValidateOrThrow(object entity)
        {
            var errors = ValidateEntity(entity);
            if (errors.Any())
            {
                throw new ValidationException(string.Join("\n", errors));
            }
        }

        /// <summary>
        /// Validates an entity and returns a user-friendly error message
        /// </summary>
        /// <param name="entity">The entity to validate</param>
        /// <returns>Error message string, null if valid</returns>
        public static string? GetValidationErrorMessage(object entity)
        {
            var errors = ValidateEntity(entity);
            if (errors.Any())
            {
                return string.Join("\n", errors);
            }
            return null;
        }
    }

    /// <summary>
    /// Custom exception for validation errors
    /// </summary>
    public class ValidationException : System.Exception
    {
        public ValidationException(string message) : base(message)
        {
        }
    }
}

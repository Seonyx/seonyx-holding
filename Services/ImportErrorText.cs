using System;
using System.Collections.Generic;
using System.Data.Entity.Validation;
using System.Linq;

namespace Seonyx.Web.Services
{
    /// <summary>
    /// A readable description of a failed save. Entity Framework's own
    /// messages hide the useful part: a validation failure says only
    /// "Validation failed for one or more entities", and an update failure
    /// says "An error occurred while updating the entries" with the SQL
    /// error two or three exceptions deep.
    /// </summary>
    public static class ImportErrorText
    {
        public static string Describe(Exception ex)
        {
            var validation = ex as DbEntityValidationException;
            if (validation != null)
            {
                var problems = validation.EntityValidationErrors
                    .SelectMany(e => e.ValidationErrors.Select(v =>
                        e.Entry.Entity.GetType().Name.Split('_')[0] + "." + v.PropertyName + ": " + v.ErrorMessage))
                    .Distinct()
                    .Take(10)
                    .ToList();
                if (problems.Count > 0)
                    return "Validation failed: " + string.Join("; ", problems);
            }

            // Innermost message, plus the outer one when it says something else.
            var messages = new List<string>();
            for (var e = ex; e != null; e = e.InnerException)
                messages.Add(e.Message);
            var innermost = messages[messages.Count - 1];
            return messages.Count == 1 ? innermost : messages[0] + " -- " + innermost;
        }
    }
}

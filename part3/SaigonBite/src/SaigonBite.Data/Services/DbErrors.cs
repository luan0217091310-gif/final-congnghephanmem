using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace SaigonBite.Data.Services;

/// <summary>
/// Tells a "somebody else just inserted the same value" failure apart from every other database failure.
/// A service may turn the first into a business answer (name already exists, shipper already busy); anything else is a real fault
/// and must reach the caller as an exception instead of being reported as success.
/// </summary>
public static class DbErrors
{
    private const int UniqueIndexViolation = 2601;        // "Cannot insert duplicate key row ... unique index"
    private const int UniqueConstraintViolation = 2627;   // "Violation of UNIQUE KEY constraint"

    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException sql && sql.Number is UniqueIndexViolation or UniqueConstraintViolation;
}

using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Data;

/// <summary>
/// Recognises the error a unique index raises when a second row with the same key is
/// saved. The create paths turn it into "already exists" instead of a failed request.
/// SQL Server reports 2601 (duplicate key in a unique index) or 2627 (unique constraint).
/// SQLite, which the tests run on, says "UNIQUE constraint failed"; it is matched by
/// message so that this project needs no SQLite reference.
/// </summary>
public static class UniqueViolation
{
    public static bool IsUniqueViolation(this DbUpdateException exception) =>
        exception.InnerException switch
        {
            SqlException sql => sql.Number is 2601 or 2627,
            DbException other => other.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
}

using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Trailblazers.Backend.Core.Application.Common.Helpers
{
	public static class DbExceptionHelper
	{
		public const string PhoneNumberUniqueIndexName = "IX_AspNetUsers_PhoneNumber";

		/// <summary>
		/// Returns true if the DbUpdateException was caused by a PostgreSQL unique constraint violation (SQLSTATE 23505).
		/// </summary>
		public static bool IsUniqueConstraintViolation(DbUpdateException ex, out string? constraintName)
		{
			constraintName = null;

			Exception? current = ex.InnerException;
			while (current != null)
			{
				if (current is PostgresException pgEx && pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
				{
					constraintName = pgEx.ConstraintName;
					return true;
				}
				current = current.InnerException;
			}

			return false;
		}

		/// <summary>
		/// Returns true if the DbUpdateException was specifically caused by a duplicate PhoneNumber unique index violation.
		/// </summary>
		public static bool IsPhoneNumberUniqueViolation(DbUpdateException ex)
		{
			if (!IsUniqueConstraintViolation(ex, out var constraintName))
			{
				return false;
			}

			return !string.IsNullOrWhiteSpace(constraintName) &&
				   constraintName.Contains("PhoneNumber", StringComparison.OrdinalIgnoreCase);
		}
	}
}

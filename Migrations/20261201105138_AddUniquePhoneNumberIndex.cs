using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trailblazers.Backend.Migrations
{
	/// <inheritdoc />
	public partial class AddUniquePhoneNumberIndex : Migration
	{
		/// <inheritdoc />
		protected override void Up(MigrationBuilder migrationBuilder)
		{
			migrationBuilder.Sql(@"
				-- 1. Convert blank/whitespace phone numbers to NULL
				UPDATE ""AspNetUsers""
				SET ""PhoneNumber"" = NULL
				WHERE ""PhoneNumber"" IS NOT NULL AND TRIM(""PhoneNumber"") = '';

				-- 2. Normalize existing phone numbers into canonical format
				UPDATE ""AspNetUsers""
				SET ""PhoneNumber"" = CASE
					WHEN LENGTH(REGEXP_REPLACE(""PhoneNumber"", '[^0-9]', '', 'g')) = 13
						 AND LEFT(REGEXP_REPLACE(""PhoneNumber"", '[^0-9]', '', 'g'), 3) = '234'
						THEN '0' || SUBSTRING(REGEXP_REPLACE(""PhoneNumber"", '[^0-9]', '', 'g') FROM 4)
					WHEN LENGTH(REGEXP_REPLACE(""PhoneNumber"", '[^0-9]', '', 'g')) = 10
						 AND LEFT(REGEXP_REPLACE(""PhoneNumber"", '[^0-9]', '', 'g'), 1) <> '0'
						THEN '0' || REGEXP_REPLACE(""PhoneNumber"", '[^0-9]', '', 'g')
					WHEN REGEXP_REPLACE(""PhoneNumber"", '[^0-9]', '', 'g') = ''
						THEN NULL
					ELSE REGEXP_REPLACE(""PhoneNumber"", '[^0-9]', '', 'g')
				END
				WHERE ""PhoneNumber"" IS NOT NULL;

				-- 3. Deduplicate any pre-existing duplicate phone numbers (prefer phone-only accounts, then oldest account)
				WITH ranked_phones AS (
					SELECT ""Id"",
						   ROW_NUMBER() OVER (
							   PARTITION BY ""PhoneNumber""
							   ORDER BY
								   CASE WHEN LOWER(COALESCE(""Email"", '')) LIKE '%@student.trailblazer-academy.com' THEN 0 ELSE 1 END,
								   created_at ASC,
								   ""Id"" ASC
						   ) AS rn
					FROM ""AspNetUsers""
					WHERE ""PhoneNumber"" IS NOT NULL
				)
				UPDATE ""AspNetUsers"" u
				SET ""PhoneNumber"" = NULL
				FROM ranked_phones r
				WHERE u.""Id"" = r.""Id"" AND r.rn > 1;

				-- 4. Create filtered unique index on PhoneNumber (ignores NULLs)
				CREATE UNIQUE INDEX IF NOT EXISTS ""IX_AspNetUsers_PhoneNumber""
				ON ""AspNetUsers"" (""PhoneNumber"")
				WHERE ""PhoneNumber"" IS NOT NULL;
			");
		}

		/// <inheritdoc />
		protected override void Down(MigrationBuilder migrationBuilder)
		{
			migrationBuilder.DropIndex(
				name: "IX_AspNetUsers_PhoneNumber",
				table: "AspNetUsers");
		}
	}
}

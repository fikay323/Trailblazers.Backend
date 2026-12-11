using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trailblazers.Backend.Migrations
{
    /// <inheritdoc />
    public partial class AddQuickTestModeToExamSession : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "duration_minutes",
                table: "exam_sessions",
                type: "integer",
                nullable: false,
                defaultValue: 120);

            migrationBuilder.AddColumn<string>(
                name: "exam_mode",
                table: "exam_sessions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "FullMock");

            migrationBuilder.AddColumn<List<string>>(
                name: "selected_subjects",
                table: "exam_sessions",
                type: "text[]",
                nullable: false,
                defaultValueSql: "ARRAY[]::text[]");

            migrationBuilder.CreateIndex(
                name: "IX_exam_sessions_exam_mode",
                table: "exam_sessions",
                column: "exam_mode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_exam_sessions_exam_mode",
                table: "exam_sessions");

            migrationBuilder.DropColumn(
                name: "duration_minutes",
                table: "exam_sessions");

            migrationBuilder.DropColumn(
                name: "exam_mode",
                table: "exam_sessions");

            migrationBuilder.DropColumn(
                name: "selected_subjects",
                table: "exam_sessions");
        }
    }
}

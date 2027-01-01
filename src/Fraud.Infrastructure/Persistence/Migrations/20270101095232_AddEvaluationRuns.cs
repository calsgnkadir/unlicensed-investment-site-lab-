using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Fraud.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEvaluationRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evaluation_runs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    commit = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    config_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ablation = table.Column<bool>(type: "boolean", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: true),
                    is_rerun = table.Column<bool>(type: "boolean", nullable: false),
                    rerun_reason = table.Column<string>(type: "text", nullable: true),
                    brand_list_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_runs", x => x.id);
                    table.CheckConstraint("ck_evaluation_runs_commit", "commit ~ '^[0-9a-f]{40}$'");
                    table.CheckConstraint("ck_evaluation_runs_mode", "(mode = 'Locked' AND COALESCE(attempt >= 1, FALSE) AND NOT ablation) OR (mode = 'Historical' AND attempt IS NULL AND NOT is_rerun)");
                    table.CheckConstraint("ck_evaluation_runs_reason", "is_rerun = (rerun_reason IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "locked_run_report",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    stored_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    commit = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    config_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    report = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_locked_run_report", x => x.id);
                    table.CheckConstraint("ck_locked_run_report_single", "id = 1");
                });

            migrationBuilder.CreateIndex(
                name: "ux_evaluation_runs_attempt",
                table: "evaluation_runs",
                column: "attempt",
                unique: true,
                filter: "attempt IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "evaluation_runs");

            migrationBuilder.DropTable(
                name: "locked_run_report");
        }
    }
}

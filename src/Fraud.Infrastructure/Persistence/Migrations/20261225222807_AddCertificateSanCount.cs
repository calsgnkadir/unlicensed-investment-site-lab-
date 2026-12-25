using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fraud.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCertificateSanCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "san_checked_at",
                table: "certificates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "san_name_count",
                table: "certificates",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "san_registrable_domain_count",
                table: "certificates",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "san_status",
                table: "certificates",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_certificates_san_checked",
                table: "certificates",
                sql: "(san_status IS NULL) = (san_checked_at IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_certificates_san_count",
                table: "certificates",
                sql: "COALESCE(san_status = 'Known', FALSE) = (san_name_count IS NOT NULL) AND (san_name_count IS NULL OR san_name_count > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_certificates_san_registrable",
                table: "certificates",
                sql: "san_registrable_domain_count IS NULL OR (san_name_count IS NOT NULL AND san_registrable_domain_count BETWEEN 1 AND san_name_count)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_certificates_san_checked",
                table: "certificates");

            migrationBuilder.DropCheckConstraint(
                name: "ck_certificates_san_count",
                table: "certificates");

            migrationBuilder.DropCheckConstraint(
                name: "ck_certificates_san_registrable",
                table: "certificates");

            migrationBuilder.DropColumn(
                name: "san_checked_at",
                table: "certificates");

            migrationBuilder.DropColumn(
                name: "san_name_count",
                table: "certificates");

            migrationBuilder.DropColumn(
                name: "san_registrable_domain_count",
                table: "certificates");

            migrationBuilder.DropColumn(
                name: "san_status",
                table: "certificates");
        }
    }
}

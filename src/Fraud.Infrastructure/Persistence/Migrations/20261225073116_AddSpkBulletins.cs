using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fraud.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSpkBulletins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "spk_bulletins",
                columns: table => new
                {
                    number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    listing_date = table.Column<DateOnly>(type: "date", nullable: true),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_listed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    backfill = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    last_error_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    byte_count = table.Column<long>(type: "bigint", nullable: true),
                    etag = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    last_modified = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    header_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    header_date = table.Column<DateOnly>(type: "date", nullable: true),
                    page_count = table.Column<int>(type: "integer", nullable: true),
                    candidate_count = table.Column<int>(type: "integer", nullable: false),
                    review_reasons = table.Column<int>(type: "integer", nullable: false),
                    extracted_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    extracted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    candidate_file_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    content_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    downloaded_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_spk_bulletins", x => x.number);
                    table.CheckConstraint("ck_spk_bulletins_counts", "candidate_count >= 0 AND (page_count IS NULL OR page_count >= 0)");
                    table.CheckConstraint("ck_spk_bulletins_number", "number = year::text || '/' || sequence::text");
                    table.CheckConstraint("ck_spk_bulletins_sequence", "sequence >= 1");
                    table.CheckConstraint("ck_spk_bulletins_sha", "sha256 IS NULL OR sha256 ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_spk_bulletins_url", "url ~ '^https://(www\\.)?spk\\.gov\\.tr/'");
                });

            migrationBuilder.CreateIndex(
                name: "ux_spk_bulletins_year_sequence",
                table: "spk_bulletins",
                columns: new[] { "year", "sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "spk_bulletins");
        }
    }
}

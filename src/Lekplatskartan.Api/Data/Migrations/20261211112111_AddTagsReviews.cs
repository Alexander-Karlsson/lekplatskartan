using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Lekplatskartan.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTagsReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "slug",
                table: "municipalities",
                type: "text",
                nullable: false,
                computedColumnSql: "CASE code\n    WHEN '1487' THEN 'vanersborg'\n    WHEN '1488' THEN 'trollhattan'\n    ELSE COALESCE(NULLIF(trim(both '-' from regexp_replace(\n        translate(lower(regexp_replace(name, ' (kommun|stad)$', '', 'i')), 'åäöéü', 'aaoeu'),\n        '[^a-z0-9]+', '-', 'g')), ''), trim(code))\nEND",
                stored: true);

            migrationBuilder.CreateTable(
                name: "place_aggregates",
                columns: table => new
                {
                    place_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rating_avg = table.Column<decimal>(type: "numeric(4,3)", precision: 4, scale: 3, nullable: true),
                    rating_count = table.Column<int>(type: "integer", nullable: false),
                    tag_consensus = table.Column<string>(type: "jsonb", nullable: false),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_place_aggregates", x => x.place_id);
                    table.ForeignKey(
                        name: "FK_place_aggregates_places_place_id",
                        column: x => x.place_id,
                        principalTable: "places",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reviews",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    place_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rating = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    visited_on = table.Column<DateOnly>(type: "date", nullable: true),
                    child_age_group = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reviews", x => x.id);
                    table.CheckConstraint("ck_reviews_child_age_group", "child_age_group IN ('0_2', '2_4', '5_plus', 'mixed')");
                    table.CheckConstraint("ck_reviews_rating", "rating BETWEEN 1 AND 5");
                    table.CheckConstraint("ck_reviews_status", "status IN ('published', 'hidden')");
                    table.ForeignKey(
                        name: "FK_reviews_places_place_id",
                        column: x => x.place_id,
                        principalTable: "places",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_reviews_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tags",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    label_sv = table.Column<string>(type: "text", nullable: false),
                    label_en = table.Column<string>(type: "text", nullable: false),
                    group = table.Column<string>(type: "text", nullable: false),
                    value_type = table.Column<string>(type: "text", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tags", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "tag_votes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    place_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tag_key = table.Column<string>(type: "text", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    value = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tag_votes", x => x.id);
                    table.CheckConstraint("ck_tag_votes_value", "value IN ('yes', 'no', 'unknown')");
                    table.ForeignKey(
                        name: "FK_tag_votes_places_place_id",
                        column: x => x.place_id,
                        principalTable: "places",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_tag_votes_tags_tag_key",
                        column: x => x.tag_key,
                        principalTable: "tags",
                        principalColumn: "key",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tag_votes_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "tags",
                columns: new[] { "key", "group", "label_en", "label_sv", "sort_order", "value_type" },
                values: new object[,]
                {
                    { "accessible", "Tillgänglighet", "Accessible", "Tillgänglig", 8, "boolean" },
                    { "age_0_2", "Ålder", "Age 0–2", "Ålder 0–2", 5, "boolean" },
                    { "age_2_4", "Ålder", "Age 2–4", "Ålder 2–4", 6, "boolean" },
                    { "age_5_plus", "Ålder", "Age 5+", "Ålder 5+", 7, "boolean" },
                    { "benches", "Faciliteter", "Seating", "Sittplatser", 14, "boolean" },
                    { "cafe_nearby", "Faciliteter", "Café nearby", "Café i närheten", 4, "boolean" },
                    { "climbing", "Utrustning", "Climbing frame", "Klätterställning", 13, "boolean" },
                    { "fenced", "Faciliteter", "Fenced", "Inhägnad", 1, "boolean" },
                    { "lit", "Tillgänglighet", "Lighting", "Belysning", 16, "boolean" },
                    { "parking", "Tillgänglighet", "Parking nearby", "Parkering nära", 15, "boolean" },
                    { "sandbox", "Utrustning", "Sandbox", "Sandlåda", 10, "boolean" },
                    { "shade", "Faciliteter", "Shade", "Skugga", 3, "boolean" },
                    { "slide", "Utrustning", "Slide", "Rutschkana", 12, "boolean" },
                    { "splash_pad", "Utrustning", "Splash pad", "Vattenlek", 11, "boolean" },
                    { "swings", "Utrustning", "Swings", "Gungor", 9, "boolean" },
                    { "toilet", "Faciliteter", "Toilet", "Toalett", 2, "boolean" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_places_municipality_code_status",
                table: "places",
                columns: new[] { "municipality_code", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_municipalities_slug",
                table: "municipalities",
                column: "slug");

            migrationBuilder.CreateIndex(
                name: "IX_place_aggregates_rating_avg",
                table: "place_aggregates",
                column: "rating_avg",
                filter: "rating_count > 0");

            migrationBuilder.CreateIndex(
                name: "IX_reviews_place_id_created_at_id",
                table: "reviews",
                columns: new[] { "place_id", "created_at", "id" },
                descending: new[] { false, true, true },
                filter: "status = 'published'");

            migrationBuilder.CreateIndex(
                name: "IX_reviews_place_id_user_id",
                table: "reviews",
                columns: new[] { "place_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reviews_user_id",
                table: "reviews",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_tag_votes_place_id_tag_key_user_id",
                table: "tag_votes",
                columns: new[] { "place_id", "tag_key", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tag_votes_tag_key",
                table: "tag_votes",
                column: "tag_key");

            migrationBuilder.CreateIndex(
                name: "IX_tag_votes_user_id",
                table: "tag_votes",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "place_aggregates");

            migrationBuilder.DropTable(
                name: "reviews");

            migrationBuilder.DropTable(
                name: "tag_votes");

            migrationBuilder.DropTable(
                name: "tags");

            migrationBuilder.DropIndex(
                name: "IX_places_municipality_code_status",
                table: "places");

            migrationBuilder.DropIndex(
                name: "IX_municipalities_slug",
                table: "municipalities");

            migrationBuilder.DropColumn(
                name: "slug",
                table: "municipalities");
        }
    }
}

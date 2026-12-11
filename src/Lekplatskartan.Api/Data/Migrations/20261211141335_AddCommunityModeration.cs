using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Lekplatskartan.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCommunityModeration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reviews_status",
                table: "reviews");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reviews_status",
                table: "reviews",
                sql: "status IN ('published', 'hidden', 'temporarily_hidden')");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "banned_until",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "temporarily_hidden",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Point>(
                name: "imported_location",
                table: "places",
                type: "geography(Point,4326)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "imported_name",
                table: "places",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "moderation_hidden",
                table: "places",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "edit_suggestions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    place_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    match_key = table.Column<string>(type: "text", nullable: false),
                    comment = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_edit_suggestions", x => x.id);
                    table.ForeignKey(
                        name: "FK_edit_suggestions_places_place_id",
                        column: x => x.place_id,
                        principalTable: "places",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_edit_suggestions_users_reviewed_by",
                        column: x => x.reviewed_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_edit_suggestions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "moderation_actions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "text", nullable: false),
                    target_type = table.Column<string>(type: "text", nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    details = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_moderation_actions", x => x.id);
                    table.ForeignKey(
                        name: "FK_moderation_actions_users_actor_id",
                        column: x => x.actor_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    link = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_notifications_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "place_submissions",
                columns: table => new
                {
                    place_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_place_submissions", x => x.place_id);
                    table.ForeignKey(
                        name: "FK_place_submissions_places_place_id",
                        column: x => x.place_id,
                        principalTable: "places",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_place_submissions_users_reviewed_by",
                        column: x => x.reviewed_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_place_submissions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_type = table.Column<string>(type: "text", nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_owner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reporter_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reporter_email = table.Column<string>(type: "text", nullable: true),
                    content_url = table.Column<string>(type: "text", nullable: true),
                    declaration = table.Column<bool>(type: "boolean", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    text = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    handled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    handled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    statement_of_reasons = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reports", x => x.id);
                    table.ForeignKey(
                        name: "FK_reports_users_handled_by",
                        column: x => x.handled_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_reports_users_reporter_id",
                        column: x => x.reporter_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_reports_users_target_owner_id",
                        column: x => x.target_owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_places_created_by",
                table: "places",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_edit_suggestions_place_id_status_kind_match_key",
                table: "edit_suggestions",
                columns: new[] { "place_id", "status", "kind", "match_key" });

            migrationBuilder.CreateIndex(
                name: "IX_edit_suggestions_reviewed_by",
                table: "edit_suggestions",
                column: "reviewed_by");

            migrationBuilder.CreateIndex(
                name: "IX_edit_suggestions_status_created_at",
                table: "edit_suggestions",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_edit_suggestions_user_id",
                table: "edit_suggestions",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_moderation_actions_actor_id",
                table: "moderation_actions",
                column: "actor_id");

            migrationBuilder.CreateIndex(
                name: "IX_moderation_actions_created_at_id",
                table: "moderation_actions",
                columns: new[] { "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_moderation_actions_target_type_target_id_created_at",
                table: "moderation_actions",
                columns: new[] { "target_type", "target_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_user_id_read_at_created_at",
                table: "notifications",
                columns: new[] { "user_id", "read_at", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_place_submissions_reviewed_by",
                table: "place_submissions",
                column: "reviewed_by");

            migrationBuilder.CreateIndex(
                name: "IX_place_submissions_status_created_at",
                table: "place_submissions",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_place_submissions_user_id",
                table: "place_submissions",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_reports_handled_by",
                table: "reports",
                column: "handled_by");

            migrationBuilder.CreateIndex(
                name: "IX_reports_reporter_id",
                table: "reports",
                column: "reporter_id");

            migrationBuilder.CreateIndex(
                name: "IX_reports_status_target_type_target_id",
                table: "reports",
                columns: new[] { "status", "target_type", "target_id" });

            migrationBuilder.CreateIndex(
                name: "IX_reports_target_owner_id",
                table: "reports",
                column: "target_owner_id");

            migrationBuilder.CreateIndex(
                name: "IX_reports_target_type_target_id_reporter_id",
                table: "reports",
                columns: new[] { "target_type", "target_id", "reporter_id" },
                unique: true,
                filter: "reporter_id IS NOT NULL");

            migrationBuilder.Sql("""
                INSERT INTO reports (id, target_type, target_id, target_owner_id, reporter_id,
                    declaration, reason, text, status, created_at)
                SELECT r.id, 'photo', r.photo_id, p.user_id,
                    CASE WHEN row_number() OVER (PARTITION BY r.photo_id, r.user_id ORDER BY r.created_at, r.id) = 1
                        THEN r.user_id END,
                    false, CASE WHEN r.reason = 'mitt_foto' THEN 'upphovsratt' ELSE r.reason END,
                    r.text, 'open', r.created_at
                FROM photo_reports r JOIN photos p ON p.id = r.photo_id
                """);
            migrationBuilder.DropTable(name: "photo_reports");

            migrationBuilder.Sql("""
                UPDATE places SET created_by = NULL
                WHERE created_by IS NOT NULL AND NOT EXISTS (SELECT 1 FROM users WHERE users.id = places.created_by)
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_places_users_created_by",
                table: "places",
                column: "created_by",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_places_users_created_by",
                table: "places");

            migrationBuilder.DropTable(
                name: "edit_suggestions");

            migrationBuilder.DropTable(
                name: "moderation_actions");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "place_submissions");

            migrationBuilder.DropIndex(
                name: "IX_places_created_by",
                table: "places");

            migrationBuilder.DropColumn(
                name: "banned_until",
                table: "users");

            migrationBuilder.DropColumn(
                name: "temporarily_hidden",
                table: "users");

            migrationBuilder.Sql("""
                UPDATE places SET name = coalesce(imported_name, name), location = coalesce(imported_location, location),
                    status = CASE WHEN status = 'temporarily_hidden' THEN 'hidden' ELSE status END
                """);
            migrationBuilder.Sql("UPDATE reviews SET status = 'hidden' WHERE status = 'temporarily_hidden'");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reviews_status",
                table: "reviews");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reviews_status",
                table: "reviews",
                sql: "status IN ('published', 'hidden')");

            migrationBuilder.DropColumn(
                name: "imported_location",
                table: "places");

            migrationBuilder.DropColumn(
                name: "imported_name",
                table: "places");

            migrationBuilder.DropColumn(
                name: "moderation_hidden",
                table: "places");

            migrationBuilder.CreateTable(
                name: "photo_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    photo_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    text = table.Column<string>(type: "text", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_photo_reports", x => x.id);
                    table.ForeignKey(
                        name: "FK_photo_reports_photos_photo_id",
                        column: x => x.photo_id,
                        principalTable: "photos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_photo_reports_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.Sql("""
                INSERT INTO photo_reports (id, photo_id, user_id, reason, text, created_at)
                SELECT r.id, r.target_id, r.reporter_id,
                    CASE WHEN r.reason = 'upphovsratt' THEN 'mitt_foto'
                         WHEN r.reason IN ('visar_barn', 'olampligt') THEN r.reason
                         ELSE 'annat' END,
                    r.text, r.created_at
                FROM reports r JOIN photos p ON p.id = r.target_id WHERE r.target_type = 'photo'
                """);
            migrationBuilder.DropTable(name: "reports");

            migrationBuilder.CreateIndex(
                name: "IX_photo_reports_photo_id",
                table: "photo_reports",
                column: "photo_id");

            migrationBuilder.CreateIndex(
                name: "IX_photo_reports_user_id",
                table: "photo_reports",
                column: "user_id");
        }
    }
}

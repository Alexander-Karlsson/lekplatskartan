using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lekplatskartan.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "photo_blob_deletions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    photo_key = table.Column<Guid>(type: "uuid", nullable: false),
                    object_key = table.Column<string>(type: "text", nullable: false),
                    @public = table.Column<bool>(name: "public", type: "boolean", nullable: false),
                    retry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_photo_blob_deletions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "photo_uploads",
                columns: table => new
                {
                    key = table.Column<Guid>(type: "uuid", nullable: false),
                    place_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_type = table.Column<string>(type: "text", nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_photo_uploads", x => x.key);
                    table.ForeignKey(
                        name: "FK_photo_uploads_places_place_id",
                        column: x => x.place_id,
                        principalTable: "places",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_photo_uploads_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "photos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    place_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    review_id = table.Column<Guid>(type: "uuid", nullable: true),
                    upload_key = table.Column<Guid>(type: "uuid", nullable: false),
                    storage_key = table.Column<Guid>(type: "uuid", nullable: false),
                    review_revision = table.Column<int>(type: "integer", nullable: false),
                    publication = table.Column<Guid>(type: "uuid", nullable: false),
                    width = table.Column<int>(type: "integer", nullable: true),
                    height = table.Column<int>(type: "integer", nullable: true),
                    blurhash = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    face_detected = table.Column<bool>(type: "boolean", nullable: true),
                    flags = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    moderated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    moderated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "text", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    retry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    content_type = table.Column<string>(type: "text", nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_photos", x => x.id);
                    table.CheckConstraint("ck_photos_status", "status IN ('pending', 'processing', 'approved', 'rejected', 'hidden')");
                    table.ForeignKey(
                        name: "FK_photos_places_place_id",
                        column: x => x.place_id,
                        principalTable: "places",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_photos_reviews_review_id",
                        column: x => x.review_id,
                        principalTable: "reviews",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_photos_users_moderated_by",
                        column: x => x.moderated_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_photos_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "photo_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    photo_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: false),
                    text = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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

            migrationBuilder.CreateIndex(
                name: "IX_photo_blob_deletions_photo_key",
                table: "photo_blob_deletions",
                column: "photo_key");

            migrationBuilder.CreateIndex(
                name: "IX_photo_reports_photo_id",
                table: "photo_reports",
                column: "photo_id");

            migrationBuilder.CreateIndex(
                name: "IX_photo_reports_user_id",
                table: "photo_reports",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_photo_uploads_expires_at",
                table: "photo_uploads",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "IX_photo_uploads_place_id",
                table: "photo_uploads",
                column: "place_id");

            migrationBuilder.CreateIndex(
                name: "IX_photo_uploads_user_id",
                table: "photo_uploads",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_photos_moderated_by",
                table: "photos",
                column: "moderated_by");

            migrationBuilder.CreateIndex(
                name: "IX_photos_place_id_status_created_at",
                table: "photos",
                columns: new[] { "place_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_photos_review_id",
                table: "photos",
                column: "review_id");

            migrationBuilder.CreateIndex(
                name: "IX_photos_status_created_at",
                table: "photos",
                columns: new[] { "status", "created_at" },
                filter: "processed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_photos_storage_key",
                table: "photos",
                column: "storage_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_photos_upload_key",
                table: "photos",
                column: "upload_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_photos_user_id_status",
                table: "photos",
                columns: new[] { "user_id", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "photo_blob_deletions");

            migrationBuilder.DropTable(
                name: "photo_reports");

            migrationBuilder.DropTable(
                name: "photo_uploads");

            migrationBuilder.DropTable(
                name: "photos");
        }
    }
}

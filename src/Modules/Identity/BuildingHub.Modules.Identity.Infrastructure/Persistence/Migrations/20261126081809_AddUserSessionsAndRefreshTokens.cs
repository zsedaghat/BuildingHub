using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildingHub.Modules.Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserSessionsAndRefreshTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_sessions",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_type = table.Column<int>(type: "integer", nullable: false),
                    device_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    absolute_expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    revoked_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revocation_reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_sessions", x => x.id);
                    table.CheckConstraint("ck_user_sessions_client_type", "client_type IN (1, 2)");
                    table.CheckConstraint("ck_user_sessions_expiration", "absolute_expires_at_utc > created_at_utc");
                    table.CheckConstraint("ck_user_sessions_last_seen", "last_seen_at_utc >= created_at_utc");
                    table.CheckConstraint("ck_user_sessions_revocation", "revoked_at_utc IS NULL OR revoked_at_utc >= created_at_utc");
                    table.CheckConstraint("ck_user_sessions_revocation_reason", "revocation_reason IS NULL OR revoked_at_utc IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_user_sessions_AspNetUsers_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refresh_tokens",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    consumed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revoked_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    replaced_by_token_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refresh_tokens", x => x.id);
                    table.UniqueConstraint("AK_refresh_tokens_session_id_id", x => new { x.session_id, x.id });
                    table.CheckConstraint("ck_refresh_tokens_consumption", "consumed_at_utc IS NULL OR (consumed_at_utc >= created_at_utc AND consumed_at_utc < expires_at_utc)");
                    table.CheckConstraint("ck_refresh_tokens_expiration", "expires_at_utc > created_at_utc");
                    table.CheckConstraint("ck_refresh_tokens_hash", "token_hash ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_refresh_tokens_replacement", "replaced_by_token_id IS NULL OR consumed_at_utc IS NOT NULL");
                    table.CheckConstraint("ck_refresh_tokens_revocation", "revoked_at_utc IS NULL OR revoked_at_utc >= created_at_utc");
                    table.CheckConstraint("ck_refresh_tokens_self_replacement", "replaced_by_token_id IS NULL OR replaced_by_token_id <> id");
                    table.ForeignKey(
                        name: "FK_refresh_tokens_refresh_tokens_session_id_replaced_by_token_~",
                        columns: x => new { x.session_id, x.replaced_by_token_id },
                        principalSchema: "identity",
                        principalTable: "refresh_tokens",
                        principalColumns: new[] { "session_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_refresh_tokens_user_sessions_session_id",
                        column: x => x.session_id,
                        principalSchema: "identity",
                        principalTable: "user_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_expiration",
                schema: "identity",
                table: "refresh_tokens",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_session_id",
                schema: "identity",
                table: "refresh_tokens",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_session_id_replaced_by_token_id",
                schema: "identity",
                table: "refresh_tokens",
                columns: new[] { "session_id", "replaced_by_token_id" });

            migrationBuilder.CreateIndex(
                name: "ux_refresh_tokens_hash",
                schema: "identity",
                table: "refresh_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_refresh_tokens_replacement",
                schema: "identity",
                table: "refresh_tokens",
                column: "replaced_by_token_id",
                unique: true,
                filter: "replaced_by_token_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_refresh_tokens_unconsumed",
                schema: "identity",
                table: "refresh_tokens",
                column: "session_id",
                unique: true,
                filter: "consumed_at_utc IS NULL AND revoked_at_utc IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_expiration",
                schema: "identity",
                table: "user_sessions",
                column: "absolute_expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_not_revoked",
                schema: "identity",
                table: "user_sessions",
                column: "user_id",
                filter: "revoked_at_utc IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_user_id",
                schema: "identity",
                table: "user_sessions",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "refresh_tokens",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "user_sessions",
                schema: "identity");
        }
    }
}

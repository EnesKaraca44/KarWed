using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace dugunsalonu.Migrations
{
    /// <inheritdoc />
    public partial class ProfessionalOverhaul : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Kolonlar nvarchar(max)'tan sınırlı uzunluğa indirildiği için mevcut uzun değerler önce kırpılır
            // (aksi halde ALTER COLUMN "String or binary data would be truncated" hatasıyla durur).
            migrationBuilder.Sql("UPDATE [GuestEntries] SET [GuestName] = LEFT([GuestName], 60) WHERE LEN([GuestName]) > 60;");
            migrationBuilder.Sql("UPDATE [GuestEntries] SET [Message] = LEFT([Message], 1000) WHERE LEN([Message]) > 1000;");
            migrationBuilder.Sql("UPDATE [GuestEntries] SET [GuestSessionId] = LEFT([GuestSessionId], 64) WHERE LEN([GuestSessionId]) > 64;");
            migrationBuilder.Sql("UPDATE [WeddingEvents] SET [CoupleName] = LEFT([CoupleName], 100) WHERE LEN([CoupleName]) > 100;");
            migrationBuilder.Sql("UPDATE [WeddingEvents] SET [SalonName] = LEFT([SalonName], 150) WHERE LEN([SalonName]) > 150;");
            migrationBuilder.Sql("UPDATE [WeddingEvents] SET [ThemeColor] = '#D4AF37' WHERE [ThemeColor] IS NULL OR LEN([ThemeColor]) > 9;");
            // Slug benzersiz indeks alacak: olası kopyalara ek getirilir.
            migrationBuilder.Sql(@"WITH d AS (SELECT [Id], [Slug], ROW_NUMBER() OVER (PARTITION BY [Slug] ORDER BY [CreatedAt]) AS rn FROM [WeddingEvents])
                UPDATE w SET w.[Slug] = LEFT(w.[Slug], 100) + '-' + LEFT(CONVERT(nvarchar(36), w.[Id]), 8)
                FROM [WeddingEvents] w JOIN d ON d.[Id] = w.[Id] WHERE d.rn > 1;");
            migrationBuilder.Sql("UPDATE [WeddingEvents] SET [Slug] = LEFT([Slug], 120) WHERE LEN([Slug]) > 120;");

            migrationBuilder.DropIndex(
                name: "IX_GuestEntries_EventId",
                table: "GuestEntries");

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "WeddingEvents",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ThemeColor",
                table: "WeddingEvents",
                type: "nvarchar(9)",
                maxLength: 9,
                nullable: false,
                defaultValue: "#D4AF37",
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "WeddingEvents",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "SalonName",
                table: "WeddingEvents",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "LogoUrl",
                table: "WeddingEvents",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CoupleName",
                table: "WeddingEvents",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<bool>(
                name: "AllowMessages",
                table: "WeddingEvents",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "EventType",
                table: "WeddingEvents",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "Wedding");

            migrationBuilder.AddColumn<bool>(
                name: "RequireModeration",
                table: "WeddingEvents",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "WelcomeMessage",
                table: "WeddingEvents",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "PhotoPath",
                table: "GuestEntries",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Message",
                table: "GuestEntries",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "GuestSessionId",
                table: "GuestEntries",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "GuestName",
                table: "GuestEntries",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ThumbnailPath",
                table: "GuestEntries",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PaymentRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Plan = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ProviderReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CardLast4 = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AppliedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentRecords", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WeddingEvents_Slug",
                table: "WeddingEvents",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WeddingEvents_UserId",
                table: "WeddingEvents",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_GuestEntries_EventId_IsApproved_UploadedAt",
                table: "GuestEntries",
                columns: new[] { "EventId", "IsApproved", "UploadedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRecords_EventId",
                table: "PaymentRecords",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRecords_UserId",
                table: "PaymentRecords",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentRecords");

            migrationBuilder.DropIndex(
                name: "IX_WeddingEvents_Slug",
                table: "WeddingEvents");

            migrationBuilder.DropIndex(
                name: "IX_WeddingEvents_UserId",
                table: "WeddingEvents");

            migrationBuilder.DropIndex(
                name: "IX_GuestEntries_EventId_IsApproved_UploadedAt",
                table: "GuestEntries");

            migrationBuilder.DropColumn(
                name: "AllowMessages",
                table: "WeddingEvents");

            migrationBuilder.DropColumn(
                name: "EventType",
                table: "WeddingEvents");

            migrationBuilder.DropColumn(
                name: "RequireModeration",
                table: "WeddingEvents");

            migrationBuilder.DropColumn(
                name: "WelcomeMessage",
                table: "WeddingEvents");

            migrationBuilder.DropColumn(
                name: "ThumbnailPath",
                table: "GuestEntries");

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "WeddingEvents",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)",
                oldMaxLength: 450,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ThemeColor",
                table: "WeddingEvents",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(9)",
                oldMaxLength: 9,
                oldDefaultValue: "#D4AF37");

            migrationBuilder.AlterColumn<string>(
                name: "Slug",
                table: "WeddingEvents",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "SalonName",
                table: "WeddingEvents",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(150)",
                oldMaxLength: 150,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "LogoUrl",
                table: "WeddingEvents",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CoupleName",
                table: "WeddingEvents",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "PhotoPath",
                table: "GuestEntries",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Message",
                table: "GuestEntries",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "GuestSessionId",
                table: "GuestEntries",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "GuestName",
                table: "GuestEntries",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(60)",
                oldMaxLength: 60,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GuestEntries_EventId",
                table: "GuestEntries",
                column: "EventId");
        }
    }
}

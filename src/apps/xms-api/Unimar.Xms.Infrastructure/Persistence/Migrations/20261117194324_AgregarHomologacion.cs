using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Unimar.Xms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarHomologacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "xms_homologation");

            migrationBuilder.CreateTable(
                name: "Equivalences",
                schema: "xms_homologation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdapterCode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Kind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    SilCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TargetCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TargetName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Equivalences", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Locations",
                schema: "xms_homologation",
                columns: table => new
                {
                    PlaceCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Ubigeo = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Latitude = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Longitude = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    ErpCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Locations", x => x.PlaceCode);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Equivalences_Adapter_Kind_Sil",
                schema: "xms_homologation",
                table: "Equivalences",
                columns: new[] { "AdapterCode", "Kind", "SilCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Equivalences",
                schema: "xms_homologation");

            migrationBuilder.DropTable(
                name: "Locations",
                schema: "xms_homologation");
        }
    }
}

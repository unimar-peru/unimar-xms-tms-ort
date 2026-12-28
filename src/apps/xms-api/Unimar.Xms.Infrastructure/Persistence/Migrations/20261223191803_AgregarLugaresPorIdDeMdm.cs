using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Unimar.Xms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarLugaresPorIdDeMdm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MdmLocations",
                schema: "xms_homologation",
                columns: table => new
                {
                    MdmReferenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerReferenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlaceCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Ubigeo = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Latitude = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Longitude = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MdmLocations", x => x.MdmReferenceId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MdmLocations_PlaceCode",
                schema: "xms_homologation",
                table: "MdmLocations",
                column: "PlaceCode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MdmLocations",
                schema: "xms_homologation");
        }
    }
}

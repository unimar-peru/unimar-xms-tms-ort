using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Unimar.Xms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarMapeosClienteTransportistaOrt06 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "xms_lgw_ort06");

            migrationBuilder.CreateTable(
                name: "Sil_Logaware_Clientes",
                schema: "xms_lgw_ort06",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SilCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    SilTaxId = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true, collation: "Latin1_General_100_BIN2"),
                    TargetDocument = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    TargetErpCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    TargetName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sil_Logaware_Clientes", x => x.Id);
                    table.CheckConstraint("CK_Sil_Logaware_Clientes_Llave", "[SilCode] IS NOT NULL OR [SilTaxId] IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "Sil_Logaware_Transportistas",
                schema: "xms_lgw_ort06",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SilCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    SilTaxId = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true, collation: "Latin1_General_100_BIN2"),
                    TargetDocument = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    TargetErpCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    TargetName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sil_Logaware_Transportistas", x => x.Id);
                    table.CheckConstraint("CK_Sil_Logaware_Transportistas_Llave", "[SilCode] IS NOT NULL OR [SilTaxId] IS NOT NULL");
                });

            migrationBuilder.CreateIndex(
                name: "UX_Sil_Logaware_Clientes_SilCode",
                schema: "xms_lgw_ort06",
                table: "Sil_Logaware_Clientes",
                column: "SilCode",
                unique: true,
                filter: "[SilCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Sil_Logaware_Clientes_SilTaxId",
                schema: "xms_lgw_ort06",
                table: "Sil_Logaware_Clientes",
                column: "SilTaxId",
                unique: true,
                filter: "[SilTaxId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Sil_Logaware_Transportistas_SilCode",
                schema: "xms_lgw_ort06",
                table: "Sil_Logaware_Transportistas",
                column: "SilCode",
                unique: true,
                filter: "[SilCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Sil_Logaware_Transportistas_SilTaxId",
                schema: "xms_lgw_ort06",
                table: "Sil_Logaware_Transportistas",
                column: "SilTaxId",
                unique: true,
                filter: "[SilTaxId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Sil_Logaware_Clientes",
                schema: "xms_lgw_ort06");

            migrationBuilder.DropTable(
                name: "Sil_Logaware_Transportistas",
                schema: "xms_lgw_ort06");
        }
    }
}

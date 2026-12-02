using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Unimar.Xms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarClienteDeLaAnulacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Caller",
                schema: "xms_correlation",
                table: "Cancellations",
                type: "varchar(100)",
                unicode: false,
                maxLength: 100,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Caller",
                schema: "xms_correlation",
                table: "Cancellations");
        }
    }
}

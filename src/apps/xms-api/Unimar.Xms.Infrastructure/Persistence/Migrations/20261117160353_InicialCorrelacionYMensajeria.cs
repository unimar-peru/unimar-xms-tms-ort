using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Unimar.Xms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InicialCorrelacionYMensajeria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "xms_messaging");

            migrationBuilder.EnsureSchema(
                name: "xms_correlation");

            migrationBuilder.CreateTable(
                name: "InboxMessages",
                schema: "xms_messaging",
                columns: table => new
                {
                    Consumer = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboxMessages", x => new { x.Consumer, x.MessageId });
                });

            migrationBuilder.CreateTable(
                name: "OrderCorrelations",
                schema: "xms_correlation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdapterCode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    OrderId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TransactionId = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    ErpCodigo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    OrtNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    LastVersion = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RejectionCode = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AdapterFamily = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, computedColumnSql: "LEFT([AdapterCode], LEN([AdapterCode]) - 3)", stored: true),
                    AdapterSystem = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true, computedColumnSql: "LEFT([AdapterCode], CHARINDEX('-', [AdapterCode]) - 1)", stored: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderCorrelations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                schema: "xms_messaging",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Destination = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    MessageType = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    Topic = table.Column<string>(type: "varchar(249)", unicode: false, maxLength: 249, nullable: true),
                    MessageKey = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Payload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Headers = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DispatchedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => x.Sequence);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InboxMessages_ProcessedAt",
                schema: "xms_messaging",
                table: "InboxMessages",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_OrderCorrelations_Adapter_Erp",
                schema: "xms_correlation",
                table: "OrderCorrelations",
                columns: new[] { "AdapterCode", "ErpCodigo" },
                filter: "[ErpCodigo] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OrderCorrelations_Family",
                schema: "xms_correlation",
                table: "OrderCorrelations",
                column: "AdapterFamily");

            migrationBuilder.CreateIndex(
                name: "IX_OrderCorrelations_Transaction",
                schema: "xms_correlation",
                table: "OrderCorrelations",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "UX_OrderCorrelations_Adapter_Order",
                schema: "xms_correlation",
                table: "OrderCorrelations",
                columns: new[] { "AdapterCode", "OrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Dispatched",
                schema: "xms_messaging",
                table: "OutboxMessages",
                column: "DispatchedAt",
                filter: "[Status] = 'Dispatched'");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Failed",
                schema: "xms_messaging",
                table: "OutboxMessages",
                column: "Sequence",
                filter: "[Status] = 'Failed'");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_MessageId",
                schema: "xms_messaging",
                table: "OutboxMessages",
                column: "MessageId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Pending",
                schema: "xms_messaging",
                table: "OutboxMessages",
                columns: new[] { "NextAttemptAt", "Sequence" },
                filter: "[Status] = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InboxMessages",
                schema: "xms_messaging");

            migrationBuilder.DropTable(
                name: "OrderCorrelations",
                schema: "xms_correlation");

            migrationBuilder.DropTable(
                name: "OutboxMessages",
                schema: "xms_messaging");
        }
    }
}

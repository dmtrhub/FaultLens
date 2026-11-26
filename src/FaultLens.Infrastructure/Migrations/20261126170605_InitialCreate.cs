using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace FaultLens.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261126170605_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:vector", ",,");

        migrationBuilder.CreateTable(
            name: "incidents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                Severity = table.Column<int>(type: "integer", nullable: false),
                ServiceName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Environment = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                LinkedLogCount = table.Column<int>(type: "integer", nullable: false),
                RootCauseSummary = table.Column<string>(type: "text", nullable: true),
                TriageSummary = table.Column<string>(type: "text", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_incidents", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "log_entries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ServiceName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Environment = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Severity = table.Column<int>(type: "integer", nullable: false),
                Message = table.Column<string>(type: "text", nullable: false),
                StackTrace = table.Column<string>(type: "text", nullable: true),
                PayloadJson = table.Column<string>(type: "jsonb", nullable: true),
                FingerprintHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_log_entries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "release_deployments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ServiceName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Environment = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                CommitSha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ChangeSummary = table.Column<string>(type: "text", nullable: true),
                DeployedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_release_deployments", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "runbook_entries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Symptoms = table.Column<string>(type: "text", nullable: false),
                ResolutionSteps = table.Column<string>(type: "text", nullable: false),
                Embedding = table.Column<Vector>(type: "vector(1536)", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_runbook_entries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "incident_log_links",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IncidentId = table.Column<Guid>(type: "uuid", nullable: false),
                LogEntryId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_incident_log_links", x => x.Id);
                table.ForeignKey(
                    name: "FK_incident_log_links_incidents_IncidentId",
                    column: x => x.IncidentId,
                    principalTable: "incidents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_incident_log_links_log_entries_LogEntryId",
                    column: x => x.LogEntryId,
                    principalTable: "log_entries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_incident_log_links_IncidentId_LogEntryId",
            table: "incident_log_links",
            columns: new[] { "IncidentId", "LogEntryId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_incident_log_links_LogEntryId",
            table: "incident_log_links",
            column: "LogEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_incidents_Status_ServiceName_Environment",
            table: "incidents",
            columns: new[] { "Status", "ServiceName", "Environment" });

        migrationBuilder.CreateIndex(
            name: "IX_log_entries_FingerprintHash",
            table: "log_entries",
            column: "FingerprintHash");

        migrationBuilder.CreateIndex(
            name: "IX_log_entries_ServiceName_Environment_OccurredAt",
            table: "log_entries",
            columns: new[] { "ServiceName", "Environment", "OccurredAt" });

        migrationBuilder.CreateIndex(
            name: "IX_release_deployments_ServiceName_Environment_DeployedAt",
            table: "release_deployments",
            columns: new[] { "ServiceName", "Environment", "DeployedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_runbook_entries_Title",
            table: "runbook_entries",
            column: "Title");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "incident_log_links");

        migrationBuilder.DropTable(
            name: "release_deployments");

        migrationBuilder.DropTable(
            name: "runbook_entries");

        migrationBuilder.DropTable(
            name: "incidents");

        migrationBuilder.DropTable(
            name: "log_entries");

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:vector", ",,");
    }
}

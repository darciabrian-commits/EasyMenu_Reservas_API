using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyMenu.Reservas.API.Migrations
{
    /// <inheritdoc />
    public partial class ReservaDuracionEIdempotencia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (
                    SELECT 1
                    FROM [Reservas] AS r1
                    CROSS APPLY (VALUES (
                        DATEADD(
                            NANOSECOND,
                            DATEPART(NANOSECOND, r1.[HoraReserva]),
                            DATEADD(
                                SECOND,
                                DATEDIFF(SECOND, CONVERT(time, '00:00:00'), r1.[HoraReserva]),
                                CONVERT(datetime2, r1.[FechaReserva])))
                    )) AS s1([Inicio])
                    INNER JOIN [Reservas] AS r2
                        ON r2.[MesaId] = r1.[MesaId]
                       AND r2.[Id] > r1.[Id]
                       AND r2.[Estado] <> N'CANCELADA'
                    CROSS APPLY (VALUES (
                        DATEADD(
                            NANOSECOND,
                            DATEPART(NANOSECOND, r2.[HoraReserva]),
                            DATEADD(
                                SECOND,
                                DATEDIFF(SECOND, CONVERT(time, '00:00:00'), r2.[HoraReserva]),
                                CONVERT(datetime2, r2.[FechaReserva])))
                    )) AS s2([Inicio])
                    WHERE r1.[Estado] <> N'CANCELADA'
                      AND s1.[Inicio] < DATEADD(MINUTE, 90, s2.[Inicio])
                      AND DATEADD(MINUTE, 90, s1.[Inicio]) > s2.[Inicio]
                )
                    THROW 51002, N'Migración detenida: hay reservas históricas que se solapan al aplicar la duración de 90 minutos. Ejecute el preflight SQL incluido y resuelva cada caso explícitamente antes de reintentar.', 1;
                """);

            migrationBuilder.AddColumn<string>(
                name: "CodigoConsultaHash",
                table: "Reservas",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DuracionMinutos",
                table: "Reservas",
                type: "int",
                nullable: false,
                defaultValue: 90);

            migrationBuilder.CreateTable(
                name: "IdempotenciasReserva",
                columns: table => new
                {
                    ClaveHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    SolicitudHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ReservaId = table.Column<int>(type: "int", nullable: false),
                    FechaCreacion = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdempotenciasReserva", x => x.ClaveHash);
                    table.ForeignKey(
                        name: "FK_IdempotenciasReserva_Reservas_ReservaId",
                        column: x => x.ReservaId,
                        principalTable: "Reservas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Reservas_CodigoConsultaHash",
                table: "Reservas",
                column: "CodigoConsultaHash",
                unique: true,
                filter: "[CodigoConsultaHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_IdempotenciasReserva_ReservaId",
                table: "IdempotenciasReserva",
                column: "ReservaId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IdempotenciasReserva");

            migrationBuilder.DropIndex(
                name: "IX_Reservas_CodigoConsultaHash",
                table: "Reservas");

            migrationBuilder.DropColumn(
                name: "CodigoConsultaHash",
                table: "Reservas");

            migrationBuilder.DropColumn(
                name: "DuracionMinutos",
                table: "Reservas");
        }
    }
}

SET NOCOUNT ON;

;WITH ReservationStarts AS
(
    SELECT
        r.[Id],
        r.[MesaId],
        r.[FechaReserva],
        r.[HoraReserva],
        r.[Estado],
        DATEADD(
            NANOSECOND,
            DATEPART(NANOSECOND, r.[HoraReserva]),
            DATEADD(
                SECOND,
                DATEDIFF(SECOND, CONVERT(time, '00:00:00'), r.[HoraReserva]),
                CONVERT(datetime2, r.[FechaReserva]))) AS [InicioLocal]
    FROM [dbo].[Reservas] AS r
    WHERE r.[Estado] <> N'CANCELADA'
)
SELECT
    anterior.[Id] AS [ReservaAnteriorId],
    siguiente.[Id] AS [ReservaSiguienteId],
    anterior.[MesaId],
    anterior.[FechaReserva] AS [FechaAnterior],
    anterior.[HoraReserva] AS [HoraAnterior],
    siguiente.[FechaReserva] AS [FechaSiguiente],
    siguiente.[HoraReserva] AS [HoraSiguiente],
    anterior.[Estado] AS [EstadoAnterior],
    siguiente.[Estado] AS [EstadoSiguiente]
FROM ReservationStarts AS anterior
INNER JOIN ReservationStarts AS siguiente
    ON siguiente.[MesaId] = anterior.[MesaId]
   AND siguiente.[Id] > anterior.[Id]
WHERE anterior.[InicioLocal] < DATEADD(MINUTE, 90, siguiente.[InicioLocal])
  AND DATEADD(MINUTE, 90, anterior.[InicioLocal]) > siguiente.[InicioLocal]
ORDER BY anterior.[FechaReserva], anterior.[HoraReserva], anterior.[Id];

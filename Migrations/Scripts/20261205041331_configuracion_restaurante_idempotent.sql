IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014045424_InitialCreate'
)
BEGIN
    CREATE TABLE [Mesas] (
        [Id] int NOT NULL IDENTITY,
        [Numero] int NOT NULL,
        [Capacidad] int NOT NULL,
        [Activa] bit NOT NULL,
        [FechaCreacion] datetime2 NOT NULL,
        CONSTRAINT [PK_Mesas] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014045424_InitialCreate'
)
BEGIN
    CREATE TABLE [Reservas] (
        [Id] int NOT NULL IDENTITY,
        [NombreCliente] nvarchar(max) NOT NULL,
        [Telefono] nvarchar(max) NULL,
        [FechaReserva] date NOT NULL,
        [HoraReserva] time NOT NULL,
        [CantidadPersonas] int NOT NULL,
        [MesaId] int NOT NULL,
        [Estado] nvarchar(max) NOT NULL,
        [Observaciones] nvarchar(max) NULL,
        [FechaCreacion] datetime2 NOT NULL,
        CONSTRAINT [PK_Reservas] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Reservas_Mesas_MesaId] FOREIGN KEY ([MesaId]) REFERENCES [Mesas] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014045424_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Mesas_Numero] ON [Mesas] ([Numero]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014045424_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Reservas_MesaId] ON [Reservas] ([MesaId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014045424_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261014045424_InitialCreate', N'10.0.12');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261118010000_ReservaDisponibilidadActiva'
)
BEGIN
    IF EXISTS (
        SELECT 1
        FROM [Reservas]
        WHERE DATALENGTH([Estado]) > 40
    )
        THROW 51000, N'Migración cancelada: existe un estado de reserva de más de 20 caracteres. Revise los datos antes de continuar.', 1;

    IF EXISTS (
        SELECT 1
        FROM [Reservas]
        WHERE [Estado] <> N'CANCELADA'
        GROUP BY [MesaId], [FechaReserva], [HoraReserva]
        HAVING COUNT(*) > 1
    )
        THROW 51001, N'Migración cancelada: existen reservas activas duplicadas para una mesa, fecha y hora. Resuelva los registros conservando los datos antes de continuar.', 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261118010000_ReservaDisponibilidadActiva'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Reservas]') AND [c].[name] = N'Estado');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [Reservas] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [Reservas] ALTER COLUMN [Estado] nvarchar(20) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261118010000_ReservaDisponibilidadActiva'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Reservas_MesaId_FechaReserva_HoraReserva] ON [Reservas] ([MesaId], [FechaReserva], [HoraReserva]) WHERE [Estado] <> N''CANCELADA''');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261118010000_ReservaDisponibilidadActiva'
)
BEGIN
    DROP INDEX [IX_Reservas_MesaId] ON [Reservas];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261118010000_ReservaDisponibilidadActiva'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261118010000_ReservaDisponibilidadActiva', N'10.0.12');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205003135_ReservaDuracionEIdempotencia'
)
BEGIN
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
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205003135_ReservaDuracionEIdempotencia'
)
BEGIN
    ALTER TABLE [Reservas] ADD [CodigoConsultaHash] varchar(64) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205003135_ReservaDuracionEIdempotencia'
)
BEGIN
    ALTER TABLE [Reservas] ADD [DuracionMinutos] int NOT NULL DEFAULT 90;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205003135_ReservaDuracionEIdempotencia'
)
BEGIN
    CREATE TABLE [IdempotenciasReserva] (
        [ClaveHash] varchar(64) NOT NULL,
        [SolicitudHash] varchar(64) NOT NULL,
        [ReservaId] int NOT NULL,
        [FechaCreacion] datetime2 NOT NULL,
        CONSTRAINT [PK_IdempotenciasReserva] PRIMARY KEY ([ClaveHash]),
        CONSTRAINT [FK_IdempotenciasReserva_Reservas_ReservaId] FOREIGN KEY ([ReservaId]) REFERENCES [Reservas] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205003135_ReservaDuracionEIdempotencia'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Reservas_CodigoConsultaHash] ON [Reservas] ([CodigoConsultaHash]) WHERE [CodigoConsultaHash] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205003135_ReservaDuracionEIdempotencia'
)
BEGIN
    CREATE INDEX [IX_IdempotenciasReserva_ReservaId] ON [IdempotenciasReserva] ([ReservaId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205003135_ReservaDuracionEIdempotencia'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261205003135_ReservaDuracionEIdempotencia', N'10.0.12');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205041331_ConfiguracionRestaurante'
)
BEGIN
    CREATE TABLE [ConfiguracionRestaurante] (
        [Id] int NOT NULL IDENTITY,
        [HorariosSemanalesJson] nvarchar(max) NOT NULL,
        [HorariosEspecialesJson] nvarchar(max) NOT NULL,
        [DuracionReservaMinutos] int NOT NULL,
        [DuracionMaximaSesionConsumoMinutos] int NOT NULL,
        [VigenciaCodigoTemporalMinutos] int NOT NULL,
        [ToleranciaLlegadaTardiaMinutos] int NOT NULL,
        [ZonaHorariaId] nvarchar(64) NOT NULL,
        [ReservasPublicasHabilitadas] bit NOT NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_ConfiguracionRestaurante] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205041331_ConfiguracionRestaurante'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'HorariosSemanalesJson', N'HorariosEspecialesJson', N'DuracionReservaMinutos', N'DuracionMaximaSesionConsumoMinutos', N'VigenciaCodigoTemporalMinutos', N'ToleranciaLlegadaTardiaMinutos', N'ZonaHorariaId', N'ReservasPublicasHabilitadas') AND [object_id] = OBJECT_ID(N'[ConfiguracionRestaurante]'))
        SET IDENTITY_INSERT [ConfiguracionRestaurante] ON;
    EXEC(N'INSERT INTO [ConfiguracionRestaurante] ([Id], [HorariosSemanalesJson], [HorariosEspecialesJson], [DuracionReservaMinutos], [DuracionMaximaSesionConsumoMinutos], [VigenciaCodigoTemporalMinutos], [ToleranciaLlegadaTardiaMinutos], [ZonaHorariaId], [ReservasPublicasHabilitadas])
    VALUES (1, N''{"Sunday":[{"apertura":"10:00","cierre":"21:00"}],"Monday":[{"apertura":"10:00","cierre":"21:00"}],"Tuesday":[{"apertura":"10:00","cierre":"21:00"}],"Wednesday":[{"apertura":"10:00","cierre":"21:00"}],"Thursday":[{"apertura":"10:00","cierre":"21:00"}],"Friday":[{"apertura":"10:00","cierre":"21:00"}],"Saturday":[{"apertura":"10:00","cierre":"21:00"}]}'', N''{}'', 90, 120, 5, 15, N''America/El_Salvador'', CAST(0 AS bit))');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'HorariosSemanalesJson', N'HorariosEspecialesJson', N'DuracionReservaMinutos', N'DuracionMaximaSesionConsumoMinutos', N'VigenciaCodigoTemporalMinutos', N'ToleranciaLlegadaTardiaMinutos', N'ZonaHorariaId', N'ReservasPublicasHabilitadas') AND [object_id] = OBJECT_ID(N'[ConfiguracionRestaurante]'))
        SET IDENTITY_INSERT [ConfiguracionRestaurante] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261205041331_ConfiguracionRestaurante'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261205041331_ConfiguracionRestaurante', N'10.0.12');
END;

COMMIT;
GO

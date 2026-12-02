# EasyMenu Reservas API

API ASP.NET Core independiente para administrar mesas y reservaciones. El proyecto
usa .NET 10 y SQL Server; no comparte automáticamente la autenticación ni la base de
datos de EasyMenu_API.

## Tecnologías

- .NET SDK y ASP.NET Core: 10.0 (proyecto `net10.0`).
- Entity Framework Core SQL Server y Design: 10.0.12.
- Microsoft.Data.SqlClient: 6.1.8.
- SQL Server: las migraciones son SQL Server; las pruebas de integración usan SQL
  Server 2022 en Testcontainers.
- Docker: imagen SDK/ASP.NET `10.0`.

No se encontró `global.json`; el SDK instalado en el Codespace durante esta auditoría
fue 10.0.403. Para compilar y publicar, use el SDK 10.0 o posterior compatible.

## Requisitos

- .NET SDK 10.
- SQL Server accesible para ejecución y permisos para crear/actualizar el esquema.
- Docker con acceso al daemon para las pruebas de integración SQL Server.
- `dotnet-ef` 10.0.12 para inspeccionar o aplicar migraciones desde la CLI.

## Configuración

La aplicación requiere:

| Variable | Obligatoria | Uso |
|---|---:|---|
| `ConnectionStrings__DefaultConnection` | Sí | Cadena de SQL Server para la base exclusiva de Reservas. |
| `Authentication__ServiceApiKey` | Sí en despliegue | Clave aleatoria de servicio, de al menos 32 bytes UTF-8. Se envía en `X-Reservas-Service-Key`. |
| `ReverseProxy__KnownProxies__0` | Si se usa proxy | IP del proxy inverso que conecta directamente a la API; admite índices adicionales para proxies directos autorizados. |
| `ASPNETCORE_ENVIRONMENT` | No | Ambiente ASP.NET Core. El OpenAPI solo se publica en `Development`. |
| `ASPNETCORE_URLS` | No | Direcciones de escucha; la imagen Docker escucha en HTTP `:8080`. |

No hay valores de conexión ni secretos en los archivos `appsettings*.json`. Guarde
los secretos en el gestor de secretos del entorno y no en Git ni en el cliente
JavaScript/móvil. Utilice `Encrypt=True;TrustServerCertificate=False` en la conexión
de producción, con certificado SQL Server confiable.

Para desarrollo local, puede establecer las dos variables obligatorias en el entorno
del proceso. No se debe reutilizar la base de EasyMenu_API. Los perfiles de
`launchSettings.json` solo establecen puertos locales y `Development`.

## Preparar SQL Server y migraciones

1. Cree una base de datos dedicada exclusivamente a esta API:

   ```sh
   sqlcmd -S <sql-server> -E -b -Q "CREATE DATABASE [EasyMenuReservas]"
   ```

2. Configure `ConnectionStrings__DefaultConnection` en el gestor de secretos o el
   entorno seguro. Forma de ejemplo, no credencial para copiar:
   `Server=<sql-server>;Database=EasyMenuReservas;...;Encrypt=True;TrustServerCertificate=False`.
3. Para aplicar las dos migraciones existentes a una base nueva o actualice el
   esquema con una identidad SQL autorizada:

   ```sh
   dotnet ef migrations list --project EasyMenu.Reservas.API.csproj
   dotnet ef database update --project EasyMenu.Reservas.API.csproj
   ```

4. Antes de una actualización, genere y revise el script SQL idempotente:

   ```sh
   dotnet ef migrations script --idempotent \
     --project EasyMenu.Reservas.API.csproj \
     --output reservas-idempotente.sql
   ```

   Aplique el artefacto con un cliente SQL aprobado, por ejemplo `sqlcmd -S
   <sql-server> -d EasyMenuReservas -E -b -i reservas-idempotente.sql`. No incluya
   usuarios/contraseñas en comandos, repositorio o historial del shell.

5. Verifique la versión y los objetos del esquema:

   ```sql
   SELECT [MigrationId], [ProductVersion]
   FROM [dbo].[__EFMigrationsHistory]
   ORDER BY [MigrationId];

   SELECT [name], [is_unique], [filter_definition]
   FROM sys.indexes
   WHERE [object_id] = OBJECT_ID(N'dbo.Reservas')
     AND [name] = N'IX_Reservas_MesaId_FechaReserva_HoraReserva';
   ```

   Deben aparecer las migraciones `20261014045424_InitialCreate` y
   `20261118010000_ReservaDisponibilidadActiva`, además del índice único filtrado.
   La aplicación no ejecuta migraciones al arrancar.

Migraciones incluidas:

- `20261014045424_InitialCreate`: tablas `Mesas`, `Reservas`, relación restrictiva y
  número de mesa único.
- `20261118010000_ReservaDisponibilidadActiva`: `Estado` limitado a 20 caracteres e
  índice único filtrado para impedir dos reservas no canceladas con la misma
  mesa/fecha/hora.

La segunda migración cancela la actualización si encuentra estados demasiado largos
o reservas activas duplicadas; revise y resuelva esos datos preservándolos antes de
volver a generar/revisar el script.

### Respaldo y restauración

Realice respaldo antes de actualizar y guárdelo en almacenamiento restringido:

```sql
BACKUP DATABASE [EasyMenuReservas]
TO DISK = N'<ruta-segura>/EasyMenuReservas.bak'
WITH COPY_ONLY, CHECKSUM, COMPRESSION;

RESTORE VERIFYONLY
FROM DISK = N'<ruta-segura>/EasyMenuReservas.bak'
WITH CHECKSUM;
```

Para comprobar una restauración sin sobrescribir una base, consulte primero los
nombres lógicos con `RESTORE FILELISTONLY` y restaure a una base aislada:

```sql
RESTORE DATABASE [EasyMenuReservas_RestoreTest]
FROM DISK = N'<ruta-segura>/EasyMenuReservas.bak'
WITH MOVE N'<logical-data-name>' TO N'<new-data-file>',
     MOVE N'<logical-log-name>' TO N'<new-log-file>',
     CHECKSUM;
```

La reversión requiere generar/revisar el script hacia la migración anterior, respaldo
y ventana de mantenimiento:

```sh
dotnet ef migrations script \
  20261118010000_ReservaDisponibilidadActiva \
  20261014045424_InitialCreate \
  --project EasyMenu.Reservas.API.csproj \
  --output rollback-reservas.sql
```

Las migraciones se prueban con `MigrateAsync()` en una instancia SQL Server 2022
efímera de Testcontainers. Las pruebas verifican el historial, el índice filtrado y
las restricciones/concurrencia. No se conectan a Somee ni a bases persistentes.

## Restaurar, compilar, probar y publicar

Desde la raíz del repositorio:

```sh
dotnet restore EasyMenu.Reservas.API.csproj
dotnet restore EasyMenu.Reservas.Tests/EasyMenu.Reservas.Tests.csproj
dotnet build EasyMenu.Reservas.API.csproj --no-restore
dotnet test EasyMenu.Reservas.Tests/EasyMenu.Reservas.Tests.csproj
dotnet publish EasyMenu.Reservas.API.csproj -c Release
```

La suite incluye pruebas unitarias con EF Core InMemory, pruebas HTTP y pruebas de
integración con SQL Server en un contenedor efímero. Las pruebas SQL crean nombres
de base aleatorios dentro de ese contenedor. No configuran una base real del proyecto.
No se debe sustituir la conexión del fixture por una conexión de producción.

## Docker

La imagen multi-stage compila con el SDK 10 y publica la aplicación en una imagen
ASP.NET 10. El contenedor escucha en el puerto HTTP 8080. En desarrollo local puede enlazarse a
loopback, no a todas las interfaces:

```sh
docker build -t easymenu-reservas-api .
docker run --rm -p 127.0.0.1:8080:8080 \
  -e ASPNETCORE_ENVIRONMENT=Development \
  -e ConnectionStrings__DefaultConnection \
  -e Authentication__ServiceApiKey \
  easymenu-reservas-api
```

El comando espera que las variables ya estén exportadas en el entorno local; no
incluye credenciales. `EXPOSE 8080` es metadato de imagen, no publica por sí solo el
puerto. En producción, no use `-p 8080:8080`, no publique 8080 mediante el balanceador
y no permita conexiones entrantes desde Internet al contenedor. Conecte la API y el
proxy a una red privada; publique únicamente el proxy en HTTPS y limite el acceso a
8080 con la red/firewall del entorno.

En Compose/Kubernetes, el servicio API debe estar en la red privada de upstream y
sin `ports`/publicación de host; solo el gateway debe exponer 80/443. Configure
`ReverseProxy__KnownProxies__0` con la IP del peer proxy directo. La aplicación
procesa cabeceras reenviadas únicamente desde IPs permitidas, con un salto. Consulte
el ejemplo Nginx de este documento. El proxy debe presentar un certificado público
válido, redirigir HTTP público a HTTPS y sobrescribir `X-Forwarded-Proto`; no use
certificados autofirmados ni desactive validación TLS. Si el tramo proxy/API cruza
una red no confiable, use TLS validado por CA también en ese tramo.

### Ejemplo de terminación TLS con Nginx

El proxy debe usar un certificado válido provisionado por el gestor de certificados
de producción (no un certificado autofirmado), redirigir HTTP público a HTTPS y
reenviar al upstream solo solicitudes HTTPS. Ejemplo esquemático; sustituya el
nombre/IP de servicio y las rutas de certificados por valores del despliegue:

```nginx
server {
    listen 80;
    server_name reservas.example.com;
    return 308 https://$host$request_uri;
}

server {
    listen 443 ssl;
    server_name reservas.example.com;
    ssl_certificate /run/secrets/tls.crt;
    ssl_certificate_key /run/secrets/tls.key;

    location / {
        proxy_pass http://reservas-api:8080;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $remote_addr;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-Host $host;
    }
}
```

La API consume `X-Forwarded-For` y `X-Forwarded-Proto` solo cuando el peer directo
coincide con `ReverseProxy:KnownProxies`; el límite está fijado a un salto y no se
confía en redes amplias ni en cabeceras enviadas directamente por clientes. Configure
`ReverseProxy__KnownProxies__0` con la IP privada real del proxy que abre la conexión
a la API (y otros índices solo si hay más peers directos autorizados). La API
descarta la lista por defecto y falla al iniciar si una IP configurada no es válida.
El proxy debe sobrescribir las cabeceras reenviadas, como en el ejemplo. No habilite
redirección HTTPS en la aplicación upstream ni configure un puerto HTTPS ficticio en
el contenedor: el proxy frontal gestiona la redirección externa y la API reconoce la
solicitud HTTPS mediante la cabecera del proxy de confianza.

En Docker/Compose/Kubernetes, mantenga el servicio de API en la red privada de
upstream y omita la sección `ports`/publicación de host del servicio de API. Solo el
servicio proxy/gateway recibe tráfico público en 80/443; una política de red debe
permitir al proxy comunicarse con el contenedor en 8080 y bloquear los demás orígenes.
Si el proxy y la API no comparten una red confiable, proteja también ese tramo con TLS
validado por CA y configure el proxy para validar el certificado; nunca desactive la
validación TLS.

## API y contratos

Todas las rutas MVC requieren `X-Reservas-Service-Key` válido. La clave otorga el
permiso `reservas.admin`; actualmente no existen rutas públicas ni autorización por
cliente. JSON usa camelCase en las solicitudes/respuestas. Los errores de validación
del modelo usan el 400 estándar de ASP.NET Core; los errores de negocio devuelven
`{"mensaje":"..."}`.

### Mesas

| Método y ruta | Solicitud | Respuesta correcta | Errores principales |
|---|---|---|---|
| `GET /api/Mesas` | — | `200`, lista ordenada de `{id, numero, capacidad, activa, fechaCreacion}` | `401` sin clave |
| `GET /api/Mesas/{id}` | `id` entero | `200`, objeto mesa | `404`, `401` |
| `POST /api/Mesas` | `{numero, capacidad}` | `201`, objeto mesa y `Location` | `400` campos no positivos, `409` número duplicado, `401` |
| `PUT /api/Mesas/{id}` | `{numero, capacidad, activa}` | `200`, objeto mesa | `400` campos no positivos, `404`, `409` número ocupado, reserva futura incompatible o concurrencia, `401` |

No existe una operación DELETE ni una ruta separada de disponibilidad.

### Reservas

| Método y ruta | Solicitud | Respuesta correcta | Errores principales |
|---|---|---|---|
| `GET /api/Reservas` | — | `200`, lista ordenada de reservas con datos de cliente y número de mesa | `401` |
| `GET /api/Reservas/{id}` | `id` entero | `200`, objeto reserva | `404`, `401` |
| `GET /api/Reservas/fecha/{fecha}` | Fecha ISO `yyyy-MM-dd` en la ruta | `200`, lista de esa fecha ordenada por hora | `400` fecha inválida, `401` |
| `POST /api/Reservas` | `{nombreCliente, telefono?, fechaReserva, horaReserva, cantidadPersonas, mesaId, observaciones?}` | `201`, objeto reserva y `Location` | `400` campos/fecha inválidos o pasado; `409` mesa inexistente/inactiva, capacidad insuficiente u horario ocupado; `401` |
| `PUT /api/Reservas/{id}` | Mismos campos que crear | `200`, objeto reserva | `400`, `404`, `409` por mesa/capacidad/disponibilidad o reserva atendida finalizada, `401` |
| `PATCH /api/Reservas/{id}/estado` | `{estado}` | `200`, objeto reserva | `400` estado inválido; `404`; `409` si reactivar compite por disponibilidad, si CANCELADA→ATENDIDA o se intenta cambiar ATENDIDA, `401` |

El objeto de reserva contiene `{id, nombreCliente, telefono, fechaReserva,
horaReserva, cantidadPersonas, mesaId, numeroMesa, estado, observaciones,
fechaCreacion}`. `fechaReserva` es fecha local de calendario y `horaReserva` es hora
local; las validaciones temporales usan `America/El_Salvador`. No se transporta un
offset UTC en estos dos campos.

## Reglas de negocio existentes

- El número de mesa y la capacidad deben ser mayores que cero; el número es único.
- Solo se aceptan nuevas reservas para mesas existentes y activas; las personas no
  pueden exceder la capacidad.
- Nombre obligatorio (máximo 120), teléfono (máximo 30), observaciones (máximo 300)
  y cantidad de personas positiva.
- Fecha/hora deben ser futuras según `America/El_Salvador`.
- No se permiten reservas no canceladas en la misma mesa, fecha y hora. La regla es
  igualdad exacta del horario; no hay una duración configurada ni comprobación de
  solapamientos entre horas diferentes.
- No se permite desactivar una mesa con reservas futuras no canceladas ni reducir su
  capacidad por debajo de las personas de cualquiera de esas reservas. Se preservan
  los datos históricos y las reservas canceladas o pasadas no bloquean esos cambios.
  La validación usa la hora de `America/El_Salvador`; actualizaciones de mesa y
  operaciones de reserva usan transacciones serializables para coordinar carreras
  concurrentes en SQL Server.
- La reserva nueva inicia como `PENDIENTE`. Estados permitidos:
  `PENDIENTE`, `CONFIRMADA`, `ATENDIDA`, `CANCELADA` (normalizados a mayúsculas).
  `ATENDIDA` es final e inmutable; una cancelada no puede pasar a `ATENDIDA`. Las
  reactivaciones desde cancelada a `PENDIENTE`/`CONFIRMADA` revalidan disponibilidad.
- La base aplica FK restrictiva de reserva a mesa, unicidad de número de mesa e
  índice único filtrado de disponibilidad. Las transacciones serializables y el
  índice SQL cubren solicitudes simultáneas; la garantía de concurrencia se prueba
  contra SQL Server.
- Las fechas de creación son `DateTime` sin offset y se almacenan en `datetime2`;
  la aplicación las escribe en hora de El Salvador.

No hay endpoint para borrar mesas. Falta aprobación funcional de la matriz completa
de transición entre estados, cuándo se permite marcar una reserva `ATENDIDA`, y si
se pueden editar datos de una reserva cancelada antes de reactivarla. La matriz
detallada y contratos para Web están en [docs/contrato-web.md](./docs/contrato-web.md).

### Duración propuesta y solapamientos (pendiente de decisión)

No hay duración de servicio en contratos, documentación, DTO o esquema; no se asigna
una duración fija. Para decidir una protección real, el equipo debe aprobar duración
configurable, eventual tiempo de preparación/limpieza, atención que cruza medianoche
y compatibilidad de las reservas existentes. Propuesta técnica: guardar en cada
reserva la duración aprobada como snapshot para que cambiar la configuración de
nuevas reservas no modifique silenciosamente las existentes; backfill de registros
antiguos solo con un valor aprobado. Con intervalos semiabiertos `[inicio, fin)`, hay
solapamiento si `existente.Inicio < nuevo.Fin && existente.Fin > nuevo.Inicio`;
intervalos contiguos no se solapan.

La implementación necesitaría migración SQL Server para la duración/fin y su backfill,
índice por mesa e inicio, validación de intervalos al crear/editar/reactivar y
serialización por fila de mesa (o mecanismo equivalente de bloqueo SQL) para evitar
carreras entre distintos inicios. Pruebas necesarias: límites contiguos, mismo inicio,
solapamiento parcial/completo, cambio de fecha, exclusión de canceladas, actualización
de la propia reserva, migración de datos antiguos y carreras concurrentes con SQL
Server Testcontainers. No crear migración hasta que el equipo apruebe los parámetros
y la política de datos históricos.

## Autenticación, privacidad e integración

La autenticación implementada es una clave de servicio compartida, no JWT. La
cabecera se compara en tiempo constante y una clave no configurada o menor a 32 bytes
no autentica. El permiso concedido es administrativo global; la API no recibe ni
valida identidad del cliente, `sub`, roles ADMINISTRADOR/CAJERO/COCINA ni tokens de
EasyMenu_API. Compartir una clave JWT no establece por sí solo un contrato de
identidad. Se necesita acordar issuer/audience/claims, roles/alcances, propiedad de
reservas y límites de acceso antes de implementar autorización por usuario.

Las lecturas de reservas devuelven nombre, teléfono y observaciones a cualquier
consumidor con la clave administrativa. EasyMenu Web debe autenticar y autorizar al
usuario antes de invocar esta API desde su backend y no exponer la clave al navegador.
No se verificó la integración con EasyMenu_Web ni EasyMenu_Mobile porque esos
repositorios no están disponibles en este workspace.

CORS no está habilitado: está previsto un acceso servidor-a-servidor. No agregue
orígenes del navegador sin decidir primero el modelo de identidad; CORS no sustituye
autenticación ni autorización. OpenAPI se mapea únicamente cuando el ambiente es
`Development`; no hay Swagger UI configurado.

Operaciones que Web y Mobile podrían consumir, según el alcance actual: Web
administrativa puede listar/crear/actualizar mesas y listar/consultar/crear/editar/
cancelar o cambiar estado de reservas. Mobile podría necesitar crear o consultar
reservas propias, pero el API no ofrece acceso público, consulta por cliente,
disponibilidad libre ni autenticación de clientes; su contrato y autorización son
pendientes, no una integración comprobada.

## Verificación posterior al despliegue

1. Confirme que SQL Server usa la base dedicada y que las migraciones aprobadas están
   aplicadas.
2. Confirme que solo el proxy/gateway recibe tráfico público, que el puerto interno
   8080 está restringido al proxy y que HTTPS público presenta un certificado válido.
3. Configure `ReverseProxy__KnownProxies__0` con la IP directa del proxy; confirme
   que el proxy sustituye `X-Forwarded-Proto` y redirige todo HTTP público a HTTPS.
4. Sin la cabecera de servicio, `GET /api/Mesas` debe responder `401`.
5. Con credencial válida, `GET /api/Mesas` debe responder `200`.
6. Cree una mesa y una reserva futura válida; confirme respuesta `201` y consulta
   correcta por ID/fecha.
7. Repita la misma reserva activa y confirme `409`; cancele la primera y verifique
   que el horario pueda reutilizarse.
8. Confirme que OpenAPI no está publicado en Production y revise logs/monitorización
   sin registrar claves ni datos personales innecesarios.

# Contrato de integración para EasyMenu Web

## Límites de confianza

EasyMenu Web debe invocar esta API **desde su backend**. El backend de Web debe
autenticar al usuario, comprobar que sus permisos le permiten administrar mesas o
reservas y, solo entonces, llamar a Reservas API. La clave administrativa se guarda
en el gestor de secretos del servidor Web y se envía en
`X-Reservas-Service-Key`. No debe incluirse en HTML, JavaScript, cookies accesibles
al navegador, aplicaciones móviles, repositorios ni logs.

Esta API no valida el JWT de EasyMenu_API, ni conoce sus roles
`ADMINISTRADOR`, `CAJERO` o `COCINA`. La clave de servicio concede el alcance global
`reservas.admin`; no identifica al usuario final ni filtra registros por cliente.
No se debe reenviar una clave de servicio administrativa a EasyMenu Mobile.
EasyMenu_Web y EasyMenu_Mobile no estaban disponibles en el workspace, por lo que
este documento especifica el contrato, no una integración ya verificada.

La administración de configuración comercial tiene una credencial y permiso
separados. Use `Authentication__ConfigurationApiKey` solo desde el backend
administrador y envíe `X-Reservas-Configuration-Key`; el servidor genera el scope
`reservas.config`. Esta clave no es la clave general de servicio y el cliente no
puede asignarse roles o scopes mediante cabeceras o campos del request.

Todas las rutas administrativas requieren una única cabecera válida:

```http
X-Reservas-Service-Key: REPLACE_WITH_BACKEND_SECRET_STORE_VALUE
```

La API responde `401 Unauthorized` si la cabecera falta, está duplicada, es inválida
o la clave no está configurada/contiene menos de 32 bytes UTF-8. El contrato no
permite usar esta clave desde JavaScript del navegador ni desde Mobile. Solo los
endpoints públicos descritos en su sección permiten acceso anónimo; vienen
deshabilitados por configuración hasta que se definan los horarios de atención.

## Convenciones y errores

- Base URL se configura por ambiente; por ejemplo, `https://reservas.example.com`.
- JSON utiliza camelCase; fechas usan `yyyy-MM-dd`; las horas de reserva deben usar
  precisión de minutos (`HH:mm`). Se rechazan segundos/fracciones y valores
  temporales ausentes.
- `fechaReserva` y `horaReserva` son hora local de calendario de
  `America/El_Salvador`, no llevan offset.
- Los errores de validación de DTO/model binding devuelven `400` con el formato
  `ValidationProblemDetails` de ASP.NET Core. Las validaciones de negocio devuelven
  `400 {"mensaje":"..."}`.
- Recurso inexistente: `404 {"mensaje":"..."}`.
- Conflicto de negocio, disponibilidad, mesa o concurrencia: `409
  {"mensaje":"..."}`. No se devuelven errores SQL.
- Las respuestas de reserva contienen datos personales. Web debe evitar registrarlos
  en logs de acceso, telemetría o errores si no son necesarios.

## Mesas

### `GET /api/Mesas`

Lista todas las mesas, ordenadas por número.

```http
GET /api/Mesas
X-Reservas-Service-Key: REPLACE_WITH_BACKEND_SECRET_STORE_VALUE
```

Respuesta `200`:

```json
[
  {
    "id": 1,
    "numero": 1,
    "capacidad": 4,
    "activa": true,
    "fechaCreacion": "2026-12-02T08:30:00"
  }
]
```

### `GET /api/Mesas/{id}`

Devuelve la mesa. Respuestas: `200`; `404` si no existe.

### `POST /api/Mesas`

Crea mesa; `numero` y `capacidad` deben ser mayores que cero.

```http
POST /api/Mesas
Content-Type: application/json
X-Reservas-Service-Key: REPLACE_WITH_BACKEND_SECRET_STORE_VALUE

{"numero":1,"capacidad":4}
```

Respuesta `201 Created`, cabecera `Location` a `/api/Mesas/{id}` y representación
de mesa. Errores: `400` datos inválidos; `409` número duplicado.

### `PUT /api/Mesas/{id}`

Actualiza número, capacidad y activación; el cuerpo requiere los tres campos.

```http
PUT /api/Mesas/1
Content-Type: application/json
X-Reservas-Service-Key: REPLACE_WITH_BACKEND_SECRET_STORE_VALUE

{"numero":1,"capacidad":4,"activa":true}
```

Respuestas: `200` con mesa actualizada; `400` datos inválidos; `404` mesa inexistente;
`409` número ocupado, intento de desactivar una mesa con reservas futuras o en curso,
intento de reducir capacidad bajo el número de personas reservado o conflicto
concurrente. Las reservas existentes se conservan; no se borran.

## Reservas

### `GET /api/Reservas`

Devuelve todas las reservas, ordenadas por fecha y hora. Respuesta `200`, arreglo de
la forma descrita para `GET /api/Reservas/{id}`.

### `GET /api/Reservas/{id}`

Devuelve la reserva o `404` si no existe.

### `GET /api/Reservas/fecha/{fecha}`

Ejemplo: `GET /api/Reservas/fecha/2026-12-12`. `fecha` debe tener formato ISO
`yyyy-MM-dd`; respuesta `200` con reservas de esa fecha ordenadas por hora, o `400`
si el valor de ruta no se puede interpretar.

### `POST /api/Reservas`

Crea una reserva. Los campos `nombreCliente`, `fechaReserva`, `horaReserva`,
`cantidadPersonas` y `mesaId` son necesarios; `telefono` y `observaciones` son
opcionales.

```http
POST /api/Reservas
Content-Type: application/json
X-Reservas-Service-Key: REPLACE_WITH_BACKEND_SECRET_STORE_VALUE

{
  "nombreCliente": "Cliente de ejemplo",
  "telefono": "70000000",
  "fechaReserva": "2026-12-12",
  "horaReserva": "18:00",
  "cantidadPersonas": 2,
  "mesaId": 1,
  "observaciones": "Solicitud de ejemplo"
}
```

Respuesta `201 Created`, cabecera `Location` a `/api/Reservas/{id}`:

```json
{
  "id": 42,
  "nombreCliente": "Cliente de ejemplo",
  "telefono": "70000000",
  "fechaReserva": "2026-12-12",
  "horaReserva": "18:00:00",
  "cantidadPersonas": 2,
  "duracionMinutos": 90,
  "mesaId": 1,
  "numeroMesa": 1,
  "estado": "PENDIENTE",
  "observaciones": "Solicitud de ejemplo",
  "fechaCreacion": "2026-12-02T08:30:00"
}
```

Errores: `400` nombre vacío, cantidad no positiva, fecha/hora pasada o límites de
nombre (120), teléfono (30) u observaciones (300) excedidos; `409` mesa inexistente
o inactiva, capacidad insuficiente, intervalo solapado o conflicto SQL concurrente.
La duración inicial es 90 minutos y no puede fijarse desde el request de reserva.
La duración efectiva procede de la configuración persistente; un PUT conserva la
duración histórica de esa reserva.

### `PUT /api/Reservas/{id}`

Actualiza los mismos campos que la creación. El estado no forma parte del cuerpo y
no se modifica mediante PUT. Respuestas: `200`; `400` datos inválidos; `404` reserva
inexistente; `409` incompatibilidad de mesa/capacidad/disponibilidad o reserva
finalizada `ATENDIDA`.

### `PATCH /api/Reservas/{id}/estado`

```http
PATCH /api/Reservas/42/estado
Content-Type: application/json
X-Reservas-Service-Key: REPLACE_WITH_BACKEND_SECRET_STORE_VALUE

{"estado":"CONFIRMADA"}
```

Respuestas: `200`; `400` estado fuera de
`PENDIENTE`, `CONFIRMADA`, `ATENDIDA`, `CANCELADA`; `404` reserva inexistente; `409`
intento de cambiar estado de una reserva `ATENDIDA`, o de pasar una cancelada a
`ATENDIDA`. Las reactivaciones desde `CANCELADA` a `PENDIENTE` o `CONFIRMADA`
mantienen la regla existente: se revalida fecha, mesa, capacidad y disponibilidad.
Si hay un conflicto, la reserva permanece cancelada.

## Configuración persistente del restaurante

Las rutas requieren la credencial distinta `X-Reservas-Configuration-Key`. El
backend de EasyMenu Web debe autenticar y autorizar a su usuario antes de llamar;
los roles que el cliente envíe no se aceptan como prueba de permiso.

### `GET /api/configuracion-restaurante`

Devuelve horarios, excepciones, duraciones, habilitación comercial, zona horaria y
`version` de concurrencia. Semilla inicial: atención todos los días 10:00–21:00,
duración de reserva 90 minutos, máximo inicial de sesión de consumo 120 minutos,
vigencia de código temporal 5 minutos, tolerancia de llegada 15 minutos y zona
`America/El_Salvador` (compatible con Windows y Linux). La última reservación se
calcula como cierre menos duración; para 21:00 y 90 minutos es 19:30.

### `PUT /api/configuracion-restaurante`

Reemplaza la configuración comercial en una sola operación y requiere enviar el
`version` actual recibido por GET. Las claves de `horariosSemanales` son días ISO
en inglés (`Monday`…`Sunday`); las claves de `horariosEspeciales` son fechas
`yyyy-MM-dd`. Cada horario usa `apertura` y `cierre` `HH:mm`; varias ventanas son
válidas si no se solapan. Una lista especial vacía cierra ese día y reemplaza el
horario semanal. La duración de reserva y la duración máxima inicial de sesión de
consumo aceptan 1–1440 minutos; la vigencia de código temporal acepta 1–1440 y la
tolerancia 0–1440. Las sesiones de consumo aún no se implementan. La vigencia y
tolerancia se almacenan, pero no se ejecuta cancelación automática por tardanza.

Respuestas `200` con configuración/version nueva, `400` ante valores u horarios
inválidos, `401` sin credencial, `403` con la clave administrativa general pero sin
permiso de configuración, y `409` si la versión está obsoleta o si el cambio deja
una reserva futura no cancelada fuera del nuevo horario. No se cancelan ni modifican
reservas por efecto de la configuración. Recargue la configuración y resuelva cada
conflicto explícitamente antes de reintentar.

`reservasPublicasHabilitadas` es el interruptor comercial persistido. En producción,
además debe estar habilitado `ReservationSecurity:AllowPublicReservationsInProduction`
en la configuración técnica del despliegue (predeterminado `false`); ese interruptor
no se puede cambiar desde este endpoint. No almacene secretos en la configuración
comercial.

## Endpoints públicos para clientes

Estas rutas no requieren `X-Reservas-Service-Key`. Solo ellas tienen `[AllowAnonymous]`;
la política predeterminada y las rutas administrativas no cambian. La limitación
predeterminada es 30 lecturas y 5 escrituras por minuto y dirección IP, por proceso.
Se toma `RemoteIpAddress` después del middleware de proxies confiables; no se confía
en un `X-Forwarded-For` aportado directamente por un cliente. Configurar el proxy
directo es un requisito de despliegue.

La semilla persistente del restaurante incluye:

```json
{
  "horariosSemanales": {
    "Monday": [{"apertura": "10:00", "cierre": "21:00"}]
  },
  "duracionReservaMinutos": 90,
  "reservasPublicasHabilitadas": false
}
```

La semilla real contiene los siete días de 10:00 a 21:00 y los valores enumerados
arriba. Configure días cerrados y fechas especiales mediante el endpoint
administrativo. La reserva completa debe caber en una ventana. La consulta y
cancelación de códigos existentes siguen disponibles aunque se deshabiliten nuevas
reservas públicas. En producción también debe habilitarse el interruptor técnico.

### `GET /api/public/reservas/disponibilidad`

```http
GET /api/public/reservas/disponibilidad?fecha=2026-12-12&hora=18:00&cantidadPersonas=2
```

Respuesta `200`:

```json
{"disponible":true,"duracionMinutos":90}
```

No incluye mesa, número/ID interno ni datos personales. La disponibilidad es
orientativa: una reserva concurrente puede ocupar el espacio antes del POST.

### `POST /api/public/reservas`

Requiere encabezado `Idempotency-Key` con UUID v4 aleatorio generado por cliente
mediante un generador criptográficamente seguro. Ese mismo UUID es el código privado
de consulta/cancelación y se almacena únicamente su SHA-256:

```http
POST /api/public/reservas
Content-Type: application/json
Idempotency-Key: 123e4567-e89b-42d3-a456-426614174000

{
  "nombreCliente": "Cliente de ejemplo",
  "telefono": "70000000",
  "fechaReserva": "2026-12-12",
  "horaReserva": "18:00",
  "cantidadPersonas": 2,
  "observaciones": "Solicitud de ejemplo"
}
```

Respuesta `201` en creación; al repetir exactamente la clave y contenido normalizado,
`200` con el resultado ya persistido. Misma clave con contenido diferente: `409`.
La respuesta contiene únicamente fecha, hora, duración, personas y `PENDIENTE`; nunca
incluye datos personales, claves, ID interno ni mesa. El cliente no puede enviar ni
elegir `mesaId`, `estado` o `duracionMinutos`. El servidor escoge una mesa activa,
disponible y de menor capacidad suficiente, con desempate determinista por número e
ID, y vuelve a comprobar dentro de una transacción serializable.

El reintento con la misma clave permite recuperar una respuesta perdida incluso si
el primer POST ya confirmó la transacción. No se debe cambiar la clave para reintentar
una operación cuyo resultado es desconocido.

### `GET /api/public/reservas/consulta`

El código privado se envía únicamente en `X-Reserva-Codigo`, no como query, ruta ni
cuerpo:

```http
GET /api/public/reservas/consulta
X-Reserva-Codigo: 123e4567-e89b-42d3-a456-426614174000
```

Respuesta `200` contiene fecha, hora, duración, cantidad de personas y estado.
Respuesta genérica `404` para código inexistente. Incluye
`Cache-Control: no-store`; no se devuelve nombre, teléfono, observaciones ni
identificador interno.

### `POST /api/public/reservas/cancelar`

Solicitud sin cuerpo; se usa el mismo `X-Reserva-Codigo`. Solo permite cancelar
`PENDIENTE` o `CONFIRMADA` antes del inicio. Una `ATENDIDA` no se cancela. Repetir
una cancelación ya completada responde `200` sin efectos adicionales. Código no
encontrado responde `404` genérico; estado no cancelable o inicio pasado responde
`409`. También envía `Cache-Control: no-store`.

### Disponibilidad y reglas de intervalos

Cada reserva dura 90 minutos y guarda su duración como snapshot. Los intervalos son
semiabiertos `[inicio, fin)`: hay conflicto si `existente.Inicio < nuevo.Fin` y
`existente.Fin > nuevo.Inicio`; un final exactamente al inicio siguiente es válido.
La verificación cubre cambio de fecha/medianoche, edición (excluye la propia reserva)
y reactivación. `CANCELADA` libera el intervalo; `PENDIENTE`, `CONFIRMADA` y
`ATENDIDA` lo bloquean.

El PUT de mesa comprueba reservas futuras y en curso antes de desactivar o reducir
capacidad. Las creaciones y actualizaciones coordinan disponibilidad en transacciones
serializables SQL Server. La migración asigna 90 minutos a datos antiguos y se
detiene si detecta solapamientos: ejecute el preflight SQL incluido y resuelva cada
par explícitamente, sin eliminar o alterar reservas históricas automáticamente.
Migración, disponibilidad y carreras se prueban con Testcontainers SQL Server; no se
ha probado Somee ni se ha actualizado producción.

Estado de las transiciones:

| Origen | Destino | Situación |
|---|---|---|
| `PENDIENTE` | `PENDIENTE` | Permitido (idempotente); no hay regla funcional adicional documentada. |
| `PENDIENTE` | `CONFIRMADA` | Permitido actualmente; aprobación del equipo sobre flujos completos pendiente. |
| `PENDIENTE` | `ATENDIDA` | Permitido actualmente; determinar si se debe permitir atender sin confirmar o antes de la hora. |
| `PENDIENTE` | `CANCELADA` | Permitido. |
| `CONFIRMADA` | `PENDIENTE` | Permitido actualmente; aprobación pendiente. |
| `CONFIRMADA` | `CONFIRMADA` | Permitido (idempotente). |
| `CONFIRMADA` | `ATENDIDA` | Permitido actualmente; determinar si se debe exigir que la hora ya haya pasado. |
| `CONFIRMADA` | `CANCELADA` | Permitido. |
| `ATENDIDA` | `ATENDIDA` | Permitido (idempotente). |
| `ATENDIDA` | Otro estado | Rechazado; estado final e inmutable. |
| `CANCELADA` | `CANCELADA` | Permitido (idempotente). |
| `CANCELADA` | `PENDIENTE` o `CONFIRMADA` | Permitido únicamente tras revalidar disponibilidad; comportamiento existente conservado. |
| `CANCELADA` | `ATENDIDA` | Rechazado; regla existente conservada. |

Las transiciones no marcadas como existentes explícitamente en contratos o pruebas
requieren aprobación funcional. El equipo debe confirmar también si una reserva
cancelada puede editar sus datos antes de reactivarla. La API sigue permitiendo PUT
de una cancelada siempre que la validación normal del nuevo horario pase; el estado
continúa `CANCELADA`.

## Despliegue Somee/IIS y proxies confiables

En IIS local se confía en loopback IPv4/IPv6 para conservar el funcionamiento de
la integración IIS. Desde cualquier otro peer, `X-Forwarded-For` y
`X-Forwarded-Proto` se procesan solo si su IP directa está configurada en
`ReverseProxy__KnownProxies__0` (se admiten índices adicionales para proxies directos
estables). Una lista configurada vacía no habilita confianza universal.

Antes de habilitar tráfico público en Somee, solicite al proveedor la IP exacta que
Kestrel ve en `RemoteIpAddress` para el salto IIS/proxy y configúrela como variable
de entorno de la aplicación. No use `0.0.0.0`, rangos amplios ni el valor de
`X-Forwarded-For` para deducir confianza. Configure IIS/proxy para sobrescribir las
cabeceras reenviadas. Si Somee no ofrece una IP de peer estable, no confíe en
cabeceras de peers remotos; el limitador usará la IP observada directamente, que
podría ser compartida entre visitantes. No se modificó ni se probó Somee ni una base
real en este trabajo.

## Integración que debe completar y verificar Web

1. Resolver base URL HTTPS desde configuración del servidor, no desde el navegador.
2. Guardar la clave administrativa en el almacén de secretos del backend.
3. Autenticar al usuario de EasyMenu Web y comprobar permisos antes de cada llamada.
4. No aceptar una llamada del navegador como autorizada por el mero hecho de que
   llegue desde Web; CORS no reemplaza autenticación.
5. Propagar códigos `400`, `401`, `404`, `409` sin devolver excepciones SQL ni la
   clave al usuario; registrar solo identificadores de correlación y datos mínimos.
6. Evitar el registro de teléfono, nombre y observaciones salvo necesidad justificada.
7. Probar desde Web cada método, payload, manejo de conflictos, fechas locales y
   rechazo de acceso sin permiso. No se afirma integración verificada hasta ejecutar
   estas comprobaciones en el repositorio consumidor.

Mobile no debe incorporar la clave administrativa ni llamar a estas rutas
administrativas directamente. Puede usar los endpoints públicos solo después de que
el responsable funcional configure horarios, se valide la política de límites y se
implemente la integración en el repositorio Mobile; ninguna integración externa se
declara probada por esta documentación.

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

Todas las rutas siguientes requieren una única cabecera válida:

```http
X-Reservas-Service-Key: REPLACE_WITH_BACKEND_SECRET_STORE_VALUE
```

La API responde `401 Unauthorized` si la cabecera falta, está duplicada, es inválida
o la clave no está configurada/contiene menos de 32 bytes UTF-8. El contrato no
define rutas públicas.

## Convenciones y errores

- Base URL se configura por ambiente; por ejemplo, `https://reservas.example.com`.
- JSON utiliza camelCase; fechas usan `yyyy-MM-dd`; horas usan `HH:mm:ss` o `HH:mm`.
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
`409` número ocupado, intento de desactivar una mesa con reservas activas futuras,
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
  "mesaId": 1,
  "numeroMesa": 1,
  "estado": "PENDIENTE",
  "observaciones": "Solicitud de ejemplo",
  "fechaCreacion": "2026-12-02T08:30:00"
}
```

Errores: `400` nombre vacío, cantidad no positiva, fecha/hora pasada o límites de
nombre (120), teléfono (30) u observaciones (300) excedidos; `409` mesa inexistente
o inactiva, capacidad insuficiente, mesa/fecha/hora ya ocupada o conflicto SQL
concurrente.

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

## Disponibilidad, estados y reglas que requieren aprobación

La unicidad de disponibilidad implementada es exactamente mesa + fecha + hora para
reservas no canceladas. No se conoce ni se asume duración de servicio; reservas en
horas distintas pueden solaparse en la práctica. El PUT de mesa comprueba reservas
futuras no canceladas antes de desactivar o reducir capacidad. La fecha/hora futura
se evalúa en `America/El_Salvador`. Las operaciones concurrentes de mesa y reserva
se serializan sobre SQL Server; se verifican con Testcontainers.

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
administrativas directamente. La autenticación de cliente, acceso a reservas propias
y disponibilidad pública requieren un contrato independiente aprobado por el
equipo.

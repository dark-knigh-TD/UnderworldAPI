# UnderworldAPI: plan de mejoras

## Nota sobre la reorganización (2026-12-01)
Este plan se reorganizó de "Fases" (que mezclaban Azure y código) a secciones
funcionales. El historial de "Decisiones tomadas" se dejó intacto, sin
renumerar — ahí las tareas se referencian con su numeración ORIGINAL (de
cuando se tomó la decisión). Mapeo viejo → nuevo, por si hace falta rastrear
algo:

  1.1→AZ-2   1.2→SEC-1   1.3→DOM-1   1.4→SEC-2   1.5→SEC-4   1.6→SEC-5   1.7→DOC-1
  2.1→AZ-1   2.1b→AZ-3   2.2→AZ-4+CI-3   2.3→AZ-5   2.4→AZ-6   2.5→AZ-7   2.6→AZ-8
  3.1→BUS-1  3.2→BUS-2   3.3→BUS-3   3.4→BUS-4   3.5→BUS-5   3.6→BUS-6
  4.1→BUS-7  4.2→DOM-2   4.3→DOM-3   4.4→DOM-4   4.5→DOM-5   4.6→DOM-6
  5.1→SEC-3  5.2→TEST-1  5.3→CI-5+CI-6   5.4→BUS-8   5.5→AZ-10
  Backlog menor → distribuido en AZ-9, CI-1/7/8, SEC-6/7/8/10/11/12, DOM-7/10, BUS-9, DOC-2

## Estado actual
Última actualización: 2026-12-01
En curso: (ninguna)
Siguiente paso: AZ-2 (rotar la Service Bus root key — sigue urgente y pendiente)
Línea base: 58 tests pasando, 53.89% de cobertura (medido 2026-11-27).
Hecho: AZ-1, AZ-7 (código), AZ-3 solo para Sales (ver detalle en AZ-3).
Estado real en Azure: Sales ya tiene Managed Identity + Key Vault funcionando
end-to-end (login real probado, 200 OK). Purchases sigue exactamente como
estaba — sin tocar, por decisión explícita, hasta un redeploy real.

## Reglas de trabajo
- Pedir confirmación antes de crear, modificar o eliminar archivos. Mostrar plan y diff primero.
- Después de cada cambio: `dotnet build` y `dotnet test`.
- Al terminar una tarea: marcarla aquí, actualizar "Estado actual" y hacer commit en el mismo cambio.
- Orden de ejecución: DENTRO de cada sección, de arriba hacia abajo (hay dependencias).
  ENTRE secciones no hay un orden fijo — elegir según prioridad/urgencia de cada sesión,
  y dejar explícito en "Siguiente paso" en qué sección/tarea se sigue.

---

## Sección Azure — infraestructura y seguridad cloud (AZ)

- [x] AZ-1 Diagnóstico completo de por qué Sales/Purchases estaban "Unhealthy" — hecho 2026-11-28
      con `az containerapp` (show/revision list/revision show/logs show --type system):
      (a) Ninguno de los dos tenía Managed Identity (`identity.type: "None"`).
      (b) La revisión más nueva de cada uno (imagen `:74`, 2026-06-06) migró a Key Vault pero sin
          Managed Identity no hay credencial → `CredentialUnavailableException` al arrancar →
          `ActivationFailed`, nunca recibe tráfico.
      (c) Modo de revisión `Single` con 100% a "latestRevision", pero como la nueva nunca activa,
          Container Apps sigue sirviendo con la vieja (`--0000001`, imagen `:63`, 2026-05-02,
          previa a Key Vault) — responde `/health` "Healthy" sin que eso pruebe nada (el check de
          BD está comentado).
      (d) Esa revisión vieja tiene `ConnectionStrings:SalesDb`/`PurchasesDb` apuntando a
          `Server=sqlserver,1433` (hostname de Docker Compose, no existe en Azure).
      (e) 2 role assignments huérfanos de "Key Vault Secrets User/Officer" sobre `underworld-kv`
          (ver AZ-9).
      (f) Probado en vivo: `/` → 404 normal. `GET /api/v1/orders` sin token → 500 (no 401) porque
          `Jwt:SecretKey` vacío rompe la construcción del `SymmetricSecurityKey` en cualquier
          endpoint `[Authorize]`, ni siquiera llega a la BD. `POST /auth/login` → 404 inesperado,
          probablemente porque la imagen `:63` es código viejo, de antes de esta ruta.

- [ ] AZ-2 🔴 URGENTE — Rotar la Service Bus `RootManageSharedAccessKey` del namespace
      `underworld-servicebus`. Quedó expuesta en texto plano como env var de la revisión vieja
      (visible con `az containerapp revision show`) y en esta conversación al diagnosticar AZ-1.
      Es la llave raíz del namespace completo, no una acotada.
      OJO antes de rotarla: la revisión vieja que hoy sirve tráfico real la usa para publicar
      `OrderCreatedIntegrationEvent` — es el único camino de integración que hoy funciona
      (parcialmente). Rotarla sin coordinar lo rompe. Plan sugerido: crear una SAS policy nueva con
      permisos Send/Listen acotados (no Manage), actualizarla en Key Vault y en el env var de la
      revisión activa a la vez, confirmar que sigue publicando, y recién ahí deshabilitar la
      `RootManageSharedAccessKey` vieja.
      Hecho cuando: la root key vieja está deshabilitada y Sales sigue publicando sin error.

- [~] AZ-3 Activar Key Vault end-to-end para que `JwtSecretKey` (y el resto de secrets) se lean en runtime.
      — **Sales: [x] HECHO 2026-11-30.** Managed Identity (System-assigned) + rol "Key Vault
        Secrets User" sobre `underworld-kv` + `AZURE_KEYVAULT_URI` activo. Se probó con un login
        real (`POST /auth/login` → 200 OK con token válido). Se abandonó el parche intermedio
        (`Jwt__SecretKey` como env var plana copiada de Key Vault) una vez confirmado que la vía
        correcta funciona — ya no existe esa env var en la revisión viva.
      — **Purchases: [ ] PENDIENTE, sin tocar** — decisión explícita del usuario (2026-11-30):
        dejarlo como está hasta un redeploy real con el código actual (ver CI-4), en vez de aplicar
        el mismo parche que a Sales.
        Nota para cuando se retome: la imagen vieja de Purchases tiene la URI de Key Vault
        hardcodeada dentro de un `if (IsProduction())`, y esa URI coincide con la real
        (`https://underworld-kv.vault.azure.net/`). Es POSIBLE que solo con darle Managed Identity +
        rol "Key Vault Secrets User" (sin redeploy, sin tocar código) ya alcance para que esa rama
        funcione — no se probó. Si no alcanza, hace falta el redeploy de CI-4.

- [ ] AZ-4 Managed Identity completa: rol "AcrPull" sobre el ACR (hoy se sigue usando el admin
      user/password de `underworldacr`) y roles de Service Bus (Data Sender/Receiver) si en algún
      momento se migra de connection string a auth por identidad en el `ServiceBusClient`.
      Causa raíz confirmada en AZ-1 — sin Managed Identity, ninguna revisión que use Key Vault
      puede activar (ya resuelto para Key Vault en Sales vía AZ-3; esto es lo que falta: ACR + SB).

- [ ] AZ-5 Purchases: reemplazar `--min-replicas 0` por una regla KEDA `azure-servicebus` sobre
      `sales-events` / `purchases-restock-subscription`. Con scale-to-zero el consumer no escucha.

- [ ] AZ-6 Crear Azure SQL con password NUEVA (distinta a la de `appsettings.Development.json`) y
      actualizar los secrets de connection string en Key Vault. Verificar que `JwtSecretKey` de
      Key Vault sea distinta de la dev key.

- [x] AZ-7 (código) Unificar el patrón de Key Vault de Purchases con el de Sales en `Program.cs`
      (env var → config → omitir; sin `IsProduction()` ni URI hardcodeada). Hecho 2026-11-27.
      Nota: el fix está en el repo y compila/testea verde, pero la IMAGEN desplegada en Azure sigue
      siendo la vieja (pre-fix) — sin redeploy (CI-4) esto no tiene efecto todavía en producción.

- [ ] AZ-8 Health checks reales: `/health/live` (sin dependencias) y `/health/ready` (BD y
      Service Bus) — hoy `/health` no prueba nada, el `AddDbContextCheck` está comentado a propósito.

- [ ] AZ-9 Limpiar los 2 role assignments huérfanos de "Key Vault Secrets User/Officer" sobre
      `underworld-kv` (ver AZ-1(e)) — apuntan a Service Principals que ya no existen como
      identidad en el resource group.

- [ ] AZ-10 (futuro) Azure API Management — evaluar tier Consumption por costo, verificar precio
      vigente antes de decidir.

---

## Sección CI/CD — pipelines, GitHub y proceso de deploy (CI)

- [ ] CI-1 `resourceGroup: 'rg-underworld-prod'` en `pipelines/*-service-pipeline.yml` no coincide
      con el resource group real (`rg-underworld-dev`, confirmado con `az group list`) — si algún
      pipeline corriera el stage de Deploy tal cual está, fallaría por `ResourceGroupNotFound`.

- [ ] CI-2 NUEVO (2026-12-01) — Antes de pasar el repo de GitHub (`dark-knigh-TD/UnderworldAPI`) de
      público a privado: verificar en Azure DevOps → Project Settings → Service connections el tipo
      de conexión hacia GitHub. Si es una GitHub App (OAuth), no debería romperse nada. Si es un
      Personal Access Token (PAT), confirmar que su scope sea `repo` completo y no solo
      `public_repo` — con scope limitado a `public_repo`, el pipeline deja de poder leer el código
      en el momento en que el repo se vuelve privado (checkout falla, probablemente también el
      trigger). Si hace falta, regenerar el PAT con scope `repo` ANTES de cambiar la visibilidad, y
      verificar con un push de prueba después del cambio.

- [ ] CI-3 Quitar `ACR_USERNAME`/`ACR_PASSWORD` del pipeline — usar el rol "AcrPull" vía Managed
      Identity en su lugar (requiere AZ-4 resuelto primero).

- [ ] CI-4 Redeploy real de Purchases con el código actual del repo (que ya tiene el fix de AZ-7) —
      es el paso que falta para que Purchases pueda eventualmente usar Key Vault como Sales.

- [ ] CI-5 Separar la creación de infraestructura del deploy — quitar el patrón `create || update`
      del pipeline.

- [ ] CI-6 Smoke test de `/health` después de cada deploy, `--revision-mode multiple` y rollback
      con `az containerapp ingress traffic set` si el smoke test falla.

- [ ] CI-7 Consolidar los 3 pipelines (`azure-pipelines.yml`, `sales-service-pipeline.yml`,
      `purchases-service-pipeline.yml`) — hoy no está claro cómo se coordinan entre sí.

- [ ] CI-8 Agregar un pipeline (o stage) con trigger de Pull Request, no solo de push a
      main/develop.

---

## Sección Código — seguridad e higiene (SEC)

- [ ] SEC-1 Quitar el `Console.WriteLine` de debug que imprime la connection string de Service Bus
      (`Purchases.Infrastructure/DependencyInjection/InfrastructureServiceExtensions.cs`, líneas
      52-55). Hecho cuando: no hay `Console.WriteLine` con secrets en `src/`.

- [ ] SEC-2 Deshabilitar el login hardcodeado fuera de Development (`LoginCommandHandler.cs` en
      Sales y en Purchases, usuarios `*@underworld.com`). Hecho cuando: en `Production` el endpoint
      `/auth/login` no acepta esas credenciales. (Versión acotada de SEC-3 — hacer esto primero si
      SEC-3 todavía no es viable.)

- [ ] SEC-3 Auth real: tabla `Users` con hash; solo Sales emite JWT y Purchases valida. Rate
      limiting en login. `sub` estable. (Reemplaza a SEC-2 cuando se implemente completo.)

- [ ] SEC-4 Limpiar scaffolding: `Class1.cs` (varios proyectos), 4 × `UnitTest1.cs` en los test
      projects. Pedir confirmación antes de borrar. Hecho cuando: build y tests siguen verdes.

- [ ] SEC-5 `UpdateOrderRequest`/`UpdatePurchaseOrderRequest` (en `OrdersController`/
      `PurchaseOrdersController`) tienen un comentario que dice que evitan exponer el Command al
      contrato HTTP, pero ninguno de los dos se usa — el `Update` de ambos controllers bindea el
      Command directo. Decidir: conectarlos de verdad o borrarlos. Hecho cuando: no queda código
      muerto y el comentario describe lo que el código realmente hace.

- [ ] SEC-6 Namespace incorrecto de `JwtTokenGenerator` en Purchases (vive en
      `UnderworldAPI.Sales.Infrastructure.Auth` por copy-paste, sin que haya una referencia de
      proyecto real a Sales — confirmado, es solo cosmético).

- [ ] SEC-7 Mover los duplicados de código a `Shared`, o borrar `Shared.Infrastructure` (hoy vacío,
      solo tiene el placeholder `Class1.cs`).

- [ ] SEC-8 Dockerfile de ambos servicios corre como root — agregar `USER $APP_UID`.

- [ ] SEC-9 Decisión pendiente sobre los secrets de `appsettings.Development.json` ya commiteados
      en el historial de git (ver "Decisiones pendientes" más abajo para el detalle completo).

- [ ] SEC-10 Healthcheck de `docker-compose.yml` sin `curl` disponible en la imagen.

- [ ] SEC-11 `UseHttpsRedirection()` detrás del ingress de Container Apps (que ya termina TLS) —
      revisar si genera redirects innecesarios o loops.

- [ ] SEC-12 Revisar CORS y `AllowedHosts` (hoy `"*"` en `appsettings.json` de ambos servicios).

---

## Sección Código — dominio y lógica de negocio (DOM)

- [ ] DOM-1 `Money.Add()` lanza `InvalidOperationException` si dos items de una misma `Order`
      tienen distinta currency — nada en `Order.AddItem`/`CreateOrderCommandHandler` fuerza una
      currency única por orden. Alcanzable por un cliente normal: un `POST /orders` con items en
      currencies distintas se crea sin error, y cualquier `GET` posterior truena al calcular
      `TotalAmount` (500 no controlado). Hecho cuando: crear una orden con currencies mixtas
      devuelve 400, no una excepción no manejada; agregar test de regresión.

- [ ] DOM-2 `ErrorType` en `Error` (Validation, NotFound, Conflict, Unauthorized, Failure) y
      traducción a ProblemDetails (400/404/409/401) en un solo lugar. Hoy `Update`/`Delete` con id
      inexistente devuelven 400 en vez de 404.

- [ ] DOM-3 `Order`: agregar `MarkAsDelivered()` (el estado `Delivered` es inalcanzable hoy) y
      reemplazar el `Action` string por un enum.

- [ ] DOM-4 `OrderItem.IncreaseQuantity` debe devolver `Result` en vez de lanzar
      `ArgumentException`.

- [ ] DOM-5 Constructor de `Order` privado; evitar un `OrderUpdatedEvent` por cada ítem durante la
      creación de la orden.

- [ ] DOM-6 Middleware: migrar a `IExceptionHandler` + `AddProblemDetails()`; no exponer
      `exception.Message` en 5xx (hoy ya está parcialmente resuelto — el caso 500 genérico ya
      enmascara el mensaje; esto es más que nada modernizar el mecanismo).

- [ ] DOM-7 Paginación de `GetAllOrders` (hoy devuelve todo sin límite).

- [ ] DOM-8 Decisión pendiente: ¿el restock se dispara al crear la orden (hoy) o al confirmarla?
      (ver "Decisiones pendientes").

- [ ] DOM-9 Decisión pendiente: ¿una orden `Confirmed` puede seguir agregando ítems? (hoy
      `AddItem` lo permite; ver "Decisiones pendientes").

- [ ] DOM-10 Usar `TimeProvider` en lugar de `DateTime.UtcNow` directo (mejora testabilidad del
      dominio).

---

## Sección Código — fiabilidad del bus de mensajería (BUS)

- [ ] BUS-1 Outbox transaccional en el schema `sales` (`OutboxMessages` escrita en el mismo
      `SaveChanges`, dispatcher en `BackgroundService`). Reemplaza el publish directo de
      `CreateOrderCommandHandler`.

- [ ] BUS-2 Idempotencia: `MessageId = EventId/OrderId` y índice único `SourceOrderId` en
      `PurchaseOrder`.

- [ ] BUS-3 `SalesEventsConsumer`: dead-letter en fallos permanentes (`result.IsFailure`, JSON
      inválido, Subject desconocido) y Abandon solo en transitorios. Configurar `MaxDeliveryCount`
      y alerta sobre DLQ.

- [ ] BUS-4 `SalesEventsConsumer`: cierre limpio (try/catch de cancelación y
      `StopProcessingAsync` en finally — hoy el `Task.Delay(Timeout.Infinite, ...)` nunca llega a
      ese paso).

- [ ] BUS-5 El evento `OrderCreatedIntegrationEvent` debe armarse desde `order.Items` (estado
      persistido, ya fusionado si hay productos duplicados), no desde `request.Items` (payload
      crudo del cliente) — hoy pueden quedar desincronizados.

- [ ] BUS-6 Decidir: borrar `IEventPublisher`/`AzureServiceBusPublisher` (código muerto, registrado
      en DI pero nada lo invoca) o convertirlos en handlers reales del outbox (BUS-1).

- [ ] BUS-7 `Supplier` y `ProductSupplier` en schema `purchases`; el consumer agrupa ítems por
      proveedor (una `PurchaseOrder` por proveedor). Productos sin proveedor: dead-letter o Draft.
      Reemplaza el `Guid.NewGuid()` que hoy usa `SalesEventsConsumer` como `SupplierId`.

- [ ] BUS-8 NoOp publisher/dispatcher para desarrollo local sin necesitar Service Bus real.

- [ ] BUS-9 Versiones desalineadas de `Azure.Messaging.ServiceBus` entre proyectos (7.18.4 vs
      7.20.1) — unificar.

---

## Sección Testing y calidad (TEST)

- [ ] TEST-1 Tests pendientes: `UpdateOrderCommandHandler`, `LoginCommandHandler`, validators,
      `ValidationPipelineBehavior`, handlers Update/Delete de Purchases, `Result`/`Error`. Gate de
      cobertura en CI (empezar en 55%, subir hasta 80%). Opcional: tests de Infrastructure con
      Testcontainers SQL Server y de API con `WebApplicationFactory`.

---

## Sección Documentación (DOC)

- [ ] DOC-1 Corregir CLAUDE.md:
      (a) ambos servicios usan la BD `UnderworldDB` con schemas `sales` y `purchases` (decisión de
          presupuesto, intencional);
      (b) `IEventPublisher`/`AzureServiceBusPublisher` hoy no se usan (código muerto, ver BUS-6);
      (c) ya está resuelto — `CLAUDE.md` apunta a `@docs/PLAN.md` desde la sección "Plan de trabajo".

- [ ] DOC-2 Agregar `Directory.Packages.props`, `.editorconfig`, `global.json` y un README al repo
      (hoy ninguno existe).

- [ ] DOC-3 Mover `AZURE_SETUP.txt` de `~/Downloads` a `docs/AZURE_SETUP.txt` en el repo (quedó en
      Downloads por el bloqueo de permisos de macOS sobre `~/Documents` del 2026-11-30, ya
      liberado — solo falta el `mv`).

---

## Decisiones pendientes
- ¿El restock se dispara al crear la orden (hoy) o al confirmarla? Hoy una orden cancelada ya
  generó compra. (ver DOM-8)
- ¿Orden Confirmed puede seguir agregando ítems? (hoy `AddItem` lo permite; ver DOM-9).
- Los secrets en `appsettings.Development.json` de ambos servicios (password de SQL y JWT
  `SecretKey`) ya están commiteados en el historial de git — borrarlos del archivo no los borra
  del historial. Son solo de dev, así que no es crítico, pero falta decidir: ¿se aceptan como
  quemados-pero-dev-only (documentar que nunca deben reusarse en otro ambiente) o se rotan y se
  reescribe el historial? (ver SEC-9). Actualización 2026-11-28: se confirmó que la misma password
  de SQL está reusada literalmente en la revisión que sirve tráfico en Azure — no es solo un
  riesgo de dev. Refuerza que AZ-6 ("password NUEVA") no es opcional.

## Decisiones tomadas
(numeración ORIGINAL, de cuando se tomó cada decisión — ver el mapeo al principio del archivo)
- 2026-11-27: se adelantó la tarea 2.5 (Fase 2) estando todavía en Fase 1, a pedido explícito del
  usuario — Purchases quedó con el mismo patrón de Key Vault que Sales (env var → config → omitir),
  sin `IsProduction()` ni URI hardcodeada. Motivo: se estaba revisando `launch.json`/Key Vault y
  convenía resolver la asimetría entre servicios de una sola vez en vez de dejarla para después.
- 2026-11-27: `AZURE_KEYVAULT_URI` queda activo a propósito en el `launch.json` de **Sales**
  (`Debug Sales API`) para validar manualmente que el acceso a Key Vault está bien configurado,
  debugueando con F5 en vez de desplegar para probarlo. No es el default esperado documentado en
  CLAUDE.md, pero es intencional. En **Purchases** se dejó explícitamente SIN esa variable en
  `launch.json` (F5 100% local), porque el usuario priorizó que el servicio quede como debe ir en
  producción, no probar Key Vault en debug.
- 2026-11-28: se diagnosticó 2.1 en vivo contra Azure, a partir de una duda del usuario sobre si
  `/health` respondía en Azure. Solo diagnóstico, ninguna acción correctiva sobre Azure todavía.
- 2026-11-30: se le dio Managed Identity real + rol "Key Vault Secrets User" a Sales y se
  reactivó `AZURE_KEYVAULT_URI` — login probado con éxito (200 OK). Se decidió NO aplicar el mismo
  parche/fix a Purchases por ahora — queda sin tocar hasta un redeploy real, a pedido explícito
  del usuario.
- 2026-12-01: se reorganizó este plan de "Fases" (mezclaba Azure y código) a secciones
  funcionales (Azure, CI/CD, Código-Seguridad, Código-Dominio, Código-Bus, Testing,
  Documentación), a pedido del usuario. Se agregó CI-2 (riesgo de pasar el repo de GitHub a
  privado sin verificar el tipo de conexión del pipeline de Azure DevOps).

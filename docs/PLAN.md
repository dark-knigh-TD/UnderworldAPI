# UnderworldAPI: plan de mejoras

## Estado actual
Última actualización: 2026-11-27
En curso: (ninguna)
Siguiente paso: tarea 1.1
Línea base: 58 tests pasando, 53.89% de cobertura (medido 2026-11-27; la línea base original decía 55.12%).
Hecho fuera de orden: 2.5 (ver Decisiones). Sales y Purchases desplegados en Azure Container Apps (Unhealthy).

## Reglas de trabajo
- Pedir confirmación antes de crear, modificar o eliminar archivos. Mostrar plan y diff primero.
- Después de cada cambio: `dotnet build` y `dotnet test`.
- Al terminar una tarea: marcarla aquí, actualizar "Estado actual" y hacer commit en el mismo cambio.
- Orden de ejecución: de arriba hacia abajo. No saltar fases sin dejar nota en "Decisiones".

## Fase 1: Hoy (seguridad e higiene)
- [ ] 1.1 Quitar el `Console.WriteLine` de debug que imprime la connection string de Service Bus
      (`Purchases.Infrastructure/DependencyInjection/InfrastructureServiceExtensions.cs`, líneas 52-55).
      Hecho cuando: no hay `Console.WriteLine` con secrets en `src/`. Después, rotar la SAS key si los logs de producción se retuvieron.
- [ ] 1.2 `Money.Add()` lanza `InvalidOperationException` si dos items de una misma `Order` tienen distinta
      currency — nada en `Order.AddItem`/`CreateOrderCommandHandler` fuerza una currency única por orden.
      Es alcanzable por un cliente normal hoy: un `POST /orders` con items en currencies distintas se crea
      sin error, y cualquier `GET` posterior truena al calcular `TotalAmount` (500 no controlado).
      Hecho cuando: crear una orden con currencies mixtas devuelve un error de validación (400), no una
      excepción no manejada; agregar test de regresión en `OrderTests`/`CreateOrderCommandHandlerTests`.
- [ ] 1.3 Deshabilitar el login hardcodeado fuera de Development
      (`LoginCommandHandler.cs` en Sales y en Purchases, usuarios `*@underworld.com`).
      Hecho cuando: en `Production` el endpoint `/auth/login` no acepta esas credenciales.
- [ ] 1.4 Limpiar scaffolding: `Class1.cs` (varios), `LoginCommandValidator.cs.cs`, `JwtTokenGenerator.cs.cs`, 4 × `UnitTest1.cs`.
      Pedir confirmación antes de borrar. Hecho cuando: build y tests siguen verdes.
- [ ] 1.5 `UpdateOrderRequest`/`UpdatePurchaseOrderRequest` (en `OrdersController`/`PurchaseOrdersController`)
      tienen un comentario que dice que evitan exponer el Command al contrato HTTP, pero ninguno de los dos
      se usa — el `Update` de ambos controllers bindea el Command directo (`[FromBody] UpdateOrderCommand`).
      Decidir: conectarlos de verdad (bind al DTO, mapear a Command dentro del controller) o borrarlos.
      Hecho cuando: no queda código muerto y el comentario describe lo que el código realmente hace.
- [ ] 1.6 Corregir CLAUDE.md:
      (a) ambos servicios usan la BD `UnderworldDB` con schemas `sales` y `purchases` (decisión de presupuesto, intencional);
      (b) `IEventPublisher`/`AzureServiceBusPublisher` hoy no se usan;
      (c) apuntar a este archivo con `@docs/PLAN.md`.

## Fase 2: P2 ajustado (Azure SQL y despliegue sano)
- [ ] 2.1 Diagnosticar el Unhealthy con `az containerapp logs show` ANTES de crear Azure SQL.
      Hipótesis a verificar: Managed Identity sin rol "Key Vault Secrets User", o `ServiceBusClient` con connection string vacía en Purchases.
      Nota: `/health` no revisa la BD (`AddDbContextCheck` está comentado).
- [ ] 2.2 Managed Identity para Key Vault, ACR (rol AcrPull) y Service Bus (Data Sender/Receiver). Quitar `ACR_USERNAME/PASSWORD` del pipeline.
- [ ] 2.3 Purchases: reemplazar `--min-replicas 0` por una regla KEDA `azure-servicebus`
      sobre `sales-events` / `purchases-restock-subscription`. Con scale-to-zero el consumer no escucha.
- [ ] 2.4 Crear Azure SQL con password NUEVA (distinta a la de `appsettings.Development.json`) y actualizar secrets en Key Vault.
      Verificar que `JwtSecretKey` de Key Vault sea distinta de la dev key.
- [x] 2.5 Unificar Key Vault en Purchases con el patrón de Sales (env var, luego config, luego omitir).
      Quitar la URI hardcodeada y el `IsProduction()`. Hecho 2026-11-27, adelantada desde Fase 1 (ver Decisiones).
- [ ] 2.6 Health checks: `/health/live` (sin dependencias) y `/health/ready` (BD y Service Bus).

## Fase 3: Fiabilidad del bus (antes de P3)
- [ ] 3.1 Outbox transaccional en el schema `sales` (`OutboxMessages` escrita en el mismo SaveChanges, dispatcher en BackgroundService).
      Reemplaza el publish directo de `CreateOrderCommandHandler`.
- [ ] 3.2 Idempotencia: `MessageId = EventId/OrderId` y índice único `SourceOrderId` en PurchaseOrder.
- [ ] 3.3 `SalesEventsConsumer`: dead-letter en fallos permanentes (`result.IsFailure`, JSON inválido, Subject desconocido) y Abandon solo en transitorios.
      Configurar `MaxDeliveryCount` y alerta sobre DLQ.
- [ ] 3.4 `SalesEventsConsumer`: cierre limpio (try/catch de cancelación y `StopProcessingAsync` en finally).
- [ ] 3.5 El evento debe armarse desde `order.Items`, no desde `request.Items`.
- [ ] 3.6 Decidir: borrar `IEventPublisher`/`AzureServiceBusPublisher` (código muerto) o convertirlos en handlers reales del outbox.

## Fase 4: P3 y dominio
- [ ] 4.1 P3: `Supplier` y `ProductSupplier` en schema `purchases`; el consumer agrupa ítems por proveedor (una PurchaseOrder por proveedor).
      Productos sin proveedor: dead-letter o Draft. Reemplaza `Guid.NewGuid()` en `SalesEventsConsumer`.
- [ ] 4.2 `ErrorType` en `Error` (Validation, NotFound, Conflict, Unauthorized, Failure) y traducción a ProblemDetails
      (400/404/409/401) en un solo lugar. Hoy `Update`/`Delete` con id inexistente devuelven 400.
- [ ] 4.3 `Order`: agregar `MarkAsDelivered()` (el estado `Delivered` es inalcanzable) y reemplazar `Action` string por enum.
- [ ] 4.4 `OrderItem.IncreaseQuantity` debe devolver `Result` en vez de lanzar `ArgumentException`.
- [ ] 4.5 Constructor de `Order` privado; evitar un `OrderUpdatedEvent` por ítem durante la creación.
- [ ] 4.6 Middleware: migrar a `IExceptionHandler` + `AddProblemDetails()`; no exponer `exception.Message` en 5xx.

## Fase 5: Después
- [ ] 5.1 Auth real: tabla `Users` con hash; solo Sales emite JWT y Purchases valida. Rate limiting en login. `sub` estable.
- [ ] 5.2 P4: tests de `UpdateOrderCommandHandler`, `LoginCommandHandler`, validators, `ValidationPipelineBehavior`,
      handlers Update/Delete de Purchases, `Result`/`Error`. Gate de cobertura en CI (empezar en 55%, subir hasta 80%).
      Opcional: tests de Infrastructure con Testcontainers SQL Server y de API con `WebApplicationFactory`.
- [ ] 5.3 P7: smoke test de `/health` tras el deploy, `--revision-mode multiple` y rollback con `az containerapp ingress traffic set`.
      Separar creación de infraestructura del deploy (quitar el `create || update`).
- [ ] 5.4 P5: NoOp publisher/dispatcher para desarrollo local sin Service Bus.
- [ ] 5.5 P6: Azure API Management (evaluar tier Consumption por costo; verificar precio vigente).

## Decisiones pendientes
- ¿El restock se dispara al crear la orden (hoy) o al confirmarla? Hoy una orden cancelada ya generó compra.
- ¿Orden Confirmed puede seguir agregando ítems? (hoy `AddItem` lo permite).
- Los secrets en `appsettings.Development.json` de ambos servicios (password de SQL y JWT `SecretKey`) ya
  están commiteados en el historial de git — borrarlos del archivo no los borra del historial. Son solo de
  dev, así que no es crítico, pero falta decidir: ¿se aceptan como quemados-pero-dev-only (documentar que
  nunca deben reusarse en otro ambiente) o se rotan y se reescribe el historial? Anotar la decisión en
  "Decisiones tomadas" una vez resuelta.

## Backlog menor (sin fecha)
Paginación de `GetAllOrders` · mover duplicados a `Shared` (o borrar `Shared.Infrastructure`, que está vacío) ·
namespace incorrecto de `JwtTokenGenerator` en Purchases · Dockerfile con `USER $APP_UID` ·
healthcheck de compose sin `curl` · `Directory.Packages.props`, `.editorconfig`, `global.json`, README ·
versiones desalineadas de ServiceBus (7.18.4 vs 7.20.1) · consolidar los 3 pipelines · pipeline con trigger de PR ·
`UseHttpsRedirection` detrás del ingress · CORS y `AllowedHosts` · `TimeProvider` en lugar de `DateTime.UtcNow`.

## Decisiones tomadas
- 2026-11-27: se adelantó la tarea 2.5 (Fase 2) estando todavía en Fase 1, a pedido explícito del
  usuario — Purchases quedó con el mismo patrón de Key Vault que Sales (env var → config → omitir),
  sin `IsProduction()` ni URI hardcodeada. Motivo: se estaba revisando `launch.json`/Key Vault y
  convenía resolver la asimetría entre servicios de una sola vez en vez de dejarla para después.
- 2026-11-27: `AZURE_KEYVAULT_URI` queda activo a propósito en el `launch.json` de **Sales**
  (`Debug Sales API`) para validar manualmente que el acceso a Key Vault está bien configurado,
  debugueando con F5 en vez de desplegar para probarlo. No es el default esperado documentado en
  CLAUDE.md, pero es intencional — no "corregir" sin volver a verificar con el usuario. En
  **Purchases** se dejó explícitamente SIN esa variable en `launch.json` (F5 100% local), porque el
  usuario priorizó que el servicio quede como debe ir en producción, no probar Key Vault en debug.

# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Qué es esto

UnderworldAPI es una solución .NET 10 con dos microservicios desplegables de forma independiente
— **Sales** y **Purchases** — que se comunican de forma asíncrona vía Azure Service Bus. Cada
servicio sigue Clean Architecture (API → Application → Domain ← Infrastructure) y CQRS mediante
MediatR. No hay base de datos compartida; los servicios están desacoplados y solo se comunican
entre sí a través de integration events.

## Plan de mejoras

Hay un plan de mejoras en curso, con fases ordenadas, reglas de trabajo y estado actual, en
@docs/PLAN.md. Consultarlo antes de tocar seguridad, despliegue en Azure, el bus de mensajes o el
dominio — ahí está el "siguiente paso" vigente y las decisiones ya tomadas/pendientes.

## Comandos

### Build
```bash
dotnet build                                                    # whole solution (UnderworldAPI.slnx)
dotnet build src/Services/Sales/UnderworldAPI.Sales.API/UnderworldAPI.Sales.API.csproj
dotnet build src/Services/Purchases/UnderworldAPI.Purchases.API/UnderworldAPI.Purchases.API.csproj
```

### Test
```bash
dotnet test                                                      # all test projects
dotnet test tests/UnderworldAPI.Sales.Domain.Tests/UnderworldAPI.Sales.Domain.Tests.csproj
dotnet test tests/UnderworldAPI.Sales.Application.Tests/UnderworldAPI.Sales.Application.Tests.csproj
dotnet test tests/UnderworldAPI.Purchases.Domain.Tests/UnderworldAPI.Purchases.Domain.Tests.csproj
dotnet test tests/UnderworldAPI.Purchases.Application.Tests/UnderworldAPI.Purchases.Application.Tests.csproj

# Single test
dotnet test tests/UnderworldAPI.Sales.Application.Tests --filter "FullyQualifiedName~CreateOrderCommandHandlerTests.Handle_WithValidCommand_ShouldCreateOrderAndReturnId"
```
El pipeline de CI (`pipelines/azure-pipelines.yml`) corre estos cuatro test projects por separado
con `--collect:"XPlat Code Coverage"` y publica resultados `trx`/cobertura — solo existen test
projects de Domain y Application por servicio (no hay test projects de API/Infrastructure).

Stack de testing: xUnit + FluentAssertions + NSubstitute (`Substitute.For<T>()` para mockear
repositories/`IUnitOfWork`/publishers). Los tests de Domain prueban aggregates/value objects
directamente; los de Application prueban los command/query handlers de MediatR con dependencias
mockeadas.

### Correr localmente
Hay dos formas de levantar un servicio:
1. **F5 / VS Code debug** — `.vscode/launch.json` tiene configs "Debug Sales API" / "Debug Purchases
   API", cada una con un `preLaunchTask` (`.vscode/tasks.json`: `build-sales` / `build-purchases`).
   Corren contra `appsettings.Development.json` directamente (sin Docker, sin Key Vault a menos que
   se descomente `AZURE_KEYVAULT_URI` en el bloque de env).
2. **Docker Compose** — `docker-compose.yml` (base, sin overrides de dev) + `docker-compose.override.yml`
   (gitignored — copiar desde `docker-compose.override.yml.example`) levanta `sales-api`,
   `purchases-api`, y un contenedor `sqlserver`. Los secrets vienen de `.env` (copiar desde
   `.env.example`): `SQL_SA_PASSWORD`, `SALES_DB_CONNECTION_STRING`, `PURCHASES_DB_CONNECTION_STRING`,
   `SERVICE_BUS_CONNECTION_STRING`.
   ```bash
   docker compose up --build
   ```

Ambos servicios exponen documentación de la API vía Scalar (reemplazo de Swagger UI) en `/scalar/v1`
en Development, y un health check en `/health`. En Development, `Program.cs` llama a
`dbContext.Database.MigrateAsync()` automáticamente al arrancar — no hace falta correr
`dotnet ef database update` manualmente en local.

### Migrations de EF Core
Se corren desde el proyecto `*.Infrastructure` correspondiente (cada servicio tiene su propio
`DbContext` y carpeta de migrations bajo `Persistence/Migrations`):
```bash
dotnet ef migrations add <Name> \
  --project src/Services/Sales/UnderworldAPI.Sales.Infrastructure \
  --startup-project src/Services/Sales/UnderworldAPI.Sales.API
```
(cambiar `Sales` por `Purchases` según corresponda).

## Arquitectura

### Layering por servicio (misma forma para Sales y Purchases)
```
<Service>.API             ASP.NET Core host: Controllers, Program.cs, JWT/versioning/OpenAPI wiring
<Service>.Application      MediatR commands/queries + handlers, FluentValidation validators,
                           AutoMapper profiles, DTOs, abstractions (IUnitOfWork, IEventPublisher)
<Service>.Domain           Aggregates, value objects, domain events, domain exceptions, repository
                           ports (interfaces only — no EF/infra dependency)
<Service>.Infrastructure   EF Core DbContext + migrations + repositories, Azure Service Bus
                           publisher/consumer, JWT token generator
```
Dirección de dependencias: API → Application → Domain, e Infrastructure → Application/Domain
(nunca al revés — Domain no depende de Infrastructure ni de Application).

`src/Shared/UnderworldAPI.Shared.Domain` contiene primitivas cross-service usadas por ambos
servicios: `Result`/`Result<T>`/`Error` (outcome type estilo railway — los handlers devuelven
`Result<T>` en vez de lanzar excepciones para fallos esperados), tipos base
`AggregateRoot`/`Entity`/`ValueObject`/`IDomainEvent`, `ITokenGenerator`, y
`OrderCreatedIntegrationEvent` (el contrato cross-service, ver abajo).
`UnderworldAPI.Shared.Infrastructure` actualmente no tiene contenido real (placeholder `Class1.cs`).

### Pipeline de CQRS (por servicio, conectado en `Application/DependencyInjection/ApplicationServiceExtensions.cs`)
MediatR registra todos los handlers del assembly más un `ValidationPipelineBehavior<,>` abierto que
corre los validators de FluentValidation antes de ejecutar un handler y corta el flujo devolviendo
un `Result` fallido si hay errores de validación. Los profiles de AutoMapper mapean los aggregates
de dominio a DTOs.

### Integración cross-service (Sales → Purchases, hoy unidireccional)
Esta es la parte que requiere leer varios archivos/proyectos para entenderla completa:
1. `Sales` crea una `Order` → `CreateOrderCommandHandler` la persiste, y luego publica un
   `OrderCreatedIntegrationEvent` (definido en `UnderworldAPI.Shared.Domain`) vía
   `IIntegrationEventPublisher` → `IntegrationEventPublisher` (Sales.Infrastructure) → topic de
   Azure Service Bus `sales-events`.
2. `Purchases.Infrastructure.Messaging.SalesEventsConsumer` (un `BackgroundService`, singleton)
   escucha en el topic `sales-events` / subscription `purchases-restock-subscription`. Al recibir un
   `OrderCreatedIntegrationEvent`, resuelve un `ISender` scoped (vía `IServiceScopeFactory`, ya que
   el consumer mismo es singleton) y despacha un `CreatePurchaseOrderCommand` para generar
   automáticamente una `PurchaseOrder` de restock que espeja los items vendidos.
3. Hay un segundo camino de publicación, separado del anterior: `IEventPublisher`/
   `AzureServiceBusPublisher` publica domain events crudos (`IDomainEvent`) a un topic derivado del
   nombre del tipo de evento (PascalCase → kebab-case, sufijo `Event` removido) — usado para otros
   domain events, distinto del camino de `IIntegrationEventPublisher` usado específicamente para
   `OrderCreatedIntegrationEvent`. No confundir ambas abstracciones de publisher al rastrear cómo
   llega un evento a Service Bus.

### Resolución de config y secrets (ver comentarios en cada `Program.cs` — difieren entre servicios)
- **Sales**: lee primero la env var `AZURE_KEYVAULT_URI`, y si no está usa `AzureKeyVault:Uri` de
  config; si ninguna está configurada, se omite Key Vault por completo (en dev local se usa
  `appsettings.Development.json` o `.env`/override de compose). Usa `DefaultAzureCredential` con la
  mayoría de credential sources no-CLI excluidas.
- **Purchases**: solo conecta Key Vault cuando `IsProduction()`, con una URI de Key Vault
  hardcodeada.
- La autenticación JWT (`AddJwtAuthentication`) se agrega *después* de la config de Key Vault en
  ambos servicios, ya que la secret key puede venir de Key Vault. Orden de resolución del secret:
  `JwtSecretKey` → `Jwt:SecretKey` → lanza excepción.
- `ExceptionHandlingMiddleware` se registra primero en el pipeline en ambos servicios para que
  envuelva todo lo demás.

### Result pattern
Los handlers de Application devuelven `Result` / `Result<T>` (`UnderworldAPI.Shared.Domain.Results`)
en vez de lanzar excepciones para fallos esperados/de negocio — hay que chequear
`IsSuccess`/`IsFailure` y `Error` en vez de usar try/catch. `Result<T>` tiene una conversión
implícita desde `T`, así que los handlers pueden hacer `return order;` directamente. Reservar las
excepciones para casos verdaderamente excepcionales/inesperados (capturados centralmente por
`ExceptionHandlingMiddleware`).

### Detalles pendientes conocidos (no "arreglar" sin antes verificar si es intencional/está en progreso)
- Quedan varios archivos placeholder `Class1.cs` del scaffolding de `dotnet new classlib`
  (proyectos Application/Domain/Infrastructure en ambos servicios, más `Shared.Infrastructure`).
- Algunos nombres de archivo tienen extensión duplicada:
  `Sales.Application/Auth/Commands/Login/LoginCommandValidator.cs.cs`,
  `Sales.Infrastructure/Auth/JwtTokenGenerator.cs.cs`.
- Los test projects `tests/*.Tests` todavía contienen un `UnitTest1.cs` scaffoldeado junto a los
  tests reales.
- Los comentarios en `Program.cs`/DI extensions están en español y explican decisiones no obvias
  específicas de cada ambiente (fallback order de Key Vault, por qué las migrations solo corren
  automáticamente en Dev, por qué JWT se conecta después de Key Vault) — leerlos antes de cambiar
  el comportamiento de startup.

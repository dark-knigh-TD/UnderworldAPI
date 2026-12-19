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

## Nota sobre la revisión cruzada (2026-12-03)
El usuario trajo una lista de tareas de Azure generada por otra sesión de
Claude (ver "Decisiones tomadas" del 2026-12-03). Se comparó ítem por ítem
contra este plan y contra el código/Azure real antes de incorporar nada —
algunos puntos de esa lista (CI-9, CI-10 originales) estaban basados en una
lectura incorrecta de `azure-pipelines.yml` y se corrigieron antes de
sumarlos. El detalle de qué se aceptó, corrigió o descartó quedó en esa
misma entrada de "Decisiones tomadas".

## Estado actual
Última actualización: 2026-12-18
En curso: (ninguna)
Siguiente paso: SEC-2 (usuarios hardcodeados del login, válidos hoy en Azure y públicos
en GitHub). Después: CI-2 antes de pasar el repo a privado; AZ-4 (Service Bus
passwordless) para eliminar también la key `apps-send-listen` de Azure.
Línea base: 58 tests pasando, 53.89% de cobertura (medido 2026-11-27).
Hecho: AZ-1, AZ-2, AZ-3, AZ-7, AZ-12, AZ-13, AZ-14, SEC-1, CI-4, CI-10; CI-5 parcial.
Estado real en Azure: Sales y Purchases en la imagen `:78` (código de develop/main),
ambas con la identidad user-assigned `id-underworld-apps` (sin system-assigned), leen
Key Vault en runtime y no tienen secrets en env vars. Login 200 en ambas.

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
          (ver AZ-9) — probablemente porque antes hubo una Managed Identity system-assigned que se
          perdió al recrearse el Container App (ver AZ-13: una identidad system-assigned se borra
          si el recurso se recrea, no solo se actualiza).
      (f) Probado en vivo: `/` → 404 normal. `GET /api/v1/orders` sin token → 500 (no 401) porque
          `Jwt:SecretKey` vacío rompe la construcción del `SymmetricSecurityKey` en cualquier
          endpoint `[Authorize]`, ni siquiera llega a la BD. `POST /auth/login` → 404 inesperado,
          probablemente porque la imagen `:63` es código viejo, de antes de esta ruta.

- [x] AZ-2 Rotar la Service Bus `RootManageSharedAccessKey` del namespace
      `underworld-servicebus`. Quedó expuesta en texto plano como env var de la revisión vieja
      (visible con `az containerapp revision show`), en `docker-compose.override.yml`, y en esta
      conversación al diagnosticar AZ-1 y AZ-12. Es la llave raíz del namespace completo, no una
      acotada.
      ACTUALIZACIÓN (ver AZ-12, confirmado 2026-12-03): la key que tiene la revisión vieja de
      Azure YA NO es la vigente (no coincide con la primary/secondary real del namespace) — ese
      camino probablemente ya está roto, independiente de esta rotación. La key que SÍ es la
      vigente es la que está en `docker-compose.override.yml` (local) — esa es la que hay que
      rotar, y es la que realmente quedó expuesta en esta conversación.
      Plan sugerido: crear una SAS policy nueva con permisos Send/Listen acotados (no Manage),
      actualizarla en Key Vault y en `docker-compose.override.yml` a la vez, confirmar que Sales
      sigue publicando (una vez que AZ-6 permita probar `POST /orders` de punta a punta), y recién
      ahí deshabilitar la `RootManageSharedAccessKey` vieja.
      ACTUALIZACIÓN (2026-12-09, confirmado en vivo): la primary key VIGENTE está en Key Vault
      (`ServiceBusConnectionString`) y la imagen `:74` de Purchases la imprime en los logs de
      consola (el `Console.WriteLine` de SEC-1) en cada arranque, incluido cada scale-from-zero
      → quedó guardada en Log Analytics. Se verificó comparando contra
      `authorization-rule keys list` sin imprimir la key (primary: SÍ, secondary: no).
      Rotar ANTES de quitar ese `WriteLine` filtraría también la key nueva.
      Orden obligatorio: SEC-1 → CI-4 (redeploy de Purchases) → AZ-2.
      Alternativa de fondo: auth passwordless a Service Bus con Managed Identity (AZ-4) — sin
      key que rotar ni filtrar; la `RootManageSharedAccessKey` se podría deshabilitar por completo.
      Hecho cuando: la root key vieja está deshabilitada y Sales sigue publicando sin error.
      HECHO 2026-12-18:
      (1) SAS policy nueva `apps-send-listen` a nivel namespace (Send, Listen; sin Manage). Una
          sola policy para ambas apps porque leen el mismo secret; una por app (mínimo
          privilegio real) queda resuelto de raíz con passwordless (AZ-4).
      (2) Su connection string se guardó en Key Vault como versión nueva de
          `ServiceBusConnectionString` sin imprimirla.
      (3) Restart de ambas apps (leen Key Vault y crean el `ServiceBusClient` solo al arrancar):
          /health 200, 401, login 200 desde réplicas nuevas; consumer de Purchases arrancó con
          0 errores de Service Bus.
      (4) Se actualizó la connection string local (`.env` / `docker-compose.override.yml`).
      (5) Se regeneraron Primary y Secondary de `RootManageSharedAccessKey`. Verificado sin
          imprimir: la versión anterior del secret (root) ya no coincide con ninguna key vigente.
      (6) Prueba de punta a punta en local (Docker, Service Bus real): `POST /orders` →
          GUID, y Purchases creó la `PurchaseOrder` de restock. Send y Listen confirmados.
      Durante la prueba, el override tenía la root key literal en sales-api (falló con
      401 InvalidSignature) → ver nota en DOC-2 y BUS-10.

- [x] AZ-3 Activar Key Vault end-to-end para que `JwtSecretKey` (y el resto de secrets) se lean en runtime.
      — **Sales: [x] HECHO 2026-11-30.** Managed Identity (System-assigned) + rol "Key Vault
        Secrets User" sobre `underworld-kv` + `AZURE_KEYVAULT_URI` activo. Se probó con un login
        real (`POST /auth/login` → 200 OK con token válido). Se abandonó el parche intermedio
        (`Jwt__SecretKey` como env var plana copiada de Key Vault) una vez confirmado que la vía
        correcta funciona — ya no existe esa env var en la revisión viva.
      — **Purchases: [x] HECHO 2026-12-09, sin redeploy** (sigue en la imagen `:74`). Identidad
        user-assigned `id-underworld-apps` (AZ-13) + env var `AZURE_CLIENT_ID` (necesaria con
        user-assigned: `DefaultAzureCredential` no tiene identidad por defecto). Bastó con eso:
        la `:74` ya traía la URI de Key Vault dentro de `if (IsProduction())` y
        `ASPNETCORE_ENVIRONMENT=Production`. Revisión `--0000012`: `/health` 200, `GET
        /api/v1/purchase-orders` sin token 401 (antes 500), `POST /api/v1/auth/login` 200 con
        token. Se borraron las env vars con secrets (`Jwt__SecretKey`,
        `ConnectionStrings__PurchasesDb`, `AzureServiceBus__ConnectionString`): el código lee
        primero los nombres de Key Vault (`JwtSecretKey`, `PurchasesDbConnectionString`,
        `ServiceBusConnectionString`). Quedan solo `ASPNETCORE_ENVIRONMENT`,
        `AzureServiceBus__TopicName`, `AzureServiceBus__SubscriptionName` y `AZURE_CLIENT_ID`.
        Lo que toca la BD sigue sin funcionar hasta AZ-6 (igual que Sales).
        Historial (decisión anterior, ya superada): **sin tocar** — decisión explícita del usuario (2026-11-30):
        dejarlo como está hasta un redeploy real con el código actual (ver CI-4), en vez de aplicar
        el mismo parche que a Sales.
        Nota para cuando se retome: la imagen vieja de Purchases tiene la URI de Key Vault
        hardcodeada dentro de un `if (IsProduction())`, y esa URI coincide con la real
        (`https://underworld-kv.vault.azure.net/`). Es POSIBLE que solo con darle Managed Identity +
        rol "Key Vault Secrets User" (sin redeploy, sin tocar código) ya alcance para que esa rama
        funcione — no se probó. Si no alcanza, hace falta el redeploy de CI-4.
        NOTA (2026-12-03, ver AZ-13): si se retoma, considerar usar la identidad user-assigned de
        AZ-13 en vez de repetir el enfoque system-assigned de Sales.
      NOTA (2026-12-17): se borraron también las env vars con secrets de Sales
      (`ConnectionStrings__SalesDb`, `AzureServiceBus__ConnectionString`) — revisión `--0000014`.
      El código lee primero `SalesDbConnectionString`/`ServiceBusConnectionString` de Key Vault.

- [ ] AZ-4 Managed Identity completa: rol "AcrPull" sobre el ACR (hoy se sigue usando el admin
      user/password de `underworldacr`) y roles de Service Bus (Data Sender/Receiver) si en algún
      momento se migra de connection string a auth por identidad en el `ServiceBusClient`.
      Causa raíz confirmada en AZ-1 — sin Managed Identity, ninguna revisión que use Key Vault
      puede activar (ya resuelto para Key Vault en Sales vía AZ-3; esto es lo que falta: ACR + SB).
      NOTA (2026-12-03, ver AZ-13): evaluar si conviene hacer esto ya directamente sobre la
      identidad user-assigned de AZ-13 en vez de sobre la system-assigned de Sales, para no tener
      que repetir el trabajo.
      NOTA (2026-12-09): el rol "AcrPull" ya está asignado a `id-underworld-apps` sobre
      `underworldacr`, pero todavía no se usa (los Container Apps siguen con el admin user del ACR).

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
      NOTA (2026-12-17): al migrar Sales (AZ-13) se borró su rol ANTES de quitar la
      system-assigned, así que no se sumó un tercer huérfano. Revisar también el SP
      `043b00eb-…` (service connection `ACR-UnderworldAPI`, AcrPush) cuando se reemplace (CI-13).

- [ ] AZ-10 (futuro) Azure API Management — evaluar tier Consumption por costo, verificar precio
      vigente antes de decidir.

- [ ] AZ-11 NUEVO (2026-12-03, del otro Claude — sin verificar por esta sesión) — Revocar una API
      key de Anthropic que habría quedado visible completa en una captura de terminal y en el
      historial de zsh. Revocar en console.anthropic.com → API Keys, crear otra solo si hace
      falta, y limpiar el historial de zsh. No se pudo confirmar desde esta sesión (no hay
      contexto de esto en esta conversación) — tomarlo en serio igual, independiente del resto
      del plan, no es algo que dependa de verificación cruzada.
      Hecho cuando: la key vieja aparece revocada en la consola de Anthropic.

- [x] AZ-12 Verificado 2026-12-03 (hallazgo del otro Claude, confirmado en vivo con
      `az servicebus namespace authorization-rule keys list`): la Service Bus key embebida en la
      revisión vieja de Azure (`--0000001`) NO coincide con la primary ni la secondary key
      vigentes del namespace — está invalidada/rotada desde hace tiempo. Esto cambia el motivo de
      AZ-2 (ver nota ahí) sin bajarle la prioridad.

- [x] AZ-13 NUEVO (2026-12-03, del otro Claude) — Crear una identidad Managed **user-assigned**
      (ej. `id-underworld-apps`) con los roles "Key Vault Secrets User" y "AcrPull", y asociarla a
      los dos Container Apps, en vez de usar system-assigned (como quedó en Sales por AZ-3).
      Motivo: una identidad system-assigned se BORRA si el Container App se recrea (no solo se
      actualiza) — esto probablemente explica los 2 role assignments huérfanos de AZ-1(e)/AZ-9.
      Una identidad user-assigned es un recurso aparte, sobrevive a un recreate del Container App.
      — [x] Identidad `id-underworld-apps` creada (2026-12-09) en `rg-underworld-dev`, con
        "Key Vault Secrets User" sobre `underworld-kv` y "AcrPull" sobre `underworldacr`.
      — [x] Asignada a Purchases + `AZURE_CLIENT_ID` (ver AZ-3).
      — [x] Sales migrada (2026-12-17): se le asignó `id-underworld-apps` + `AZURE_CLIENT_ID`
        (revisión `--0000013`), se probaron /health 200, 401 y login 200; luego se borró el rol
        "Key Vault Secrets User" de su system-assigned (principal `51f7c7ef-…`, era su único rol)
        y se quitó esa identidad. Prueba definitiva: login 200 en una réplica arrancada DESPUÉS
        del cambio. Sin código ni redeploy (se confirmó que `DefaultAzureCredential` no excluye
        Managed Identity y toma `AZURE_CLIENT_ID` del ambiente).

- [x] AZ-14 Verificado 2026-12-03 (hallazgo del otro Claude, confirmado con
      `az servicebus namespace show --query sku`): el namespace `underworld-servicebus` es tier
      **Standard**, confirmado. Standard tiene un cargo base mensual (~$10/mes), no es puramente
      consumo — corriendo desde mayo 2026, puede que ya esté generando ese costo recurrente.
      Verificar con la factura real de Azure (no se pudo chequear "Cost Analysis" desde esta
      sesión).

- [ ] AZ-15 NUEVO (2026-12-03, del otro Claude — sin verificar, chequeo bloqueado en esta sesión) —
      Confirmar que el budget alert `underworld-dev-budget` ($10, alerta al 80%) quedó creado y
      que no se duplica con uno llamado `BudgetFree` ($1.25). Pendiente correr
      `az consumption budget list` con permiso del usuario.

- [ ] AZ-16 NUEVO (2026-12-03, del otro Claude) — Alertas operativas en Azure Monitor: crash loop
      de Container Apps, mensajes yendo a dead-letter (ligado a BUS-3), y tasa de errores 5xx.

- [ ] AZ-17 NUEVO (2026-12-03) — Documentar y no tocar el resource group `VisualStudioOnline-*`
      (confirmado que existe con `az group list`, región `centralus`, separado de
      `rg-underworld-dev`) — probablemente un recurso auto-creado por la integración de Azure
      DevOps con la suscripción, no un resource group del proyecto. No borrar sin confirmar antes
      qué lo usa.

- [ ] AZ-18 NUEVO (2026-12-18) — Borrar el topic `purchases-events` de `underworld-servicebus`:
      no tiene subscriptions ni lo usa el flujo actual (Sales publica a `sales-events`).
      Probable resto de una configuración vieja. Confirmar antes que nada lo referencie
      (`IEventPublisher` deriva nombres de topic de los domain events, ver BUS-6).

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
      NOTA (2026-12-03): aunque el repo pase a privado, lo que ya está publicado en el historial
      de git (la Service Bus key vieja, la password de SQL de dev, la JWT dev key) debe seguir
      considerándose expuesto — cualquiera pudo haberlo clonado/forkeado mientras era público.
      Pasar a privado no retroactivamente protege eso; solo AZ-2/SEC-9/AZ-6 (rotar/reemplazar esos
      valores) lo resuelve de verdad.

- [ ] CI-3 Quitar `ACR_USERNAME`/`ACR_PASSWORD` del pipeline — usar el rol "AcrPull" vía Managed
      Identity en su lugar (requiere AZ-4 resuelto primero).

- [x] CI-4 Redeploy real de Purchases con el código actual del repo (que ya tiene el fix de AZ-7) —
      es el paso que falta para que Purchases pueda eventualmente usar Key Vault como Sales.
      NOTA (2026-12-11): Purchases ya usa Key Vault sin redeploy (AZ-3); el redeploy hace falta
      ahora para sacar de Azure la imagen `:74` que imprime la key (SEC-1). Se hace por el
      pipeline al mergear develop → main (agente self-hosted, sin costo), no con `az acr build`
      (ACR Tasks cobra por build). El código nuevo ya no tiene la URI de Key Vault hardcodeada
      (AZ-7): necesita la env var `AZURE_KEYVAULT_URI`, que el Deploy corregido ahora setea.
      HECHO 2026-12-12: run del pipeline en main → imagen `:78` en Sales y Purchases.
      Verificado: revisiones Healthy con el 100% del tráfico, identidades intactas,
      `AZURE_KEYVAULT_URI` presente, /health 200, 401 y login 200 en ambas, y 0 líneas
      `[DEBUG]` en los logs de Purchases. Durante el deploy aparecieron dos problemas del
      agente/pipeline (ver CI-7 y CI-13).

- [~] CI-5 Separar la creación de infraestructura del deploy — quitar el patrón `create || update`
      del pipeline.
      — [x] (2026-12-11) El Deploy de `azure-pipelines.yml` ya no usa `create || update`: solo
        `az containerapp update --image ... --set-env-vars AZURE_KEYVAULT_URI=... -o none`.
        Motivo: `create` sobre una app existente la reemplaza (PUT completo) y borra identidad y
        env vars — probable causa de los roles huérfanos de AZ-9. `-o none` evita volcar el JSON
        de la app (con env vars) en los logs del pipeline.
      — [ ] Falta: separar la creación de infraestructura (hoy no hay IaC; la carpeta
        `pipelines/infrastructure/` está vacía).

- [ ] CI-6 Smoke test de `/health` después de cada deploy, `--revision-mode multiple` y rollback
      con `az containerapp ingress traffic set` si el smoke test falla. Alternativa más simple para
      el rollback: `az containerapp update --image <tag-anterior>` directo sobre el Container App.

- [ ] CI-7 Consolidar los 3 pipelines (`azure-pipelines.yml`, `sales-service-pipeline.yml`,
      `purchases-service-pipeline.yml`) — hoy no está claro cómo se coordinan entre sí, y de hecho
      pueden dispararse los dos a la vez sobre un mismo push a `main` (uno sin filtro de paths, el
      otro con filtro) — riesgo real de deploys duplicados/en carrera sobre el mismo Container App.
      CORRECCIÓN (2026-12-11): `azure-pipelines.yml` corre SOLO con push a `main` (no `develop`) y
      en un agente self-hosted (pool `Default`, Mac del usuario — elegido para no generar costos).
      Los pipelines por servicio (`sales-`/`purchases-service-pipeline.yml`) NO están registrados
      en Azure DevOps: no corrieron con el push a `develop` del 2026-12-09. Hoy el riesgo de
      deploys en carrera no se da en la práctica. Además apuntan a `rg-underworld-prod` (CI-1) y
      usan service connections con otros nombres (`AzureServiceConnection`,
      `AzureContainerRegistry`) — parecen scaffolding inicial (17 abr) que nunca se activó.
      Dirección decidida por el usuario: un pipeline por microservicio y reducir
      `azure-pipelines.yml` — se analiza después (incluyendo usar el agente self-hosted en vez de
      `ubuntu-latest`).
      NOTA (2026-12-12): `PublishCodeCoverageResults@2` trae un binario `osx-x64` y el agente
      (Mac M4, arm64) falló con "spawn error -86" (arquitectura incorrecta) hasta instalar
      Rosetta 2. Al rehacer los pipelines: `continueOnError: true` en esa task, para que la
      cobertura no pueda frenar un deploy.

- [ ] CI-8 Agregar un pipeline (o stage) con trigger de Pull Request, no solo de push a
      main/develop.
      CORRECCIÓN (2026-12-11): hoy el único pipeline registrado (`azure-pipelines.yml`) corre solo
      con push a `main` — `develop` no tiene ninguna validación automática (ver CI-7).

- [ ] CI-9 CORREGIDO (2026-12-03) — El otro Claude sugirió limpiar `ConnectionStrings__*` con
      `sqlserver,1433` y una `AzureServiceBus__ConnectionString` plana del Stage 3 (Deploy) de
      `azure-pipelines.yml`, y corregir el `AzureServiceBus__TopicName` de Purchases de
      `purchases-events` a `sales-events`. **Se verificó releyendo el archivo completo: esto es
      incorrecto.** El `az containerapp create` de ese pipeline ya solo setea
      `ASPNETCORE_ENVIRONMENT`, `AZURE_KEYVAULT_URI` y `AzureServiceBus__TopicName` (ya en
      `sales-events`, con `SubscriptionName` ya agregado para Purchases) — no tiene esos valores
      rotos. Esos valores viven únicamente en `docker-compose.override.yml` (local, para Docker) y
      como env vars manuales de la revisión vieja en Azure — no en este pipeline. No hace falta
      ninguna limpieza acá. (Posible causa del error: confundir `docker-compose.override.yml` con
      el pipeline.)

- [x] CI-10 CORREGIDO (2026-12-03) — El otro Claude sugirió agregar `AZURE_KEYVAULT_URI` al
      `az containerapp create` del pipeline — **ya está ahí**, no hace falta agregarlo. Lo que sí
      falta de verdad es el flag de identidad (`--system-assigned`, o mejor, asociar la identidad
      user-assigned de AZ-13 una vez que exista) — eso es lo único real que falta en ese comando.
      RESUELTO de otra forma (2026-12-11): al quitar el `create` del pipeline (CI-5) ya no hace
      falta pasar la identidad — `update` conserva la que tiene cada app. `AZURE_KEYVAULT_URI` se
      sigue seteando en el `update` (`--set-env-vars` agrega/actualiza sin borrar las demás).

- [ ] CI-11 NUEVO (2026-12-03, del otro Claude) — Gate de secrets: gitleaks como hook pre-commit y
      como paso del pipeline. Más importante si el repo pasa a privado (CI-2) y se pierde el push
      protection gratuito de GitHub para repos públicos.

- [ ] CI-13 NUEVO (2026-12-12) — El secret del SP de la service connection `ACR-UnderworldAPI`
      (`darkknight-dev-UnderworldAPI-…`, appId `043b00eb-…`) venció el 2026-07-31 (DevOps lo
      creó con vigencia de 3 meses) → push al ACR con 401. Se renovó (2026-12-12), pero va a
      volver a vencer: las conexiones "Docker Registry" no ofrecen workload identity federation
      (solo Service Principal o Managed Service Identity). La conexión `Azure-UnderworldAPI` ya
      usa federation (sin secret). Fix: reemplazar el `Docker@2 login` por `AzureCLI@2` con
      `Azure-UnderworldAPI` + `az acr login --name underworldacr`, y después borrar la conexión
      `ACR-UnderworldAPI` y su SP. (Se usa CI-13 y no CI-12 porque ese número ya aparece en
      "Decisiones tomadas" del 2026-12-03, fundido en CI-6.)

---

## Sección Código — seguridad e higiene (SEC)

- [x] SEC-1 Quitar el `Console.WriteLine` de debug que imprime la connection string de Service Bus
      (`Purchases.Infrastructure/DependencyInjection/InfrastructureServiceExtensions.cs`, líneas
      52-55). Hecho cuando: no hay `Console.WriteLine` con secrets en `src/`.
      ACTUALIZACIÓN (2026-12-09): confirmado que la imagen `:74` desplegada también lo tiene y
      que imprime la primary key VIGENTE (leída de Key Vault) en los logs de Azure en cada
      arranque. Requiere además el redeploy de CI-4 para que tenga efecto. Bloquea a AZ-2.
      HECHO 2026-12-09 (código): se quitaron las 3 líneas de debug (incluida una tercera,
      `[DEBUG] Final value`). Búsqueda en src/ limpia (Console/Debug/Trace.Write y logs con
      secrets: 0). Build y tests verdes. Sin efecto en Azure hasta el redeploy de CI-4; la key
      que ya quedó en Log Analytics solo se resuelve rotándola (AZ-2).

- [ ] SEC-2 Deshabilitar el login hardcodeado fuera de Development (`LoginCommandHandler.cs` en
      Sales y en Purchases, usuarios `*@underworld.com`). Hecho cuando: en `Production` el endpoint
      `/auth/login` no acepta esas credenciales. (Versión acotada de SEC-3 — hacer esto primero si
      SEC-3 todavía no es viable.)
      NOTA (2026-12-03): además de deshabilitarlo en Production, considerar sacar las credenciales
      literales (`admin@underworld.com` / `Admin123!`, etc.) del código fuente — hoy están
      hardcodeadas en el diccionario `_users` de `LoginCommandHandler`.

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
      NOTA (2026-12-03): mismo razonamiento aplica a la password `Underworld@2026!` dondequiera que
      se haya reutilizado — asegurar que Azure SQL (AZ-6) use una distinta de verdad.

- [ ] SEC-10 Healthcheck de `docker-compose.yml` sin `curl` disponible en la imagen.

- [ ] SEC-11 `UseHttpsRedirection()` detrás del ingress de Container Apps (que ya termina TLS) —
      revisar si genera redirects innecesarios o loops.

- [ ] SEC-12 Revisar CORS y `AllowedHosts` (hoy `"*"` en `appsettings.json` de ambos servicios).

- [ ] SEC-13 NUEVO (2026-12-03, del otro Claude) — Configurar `.claude/settings.json` con
      `permissions.deny` para `Read(./.env)`, `Read(./.env.*)` y
      `Read(./docker-compose.override.yml)`, y confirmar que las ediciones siguen pidiendo
      aprobación manual. Motivo confirmado en esta misma sesión: se leyó
      `docker-compose.override.yml` para sacar info de puertos, y de paso quedó expuesto su
      contenido (incluida una Service Bus key) en el output de una herramienta.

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

- [ ] DOM-11 NUEVO (2026-12-03, del otro Claude) — Una vez resuelta la decisión de DOM-8, agregar
      test de regresión de que una orden `Cancelled` no dispare restock (depende de DOM-8).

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

- [ ] BUS-10 NUEVO (2026-12-03, del otro Claude, confirmado leyendo `CreateOrderCommandHandler`) —
      Retry/backoff (y considerar circuit breaker) al publicar a Service Bus desde Sales. Hoy, si
      `integrationEventPublisher.PublishOrderCreatedAsync(...)` falla DESPUÉS de que la Order ya se
      guardó (`SaveChangesAsync` ya corrió), la excepción sube sin control: el cliente recibe 500
      pero la Order quedó creada en la base — y el integration event se pierde sin ningún reintento.
      Mitiga hasta que exista el outbox de BUS-1 (que resuelve esto de raíz).
      CASO REAL (2026-12-18): en la prueba local de AZ-2, Sales tenía una key inválida → el
      `POST /orders` guardó la orden y falló al publicar (401) → el cliente recibió 500, la
      orden quedó en la base y nunca se generó su restock en Purchases.

---

## Sección Testing y calidad (TEST)

- [ ] TEST-1 Tests pendientes: `UpdateOrderCommandHandler`, `LoginCommandHandler`, validators,
      `ValidationPipelineBehavior`, handlers Update/Delete de Purchases, `Result`/`Error`. Gate de
      cobertura en CI (empezar en 55%, subir hasta 80%). Opcional: tests de Infrastructure con
      Testcontainers SQL Server y de API con `WebApplicationFactory`.

- [ ] TEST-2 NUEVO (2026-12-03, promovido de una nota que ya existía en "Estado actual") —
      Reconciliar la cobertura: este plan dice 53.89% (medido 2026-11-27) pero la línea base
      original decía 55.12%. Entender la diferencia real (archivos nuevos sin tests, cambios en
      exclusiones, metodología de medición distinta) antes de fijar el gate de cobertura de TEST-1
      sobre un número que no está claro de dónde salió.

- [ ] TEST-3 NUEVO (2026-12-03, del otro Claude) — Test de arranque: un test que construya el host
      con configuración de Production y verifique que no falla al resolver servicios. Habría
      detectado, por ejemplo, el `ServiceBusClient` con connection string vacía, o problemas
      similares de configuración, antes de desplegar.

---

## Sección Documentación (DOC)

- [ ] DOC-1 Corregir CLAUDE.md:
      (a) ambos servicios usan la BD `UnderworldDB` con schemas `sales` y `purchases` (decisión de
          presupuesto, intencional);
      (b) `IEventPublisher`/`AzureServiceBusPublisher` hoy no se usan (código muerto, ver BUS-6);
      (c) ya está resuelto — `CLAUDE.md` apunta a `@docs/PLAN.md` desde la sección "Plan de trabajo".

- [ ] DOC-2 Agregar `Directory.Packages.props`, `.editorconfig`, `global.json` y un README al repo
      (hoy ninguno existe).
      NOTA (2026-12-03): el README debería incluir el flujo de onboarding de un dev nuevo —
      copiar `.env.example`/`docker-compose.override.yml.example`, completar valores, etc.
      NOTA (2026-12-18): en `docker-compose.override.yml(.example)` usar
      `AzureServiceBus__ConnectionString=${SERVICE_BUS_CONNECTION_STRING}` (valor solo en
      `.env`) en vez de la connection string literal por servicio. En AZ-2 quedó la key vieja
      copiada en sales-api y la rotación falló en local por eso.

- [ ] DOC-3 Mover `AZURE_SETUP.txt` de `~/Downloads` a `docs/AZURE_SETUP.txt` en el repo (quedó en
      Downloads por el bloqueo de permisos de macOS sobre `~/Documents` del 2026-11-30, ya
      liberado — solo falta el `mv`).

- [ ] DOC-4 NUEVO (2026-12-03) — Ya resuelto en los hechos: existe
      `~/Downloads/Prioridad-Configuracion-dotnet.txt` con la jerarquía completa de configuración
      (appsettings → Key Vault → variables de entorno, con tabla por ambiente: F5, docker-compose,
      Azure). Falta moverlo al repo (mismo bloqueo de permisos que DOC-3) para que cuente como
      documentación real del proyecto y no solo un archivo suelto.

- [ ] DOC-6 NUEVO (2026-12-03, ver AZ-17) — Documentar en `docs/AZURE_SETUP.txt` la existencia del
      resource group `VisualStudioOnline-*` y por qué no se toca.

---

## Decisiones pendientes
- ¿El restock se dispara al crear la orden (hoy) o al confirmarla? Hoy una orden cancelada ya
  generó compra. (ver DOM-8, DOM-11)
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
- 2026-12-02: se comentó `AZURE_KEYVAULT_URI` en el `launch.json` de Sales para poder debuguear
  contra el SQL Server local de Docker Compose (Key Vault pisaba la connection string local con
  una que apunta a `sqlserver,1433`, que no resuelve desde el host). El usuario después volvió a
  descomentarla por su cuenta para retomar la prueba de Key Vault — no se revirtió, se tomó como
  decisión suya.
- 2026-12-03: el usuario trajo una lista de tareas de Azure de otra sesión de Claude
  (`Notes/Underworld/ClaudeCode/TareasAzure.txt`, 23 ítems: AZ-11 a AZ-16, CI-9 a CI-12, SEC-13 a
  SEC-16, BUS-10, DOM-11, TEST-2/3, DOC-4/5/6). Se comparó cada ítem contra este plan y contra el
  código/Azure real antes de aceptar nada:
    - Confirmados en vivo y aceptados: AZ-12 (key de Service Bus de la revisión vieja ya
      invalidada) y AZ-14 (Service Bus es tier Standard, con cargo base ~$10/mes).
    - Aceptados sin poder verificar desde esta sesión: AZ-11 (posible API key de Anthropic
      expuesta — sin contexto de esto en esta conversación) y AZ-15 (budget alerts — el chequeo
      con `az consumption budget list` se bloqueó por permiso).
    - Aceptados tal cual, buenas ideas nuevas: AZ-13, AZ-16, CI-11, SEC-13, BUS-10, DOM-11,
      TEST-2 (promovida de nota existente), TEST-3, DOC-6.
    - **Corregidos antes de aceptar** — CI-9 y CI-10 originales decían que
      `azure-pipelines.yml` tenía `ConnectionStrings__*`/`sqlserver,1433` y una Service Bus
      connection string plana en el Stage 3 de Deploy, y que el `AzureServiceBus__TopicName` de
      Purchases estaba mal. Se releyó el archivo completo: eso es FALSO — esos valores solo
      existen en `docker-compose.override.yml` (local) y como leftover manual en la revisión
      vieja de Azure, no en el pipeline; y el `TopicName`/`SubscriptionName` de Purchases ya
      están correctos ahí. Posible causa: confundir `docker-compose.override.yml` con el
      pipeline. Se reescribieron como CI-9/CI-10 corregidos.
    - Fundidos como notas dentro de tareas existentes (no suman número nuevo, para no duplicar):
      SEC-14/15/16 → notas agregadas a SEC-9, CI-2 y SEC-2; CI-12 → nota agregada a CI-6; DOC-5 →
      nota agregada a DOC-2; DOC-4 → sí quedó como tarea propia porque es un artefacto concreto
      (un archivo) ya creado, no solo una idea.
- 2026-12-09: se dejó Purchases igual que Sales (Key Vault en runtime) antes de seguir con otras
  tareas, a pedido del usuario. Se usó la identidad **user-assigned** `id-underworld-apps`
  (AZ-13) en vez de repetir la system-assigned de Sales, para no rehacer el trabajo después.
  Sales no se tocó (se migra después, dentro de AZ-13). No hizo falta redeploy. Se borraron
  las env vars con secrets de Purchases. Al verificar se descubrió que la Service Bus primary
  key vigente está en los logs de Azure por el `WriteLine` de SEC-1 → nuevo orden obligatorio
  SEC-1 → CI-4 → AZ-2.
  Flujo de trabajo acordado en esta sesión: Claude propone los comandos, el usuario da VoBo y
  Claude los ejecuta; los PRs los hace el usuario.
- 2026-12-11: CI-4 (redeploy de Purchases) se hace por el pipeline al mergear develop → main,
  usando el agente self-hosted del usuario (sin costo), en vez de `az acr build` (ACR Tasks
  cobra por build). Antes de eso se corrigió el Deploy de `azure-pipelines.yml` para usar solo
  `az containerapp update` (CI-5 parcial, CI-10): con `create || update` el merge habría
  reemplazado ambas apps y borrado sus identidades. Se confirmó que solo `azure-pipelines.yml`
  está registrado en DevOps y corre solo con `main`; los pipelines por servicio son scaffolding
  sin registrar. Dirección futura (usuario): un pipeline por microservicio y reducir
  `azure-pipelines.yml` (CI-7) — a analizar después.
- 2026-12-12/17: CI-4 desplegado y verificado (imagen `:78` en ambas apps). Para que el pipeline
  pasara: se instaló Rosetta 2 en el agente (task de cobertura con binario Intel) y se renovó
  el secret vencido de la service connection del ACR como solución temporal (fix de fondo en
  CI-13). Luego se migró Sales a la identidad user-assigned `id-underworld-apps` (AZ-13) y se
  le quitaron las env vars con secrets — ambas apps quedaron con la misma configuración, sin
  identidad system-assigned. Se decidió migrar Sales antes de seguir con AZ-2, a pedido del
  usuario, para dejar ambos servicios iguales.
- 2026-12-18: AZ-2 se resolvió ROTANDO a una SAS policy acotada (`apps-send-listen`, Send +
  Listen), sin código ni deploy, y regenerando las keys root — en vez de ir directo a
  passwordless (AZ-4). Motivo: cerraba la fuga el mismo día, y Docker local va a seguir
  necesitando una SAS key aunque Azure pase a passwordless (los contenedores no tienen el
  `az login` del usuario). Passwordless queda como siguiente paso de fondo (AZ-4).

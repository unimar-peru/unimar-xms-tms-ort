# Runbook de operación de XMS: `LGW-ORT-06` (LOGAWARE, ORT-06)

> **Artefacto:** Runbook de operación (documento de operación)
> **Identificador:** `RBK-XMS-001`
> **Fase:** 5 — Entrega y Operaciones
> **Alcance:** local
> **Estado:** Borrador
> **Versión:** 0.27.0
> **Plantilla canónica:** sin plantilla canónica
> **Deriva de:** [plan de implementación](../02-diseno/plan-implementacion-xms-001.es.md) (paso 2e), [contrato](../02-diseno/contrato-lgw-ort06-xms-001.es.md) y [Blueprint](../02-diseno/blueprint-xms-001.es.md) §6.5.3

---

## Resumen ejecutivo

Cómo encender, vigilar y reparar el adaptador `LGW-ORT-06`. Todo lo que dice el **procedimiento de la cola de errores** y los **umbrales** es **propuesta**: el PRD los deja a la Fase 2 y nadie los ha validado en producción (RR-XMS-07, P-06). La herramienta para repetir una orden de la cola de errores y su responsable (operación de TI) están decididos en [D-032](../../DECISIONS.md#decisiones-locales); lo demás sigue siendo propuesta. LOGAWARE admite **60 llamadas por hora**, dato del área usuaria del 2026-12-28 (SP-XMS-10): XMS no las supera y las órdenes que no caben esperan y salen solas (procedimiento 4.7). Para encenderlo en un ambiente, seguir la [guía 1.6](#16-guía-de-encendido-fuera-de-development). Desde [D-036](../../DECISIONS.md#decisiones-locales) **consume una sola réplica por adaptador** (el líder del candado en SQL Server); una segunda réplica es respaldo en espera, no capacidad (procedimiento 4.8). El adaptador sigue «100 % contra simulador, cierre condicional»: este runbook no describe nada que se haya probado contra el sandbox real.

## 1. Encender el adaptador

El adaptador viene **apagado**. Lo enciende el entorno, no el archivo.

| Qué | Cómo | Dónde |
| :--- | :--- | :--- |
| Configuración común | `Unimar.Xms.Presentation/config/adapters/LGW-ORT-06.json` (o `.yaml`; un solo formato, D-012) | Versionado; **sin secretos** |
| Encender y apuntar al TMS | `Xms__Adapters__LGW-ORT-06__Enabled=true`, `Xms__Adapters__LGW-ORT-06__BaseUrl=<URL de la API con su prefijo>` (en el entorno de pruebas de LOGAWARE, `https://unimar.logaware.net/test-api`) y `Xms__Adapters__LGW-ORT-06__LoginUrl=<URL absoluta de LO-01>` (otro host: `…/lms-mobile/api/LoginWebAPI`). Las dos del mismo lado: ambas remotas o ambas en loopback | Entorno; **nunca** en el archivo (el archivo deja `LoginUrl` vacía a propósito) |
| Contacto de respaldo de ORT-06 (**opcional**) | `Xms__Adapters__LGW-ORT-06__DefaultContact__Mail`, `Xms__Adapters__LGW-ORT-06__DefaultContact__Name` y `Xms__Adapters__LGW-ORT-06__DefaultContact__Mobile`. En `contactoMail` viaja el correo registrado de **quien transfirió la orden en SIL**; `Mail` solo se usa si ese falta o no es válido. `Name` y `Mobile`, si se configuran, viajan siempre que la orden no traiga contacto. Sin ningún correo válido, XMS rechaza la orden sin llamar (`ort06.contact.mail.missing`, 4.1) | Entorno; el archivo lo deja vacío. Correo válido de hasta 60 caracteres, nombre hasta 20 y celular hasta 20 dígitos: si no, el host no arranca |
| Credenciales de LO-01 | `Credentials:UsernameRef`, `Credentials:PasswordRef` y `Credentials:CompanyCodeRef` del archivo apuntan a `env:XMS_LGW_USER`, `env:XMS_LGW_PASSWORD` y `env:XMS_LGW_COMPANY` (el código de compañía de LOGAWARE; `UNITST` en su entorno de pruebas), o a `file:/ruta` para un secreto montado | **Los valores solo en el almacén de secretos del entorno** (S-43) |
| Base y Kafka | `ConnectionStrings__Xms`, `Messaging__Kafka__BootstrapServers` | Entorno |
| Esquema | `Unimar.Xms.Migrator` antes de arrancar la API; la API no migra (D-015) | Despliegue |
| Equivalencias y lugares | Tablas `xms_homologation.Equivalences` y `xms_homologation.Locations`; sin filas, **toda orden se rechaza** por «sin equivalencia». Las equivalencias oficiales las carga `Unimar.Xms.Migrator seed` (1.6). `Locations` se alimenta de `mdm.party.state` (grupo `xms-mdm-locations`, DLQ `dlq.xms-mdm-locations`): depósitos, sus establecimientos y lugares de llenado; las instalaciones portuarias siguen por SQL. Los lugares de MDM se guardan además por su id en `xms_homologation.MdmLocations`, porque dos empresas pueden usar el mismo código; **al actualizar desde una versión sin esa tabla hay que rellenarla (4.9)** | Negocio y MDM |

El host **no arranca** si el adaptador está encendido y falta la base, **Kafka**, la URL o una referencia de credencial, o si alguna opción es inválida (sección 1.1). Solo **una réplica consume** por adaptador: el limitador (D-033), el circuit breaker (D-010) y el token de sesión (P-04, aún sin respuesta de LogAware) son por proceso, y desde D-036 lo impone un **candado de líder** en la base de XMS y no una costumbre. Se pueden desplegar dos réplicas como activa/espera (procedimiento 4.8); **no** como dos activas.

### 1.1 Errores de arranque y bandera de desarrollo (D-038)

El host falla **al arrancar**, con el mensaje que nombra la clave, en vez de quedar «sano» y fallar en la primera orden:

| Mensaje (empieza por) | Causa | Qué hacer |
| :--- | :--- | :--- |
| `Adaptadores encendidos (…) sin Messaging:Kafka:BootstrapServers` | Hay adaptadores encendidos y falta Kafka: no consumirían ninguna orden y el outbox quedaría `Pending` | Configurar `Messaging__Kafka__BootstrapServers` (y su seguridad). **No** poner la bandera en un entorno real |
| `Configuración inválida de LOGAWARE para LGW-ORT-06: …` | `BaseUrl` o `LoginUrl` falta o no es `https` (solo `http` en loopback: `localhost`, `127.0.0.1`, `::1`, `*.localhost`), lleva usuario, `?` o `#`, o una es de loopback y la otra no; `Credentials:CompanyCodeRef` no es una referencia; `Session:RejectedLoginCooldown` no es positivo; una ruta de `Endpoints:*` no es relativa (debe empezar por `/` y no contener `://`, `//` inicial ni `..`), `Session:ExpiryMargin` negativo, u opciones propias de ORT-06 fuera de rango (`WindowTolerance`, `Defaults:Priority`, `Defaults:CargoValue`, `ContainerSpecs:<ISO>`) o inválidas (`AdditionalData`, `CustomsOffices`, `CustomsRegimes`; ver 2.2) | Corregir la clave que nombra el mensaje |
| `Xms:Adapters:<CÓDIGO>:CallTimeout …` o `…:CircuitBreaker:<clave> …` | `CallTimeout` ≤ 0, `FailureRatio` fuera de (0, 1], `MinimumThroughput` < 2, `SamplingDuration` o `BreakDuration` < 500 ms | Corregir la clave |

**Bandera `Xms:AllowInertConsumer` (solo desarrollo y pruebas).** `Xms__AllowInertConsumer=true` deja arrancar un host con adaptadores encendidos y sin Kafka: arranca **inerte** (no consume ni publica) y deja una advertencia en el registro con los adaptadores («Xms:AllowInertConsumer=true y sin Messaging:Kafka:BootstrapServers…»). Sirve para levantar la API sola en una máquina de desarrollo; **nunca** va en UAT ni en producción. Si aparece esa advertencia en un entorno real, es un error de despliegue: quitar la bandera y configurar Kafka.

### 1.2 Sonda de disponibilidad `GET /health/ready` (D-038)

| Qué | Detalle |
| :--- | :--- |
| Qué comprueba | La base de XMS (`SELECT 1`, plazo de 3 s) y, **solo si Kafka está configurado**, la metadata del clúster (plazo de 3 s; el resultado vale 12 s, así que el orquestador puede sondear a menudo sin abrir una conexión por sondeo). Tope total: 5 s |
| Qué NO comprueba | **LOGAWARE** (para eso está el circuit breaker: una caída del tercero no debe sacar la réplica del servicio) ni el **estado del líder** (una réplica en espera sin candado sigue `ready`, para que el relevo funcione) |
| Respuesta | `200` con `{"status":"ok"}`; `503` con `{"status":"unavailable","failing":["sql"]}` (solo los nombres `sql` y `kafka`, sin detalle ni cadenas de conexión) |
| Vida | `GET /health` no cambia: solo dice que el proceso responde. Usarlo para `liveness` y `/health/ready` para `readiness`; si falla `ready`, la réplica sale del servicio pero **no** se reinicia |
| Sin base | Un host sin `ConnectionStrings:Xms` no tiene sondas y responde `ok` (solo expone vida) |

Con `503`: si `failing` trae `sql`, revisar la base y las credenciales; si trae `kafka`, el bróker o la red (la caché de 12 s retrasa hasta ese tiempo el regreso a `200`). La señal sigue siendo **propuesta** mientras el estándar no cierre CP-03.

### 1.3 Borde HTTP: hosts declarados y HTTPS (D-040)

Fuera de `Development` (UAT, rendimiento, producción y cualquier stage local con otro entorno) XMS exige, desde [ADR-0258](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0258-fuera-de-la-estacion-la-api-se-sirve-solo-por-https-con-sus-hosts-declarados.es.md):

| Qué | Detalle |
| :--- | :--- |
| `AllowedHosts` | Lista explícita por entorno, separada por `;`: el nombre público (o el del balanceador) **y** el nombre interno de las sondas. Con `*`, vacío o sin declarar, el host **no arranca** y el error dice qué inyectar. Se inyecta como `AllowedHosts=xms.example.com;xms-api.xms.svc`. La base `appsettings.json` lo deja vacío a propósito |
| Sondas | `/health` y `/health/ready` pasan por el mismo filtro, **sin rutas eximidas**. Con kubelet, `httpGet` con la cabecera `Host` igual a `<servicio>.<espacio>.svc` y ese nombre en `AllowedHosts`. Con IIS u otro balanceador, la sonda usa el nombre público. Una sonda cuyo `Host` no está declarado recibe **400** y la réplica nunca pasa a lista |
| HTTPS | El TLS lo termina el borde del entorno (Ingress o binding HTTPS de IIS). El proceso redirige HTTP a HTTPS con **308** solo si conoce su puerto HTTPS (`HTTPS_PORT`, `ANCM_HTTPS_PORT` o un enlace HTTPS propio). **No** declarar `HTTPS_PORT` detrás de un proxy que termina el TLS: sin cabeceras reenviadas (XMS no las procesa) redirigiría en bucle; ahí redirige el propio Ingress |
| HSTS | Solo por HTTPS. `Hsts:MaxAgeSeconds` por omisión **300** (rampa del primer despliegue con TLS); súbelo hasta 31536000 (un año) cuando el entorno lleve una semana sin incidentes de certificado; fuera de ese rango el host no arranca. `includeSubDomains`, sin `preload` |
| `Development` | Sin filtro de hosts (`*` en `appsettings.Development.json`), sin redirección y sin HSTS |

Errores de arranque: `OptionsValidationException: AllowedHosts vale «…»` → inyectar la lista; `Hsts:MaxAgeSeconds debe estar entre 300 y 31536000` → corregir el valor. Todo fallo de arranque sale **enmascarado** (cadenas de conexión, contraseñas, tokens y credenciales en URL como `[REDACTED]`) como `StartupFailureException`, que lleva el tipo original en el texto; el detalle completo no se registra a propósito.

### 1.4 `transactionId` por HTTP y por Kafka (D-040)

Por HTTP, XMS **acuña** su `transactionId` y no adopta el de `baggage` ni el de `X-Transaction-Id` ([ADR-0284](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0284-el-transaction-id-lo-acuna-el-primer-servidor-de-la-suite-y-no-se-adopta-nada-que-llegue-de-fuera.es.md)): lo devuelve en `X-Transaction-Id` y lo lleva en cada línea de log. Si la petición traía un localizador válido, queda como `parentTransactionId` en el log (y `unimar.transaction.parent.id` en la traza). Hoy el host solo expone las sondas, que no son transacciones. Por Kafka no cambia: el `transactionId` del mensaje de SIL se adopta.

### 1.5 Ambientes: `Development`, `Uat` y `Production` (D-051)

XMS tiene tres ambientes, que elige `ASPNETCORE_ENVIRONMENT`. Sin la variable, ASP.NET Core usa `Production`: un despliegue olvidado de ponerla no arranca en `Development` por accidente.

| Ambiente | Archivo que se suma a `appsettings.json` | Qué se exige al arrancar |
| :--- | :--- | :--- |
| `Development` | `appsettings.Development.json`: `AllowedHosts` abierto, `Xms:Adapters:LGW-ORT-06:BaseUrl` = `http://127.0.0.1:18080/test-api` y `LoginUrl` = `http://127.0.0.1:18080/lms-mobile/api/LoginWebAPI` (el simulador local, con las rutas de LOGAWARE); el adaptador sigue **apagado** | Nada. Los secretos locales viven en `scripts/dev-infra/.env` (ignorado por git) |
| `Uat` | `appsettings.Uat.json`: niveles de log y `AllowedHosts` vacío | La guarda de abajo y los hosts declarados (1.3) |
| `Production` | `appsettings.Production.json`: lo mismo que `Uat` | La guarda de abajo y los hosts declarados (1.3) |

**Qué va en los archivos y qué no.** Los tres archivos de ambiente son versionados y **no llevan secretos**: solo niveles de log, `AllowedHosts` y la URL del simulador en `Development`. Los plazos de Kafka (`HandlerTimeout`, `MaxPollInterval`, sección 2.1) viajan en `appsettings.json` y los heredan los tres. Los **topics no cambian de nombre por ambiente**: son los de `scripts/dev-infra/topics.txt` (`sil.solicitud.evento`, `xms.entrega-orden-transporte.evento`, `dlq.xms-<código>`); el ambiente lo da el clúster al que apunta `Messaging__Kafka__BootstrapServers`. Un test (`AmbientesTest`) recorre los JSON versionados y falla ante una contraseña, clave, token, cadena de conexión con `Password=` o llave privada.

**Qué inyecta el entorno en `Uat` y `Production` (nunca el repositorio, S-43):**

| Qué | Variable | Obligatoria |
| :--- | :--- | :--- |
| Hosts que atiende la API | `AllowedHosts` (nombres públicos y de sonda separados por `;`) | Siempre (1.3) |
| Base de XMS | `ConnectionStrings__Xms` | Siempre |
| Servidores Kafka | `Messaging__Kafka__BootstrapServers` | Siempre |
| Credencial de Kafka (mTLS; `SecurityProtocol` por omisión `Ssl`) | `Messaging__Kafka__SslCaLocation`, `Messaging__Kafka__SslCertificateLocation`, `Messaging__Kafka__SslKeyLocation` (y `SslKeyPassword` si la clave está cifrada): rutas montadas o referencias del almacén | Siempre. `Messaging__Kafka__SecurityProtocol=Plaintext` está **prohibido** en `Uat` y `Production`: el host no arranca |
| Encender LGW-ORT-06 | `Xms__Adapters__LGW-ORT-06__Enabled=true`, `Xms__Adapters__LGW-ORT-06__BaseUrl=<URL de la API de LogAware del ambiente>` y `Xms__Adapters__LGW-ORT-06__LoginUrl=<URL de LO-01 del ambiente>` | Para consumir órdenes |
| Credenciales de LO-01 | `XMS_LGW_USER`, `XMS_LGW_PASSWORD` y `XMS_LGW_COMPANY` (las referencias `env:` ya vienen en `LGW-ORT-06.json`; `file:/ruta` para un secreto montado) | Con el adaptador encendido |

**Guarda de arranque (fail fast).** En `Uat` y `Production`, antes de construir nada, el host comprueba lo de la tabla, prohíbe Kafka sin cifrar y **no arranca** si falta algo. Con el adaptador encendido, además exige `BaseUrl` y `LoginUrl` y rechaza cualquiera de las dos que apunte a la propia máquina o a un simulador (`localhost`, `127.0.0.1`, `::1`, `*.localhost`, `host.docker.internal`, `0.0.0.0`, o un host con `simulador`, `simulator`, `mock` o `fake`). El mensaje empieza por `Configuración incompleta o insegura con ASPNETCORE_ENVIRONMENT=<ambiente>:`, enumera las claves o referencias afectadas y **nunca imprime un valor**. En `Development` la guarda no exige nada.

| Mensaje (extracto) | Causa | Qué hacer |
| :--- | :--- | :--- |
| `Falta ConnectionStrings:Xms` | La variable no llegó | Inyectar `ConnectionStrings__Xms` desde el almacén del entorno |
| `Falta Messaging:Kafka:BootstrapServers` o `…SslCaLocation` / `…SslCertificateLocation` / `…SslKeyLocation` | Kafka sin servidores o sin credencial de cliente | Inyectar las variables de la tabla |
| `Messaging:Kafka:SecurityProtocol no puede ser Plaintext fuera de Development` | Se copió la configuración local (`AllowPlaintext`) | Quitar `SecurityProtocol=Plaintext` y `AllowPlaintext`; usar `Ssl` con la credencial |
| `Falta …:LoginUrl`, o `…:BaseUrl` / `…:LoginUrl apunta a la propia máquina o a un simulador` | Se copió la configuración de `Development` o del E2E, o falta la URL de LO-01 | Poner las URL de LogAware del ambiente |
| `…Credentials:PasswordRef: la referencia «env:…» no resuelve a ningún valor` (o `UsernameRef`, `CompanyCodeRef`) | Falta la variable o el archivo del secreto | Inyectar `XMS_LGW_USER`, `XMS_LGW_PASSWORD` y `XMS_LGW_COMPANY` (o el archivo `file:`) |
| `AllowedHosts vale «» con ASPNETCORE_ENVIRONMENT=Uat` | Sin hosts declarados (ADR-0258 D3) | Ver 1.3 |

### 1.6 Guía de encendido fuera de `Development`

**Antes de arrancar**, contra la base del ambiente y con `ConnectionStrings__Xms` en el entorno:

1. `Unimar.Xms.Migrator migrate`.
2. `Unimar.Xms.Migrator seed`: carga la homologación oficial (unidad, tipo de servicio y centro de costo `OPE` para las sedes `CALLAO`, `PAITA` y `PIURA`). Se puede repetir. El archivo `Unimar.Xms.Migrator/Seed/lgw-ort06-homologacion-oficial.sql` manda: un valor se corrige ahí, no a mano en la base. **No** cargar en estos ambientes las semillas de `scripts/dev-infra/semillas`, que son ficticias.
3. Leer su aviso de **terminales portuarios sin dirección**. MDM no publica esos datos (G-052): hasta completar la sección de terminales de ese archivo, toda orden que embarque por ahí se rechaza con `ort06.location.missing` en `ubicaciones.terminal`.

**Variables, con el adaptador encendido.** Comprobado el 2026-12-28 arrancando el host sin cada una. `Uat` y `Production` llevan la guarda de 1.5; con cualquier otro nombre (`QA`) no actúa, así que lo que falta se descubre más tarde.

| Variable | Si falta en `Uat` o `Production` | Si falta en `QA` |
| :--- | :--- | :--- |
| `ASPNETCORE_ENVIRONMENT` | Vale `Production` | Vale `Production` |
| `AllowedHosts` | No arranca: `AllowedHosts vale «*» con ASPNETCORE_ENVIRONMENT=…` | Igual |
| `ConnectionStrings__Xms` | No arranca: `Falta ConnectionStrings:Xms` | No arranca: `Falta ConnectionStrings:Xms: los adaptadores encendidos (LGW-ORT-06) necesitan la base de XMS` |
| `Messaging__Kafka__BootstrapServers` | No arranca: `Falta Messaging:Kafka:BootstrapServers` | No arranca: `Adaptadores encendidos (LGW-ORT-06) sin Messaging:Kafka:BootstrapServers` |
| `Messaging__Kafka__SslCaLocation`, `…SslCertificateLocation` y `…SslKeyLocation` | No arranca: `Falta Messaging:Kafka:SslCaLocation (credencial de Kafka…)` | No arranca: `Messaging:Kafka:SecurityProtocol=Ssl exige SslCaLocation, …`. En `QA` se admite `SecurityProtocol=Plaintext` con `AllowPlaintext=true`; en los otros dos, no |
| `Xms__Adapters__LGW-ORT-06__Enabled=true` | **Arranca** con el adaptador apagado: no consume | Igual |
| `Xms__Adapters__LGW-ORT-06__BaseUrl` | No arranca: `Falta Xms:Adapters:LGW-ORT-06:BaseUrl con el adaptador encendido` | No arranca: `Configuración inválida de LOGAWARE para LGW-ORT-06: BaseUrl debe ser una URL http o https absoluta` |
| `Xms__Adapters__LGW-ORT-06__LoginUrl` | No arranca: `Falta Xms:Adapters:LGW-ORT-06:LoginUrl con el adaptador encendido` | No arranca: `…LoginUrl debe ser una URL http o https absoluta` |
| `XMS_LGW_USER`, `XMS_LGW_PASSWORD` y `XMS_LGW_COMPANY` (las leen `Credentials:UsernameRef`, `PasswordRef` y `CompanyCodeRef`) | No arranca: `…Credentials:UsernameRef: la referencia «env:XMS_LGW_USER» no resuelve a ningún valor` (o `PasswordRef`, `CompanyCodeRef`) | **Arranca**: el fallo sale con la primera orden, al iniciar sesión |
| `Xms__Adapters__LGW-ORT-06__DefaultContact__Mail` (opcional) | **Arranca**: solo se rechazan las órdenes de usuarios sin correo válido en SIL. Exige una versión de SIL que envíe `dispatch.senderEmail`; con una anterior se rechazan todas | Igual |
| `Authentication__Jwks__Url` (JWKS de UMS) | **Arranca** con la dirección de relleno `https://ums.invalid/…`: XMS no puede validar el token de SIL y las anulaciones no pasan | Igual |

Las dos obligatorias que **no** avisan al arrancar (`Enabled` y `Authentication__Jwks__Url`) se revisan a mano, y en `QA` también las credenciales. La guarda además rechaza en `Uat` y `Production` una `BaseUrl` o `LoginUrl` local o de simulador; en `QA` se acepta sin aviso.

**Lo que sigue abierto (propuesta, sin ADR aceptado):** el almacén de secretos de UAT y PRODUCCIÓN (G-019), el despliegue de ambos ambientes y sus hosts públicos (G-020) y las URLs y credenciales de LOGAWARE y los clústeres Kafka de esos ambientes (G-021). Hasta entonces, `Uat` y `Production` solo se prueban con el host de pruebas, no están desplegados.

### 1.7 Activar en UMS el permiso de la anulación

SIL anula con un token de cliente de UMS que lleva `tms_order.cancel` (D-060). XMS declara ese permiso en [`xms-suite.json`](../../src/apps/xms-api/ums/xms-suite.json), sin roles: lo usa un sistema, no una persona. **El orden importa:** UMS no arranca si una entrada nombra un permiso que no está en su catálogo ([ADR-0308](https://github.com/unimar-peru/unimar-arch/blob/main/reference/architecture/adrs/core/0308-un-sistema-de-la-suite-que-llama-a-otro-por-su-cuenta-se-autentica-con-un-token-de-cliente-de-ums.es.md) D3.4), y el cargador necesita UMS en marcha.

1. Desplegar la versión de UMS que emite el token, **sin** la entrada de `sil-api` hacia XMS.
2. Cargar el catálogo desde el repositorio `unimar-ums`, con la identidad de servicio que custodia el equipo de UMS: `node src/provisioning/cargar-en-ums.mjs --spec <ruta de este repositorio>/src/apps/xms-api/ums/xms-suite.json`. Debe terminar con `fallos: 0`; se puede repetir. En local, con `--dev-human-session`.
3. Añadir en UMS la entrada `sil-api` → audiencia `xms-api`, sistema `XMS`, permiso `tms_order.cancel`, y encender `Authentication__ClientCredentials__Enabled=true`.

Con LOGAWARE real, anular cancela órdenes de verdad: el paso 3 se da con autorización.

## 2. Parámetros (todos por configuración, propuesta)

| Parámetro | Por omisión | Qué gobierna |
| :--- | :--- | :--- |
| `Session:RenewAfter` | 15 min | Renovación del token **solo si no se puede leer su vencimiento**: el token de LO-01 es un JWT de 30 minutos y la sesión se renueva por su `exp` |
| `Session:ExpiryMargin` | 1 min | Margen antes del `exp` del token |
| `Session:RejectedLoginCooldown` | 15 min (propuesta) | Tras un rechazo de credenciales de LO-01 (400, 401, 403 o `Successful` falso) no se intenta otro inicio de sesión durante este plazo: la cuenta de LOGAWARE **se bloquea por intentos fallidos**. Debe ser positivo; se valida al arrancar |
| `CustomerCacheTtl` | 1 día | Caché de los RUC ya comprobados en CLI-01 |
| `CarrierCacheTtl` | 1 día | Caché de los documentos de transportista ya comprobados en PRO-01 (D-061) |
| `CallTimeout` | 30 s | Plazo de cada llamada HTTP y del circuit breaker. Mayor que cero; se valida al arrancar |
| `CircuitBreaker:*` | 50 %, muestra mínima 5, ventana 30 s, pausa 30 s | Se validan al arrancar: proporción en (0, 1], muestra mínima ≥ 2, ventana y pausa ≥ 500 ms. Apertura del circuito (la muestra son llamadas HTTP reales a LOGAWARE: sesión, CLI-01 y PRO-01 sin caché y ORT-06; un acierto de caché no cuenta, D-026) |
| `RateLimit:PermitsPerSecond` | 5 | Llamadas por segundo en régimen sostenido a LOGAWARE (LO-01, CLI-01 y PRO-01 sin caché y ORT-06 comparten un solo cubo por adaptador). Solo evita llamadas demasiado seguidas (propuesta); el límite de LOGAWARE lo cumple `Quota` |
| `Quota:Limit` y `Quota:Window` | 60 y 1 h | Llamadas a LOGAWARE en **cualquier** ventana de esa duración, reintentos incluidos (área usuaria, 2026-12-28). No consta si es por API o en total: se cuentan todas juntas. `Limit` no puede ser menor que 5, lo que puede necesitar una orden; se valida al arrancar. Entorno: `Xms__Adapters__LGW-ORT-06__Quota__Limit=60` |
| `Quota:PauseWithoutRetryAfter` | 10 min (propuesta) | Cuánto deja de llamar XMS tras un 429 sin `Retry-After`. Con `Retry-After` se respeta lo que diga, hasta la ventana |
| `RateLimit:Burst` | 5 | Llamadas seguidas que salen sin esperar con el cubo lleno (propuesta). Tras un 429 se reanuda sin ráfaga |
| `RateLimit:MaxWait` | 30 s | Tope de espera de una llamada por su turno; pasado el tope falla como indisponibilidad transitoria (reintento en sitio, sin contar para el circuito). Mantenerlo corto: la espera retrasa a las demás órdenes de la partición |
| `RateLimit:DefaultPause` y `RateLimit:MaxPause` | 30 s y 5 min | Pausa de todos los llamadores tras un 429 sin `Retry-After`, y tope de cualquier pausa (una cabecera desmedida no frena sin fin). Se validan al arrancar |
| `OrderTimeout` | 90 s (propuesta, por medir) | Tope de tiempo total de una orden en el adaptador (D-035); ver 2.1. Se valida mayor que cero al arrancar |
| `OrphanWatch:*` | Activo, `MaxAge` 15 min, `Period` 1 min, `MaxPerSweep` 50 | Vigilante de órdenes «en curso» sin resultado (D-028): antigüedad desde la cual una orden `Received` se considera huérfana (debe superar el reintento en sitio, `CallTimeout` y el total por orden), cada cuánto corre, y tope de órdenes que avisa en el registro por pasada (el indicador cuenta todas). Se valida al arrancar |
| `Leader:AcquireInterval` | 10 s (propuesta, por medir) | Cada cuánto reintenta tomar el candado de líder una réplica que espera (D-036). Mínimo 1 s |
| `Leader:HeartbeatInterval` y `Leader:HeartbeatTimeout` | 2 s y 2 s (propuesta, por medir) | Cada cuánto el líder comprueba que sigue teniendo el candado y en cuánto da la comprobación por fallida (entonces para el consumo). Mínimo 1 s cada uno. El relevo espera su suma (4 s) antes de consumir; no es configurable |
| `WindowTolerance` | 60 min | Ventana cuando SIL solo trae la hora de la cita. Entre cero (excluido) y un día; se valida al arrancar |
| `ConsolidatedShipmentTypes` | `LCL`, `LCL-LCL`, `CONS-TERRESTRE`, `CONS-AEREO` | Códigos de tipo de embarque de SIL que viajan con `ftlltl` = `L` (F-008). Los demás van con `Defaults:Modality`. Si MDM añade un tipo consolidado, hay que sumarlo aquí: un código que no está en la lista no avisa |
| `Defaults:*` | `F`, `MEDIA`, 1 PEN, entrega en un viaje = `false` | Obligatorios de ORT-06 que SIL no tiene (R-16); `Modality`, `Priority` y `DeliveryInOneTrip` siguen el seguimiento v0.2 (F-008, F-015, F-023). `Priority` ∈ `ALTA`, `MEDIA`, `BAJA` y `CargoValue` entre 1 y 999999999.99; se validan al arrancar |
| `DefaultContact:*` (`Name`, `Mail`, `Mobile`) | Vacío | Respaldo opcional del contacto de la cabecera: `Name` y `Mobile` viajan si la orden no trae contacto; `Mail`, solo si tampoco es válido el correo de quien transfirió la orden en SIL. `Mail` con formato de correo y hasta 60 caracteres, `Name` hasta 20 y `Mobile` hasta 20 dígitos (límites del Swagger); se valida al arrancar |
| `RequireContactMail` | `true` | Rechaza sin llamar el alta o la anulación que no tiene ningún correo de contacto válido, porque LOGAWARE la rechaza aunque el Swagger declare `contactoMail` opcional. Si LOGAWARE lo hace opcional de verdad: `Xms__Adapters__LGW-ORT-06__RequireContactMail=false` y reiniciar; esas órdenes viajan sin el campo |
| `AdditionalData` | `dato01` a `dato17` | Qué «Datos adicionales» se envían; el que la orden no trae viaja vacío. Solo admite `dato01` a `dato19`; se valida al arrancar. Ver 2.2 |
| `CustomsOffices:{PUERTO}` | `PECLL` = `118`, `PEPAI` = `046` | Código de aduana (`dato01`) por puerto de embarque: texto de exactamente tres dígitos, con sus ceros. No puede quedar vacío si se envía `dato01`; se valida al arrancar |
| `CustomsRegimes:{OPERACIÓN}` | `EXPO` = `40` | Código de régimen aduanero (`dato02`) por tipo de operación, solo dígitos. No puede quedar vacío si se envía `dato02`; se valida al arrancar |
| `Budget:*` | Vacío (no se envía `presupuesto`) | Elemento de la lista `presupuesto` del Swagger: el seguimiento de UNILOG no indica ningún valor a enviar (G-025). Lo que se configure viaja tal cual, con los indicadores como texto; si se configura algo, `CurrencyCode` (3 letras) es obligatoria, y `Notes` hasta 500; se validan al arrancar |
| `ContainerSpecs:{ISO}:*` (`NominalVolumeM3`, `EstimatedWeightKg`, `EmptyWeightKg`) | Diez tipos, con sus tres valores en el [contrato](../02-diseno/contrato-lgw-ort06-xms-001.es.md#2-salida-de-la-orden-a-ort-06) | R-05 (D-070), por contenedor. `EstimatedWeightKg` es el peso del **lleno** (carga máxima, sin sumar la tara) y solo se usa si la orden no declara el peso; `EmptyWeightKg` es el del **vacío** (la tara) y, si falta, el vacío viaja con el peso del lleno. Un tipo sin ficha se rechaza (`ort06.cargo.weight.missing`, `ort06.cargo.volume.missing`) si la orden no declara peso y volumen: se agrega aquí. Volumen en (0, 999999.99] y pesos, si se informan, en (0, 9999999999.99], validados al arrancar; cada valor por la cantidad también debe caber (D-038) |
| `Endpoints:*` | Las del Swagger: `Customer` = `/api/Client/Client-01` (CLI-01, `GET`), `Carrier` = `/api/Supplier/Supplier-01` (PRO-01, `GET`) y `TransportOrder` = `/api/TransportOrder/TransportOrder-06` | Relativas a `BaseUrl` y sin perder su prefijo: empiezan por `/` y no llevan `://` ni `..` (D-038). El token viaja siempre en `Authorization: Bearer` |
| `BaseUrl` | Sin valor (lo pone el entorno) | URL de la API **con su prefijo** (`…/test-api`). `https` obligatorio; `http` solo en loopback (D-038). El manejador HTTP no sigue redirecciones: un 307 o 308 del tercero no reenvía el token ni las credenciales |
| `LoginUrl` | Sin valor (lo pone el entorno) | URL absoluta de LO-01 (`PUT`), en otro host que la API. Mismas reglas que `BaseUrl` y del mismo lado (ambas remotas o ambas en loopback) |

El reintento en sitio (3 más tope de tiempo) y la espera creciente son del bloque de mensajería (`Messaging:Kafka:*`, D-008).

### 2.1 Plazo del manejador y tope de la orden (D-034, D-035)

| Qué | Valor | Para qué |
| :--- | :--- | :--- |
| `Xms:Adapters:LGW-ORT-06:OrderTimeout` | **90 s** (propuesta, por medir), en `config/adapters/LGW-ORT-06.json`. Entorno: `Xms__Adapters__LGW-ORT-06__OrderTimeout=00:01:30` | Tope de tiempo TOTAL de una orden en el adaptador: una orden hace hasta 5 llamadas (LO-01, CLI-01, PRO-01, ORT-06 y, ante un 401, la renovación del token y el reenvío) y el peor caso sería el producto de los máximos. Vencido, la orden falla como indisponibilidad reintentable |
| `Messaging:Kafka:HandlerTimeout` | **120 s**, fijado en `appsettings.json` del host (el valor por omisión del paquete es 30 s, medido en `Unimar.Shells.Net.Messaging.Kafka` 0.1.0). Entorno: `Messaging__Kafka__HandlerTimeout=00:02:00` | Plazo de cada intento del manejador de una orden |
| `Messaging:Kafka:MaxPollInterval` | **10 min**, fijado en `appsettings.json` (por omisión, 5 min). Entorno: `Messaging__Kafka__MaxPollInterval=00:10:00` | Lo exige el bloque: (3 reintentos + 1) × `HandlerTimeout` + backoff (~8,4 s) = ~488 s debe ser menor que este valor |

**Relación obligatoria (la valida XMS al arrancar):** `HandlerTimeout` > mínimo entre `OrderTimeout` y (`RateLimit:MaxWait` + `CallTimeout`) × llamadas por orden (4), más un margen de 10 s (constante del host). Con los valores propuestos, min(90, (30 + 30) × 4 = 240) + 10 = 100 s < 120 s. Si no se cumple, el manejador vencería antes de que el tope de la orden la falle como indisponibilidad clasificada y el reintento en sitio dejaría de ser limpio, así que **el host no arranca**. **Cota superior (la valida el bloque, no XMS):** (3 reintentos + 1) × `HandlerTimeout` + backoff (~8,4 s) debe ser menor que `Messaging:Kafka:MaxPollInterval`; con 120 s hacen falta más de 5 min, por eso `MaxPollInterval` viaja en 10 min.

**Si el arranque falla con «Configuración incoherente de plazos»:** el mensaje trae `HandlerTimeout`, `OrderTimeout`, `RateLimit:MaxWait`, `CallTimeout`, las llamadas por orden, el mínimo que exige la fórmula y las claves a cambiar. Elegir UNA salida: bajar `OrderTimeout` (preferible: es el tope de la orden), `RateLimit:MaxWait` o `CallTimeout`, o subir `Messaging__Kafka__HandlerTimeout` por encima del mínimo sin pasar de la cota superior. Si el bloque rechaza el arranque por «(InPlaceRetries + 1) × HandlerTimeout … no es menor que MaxPollInterval», el plazo es demasiado alto para el `MaxPollInterval` configurado: bajar el plazo (y `OrderTimeout` con él) o subir `MaxPollInterval` (retrasa la detección de un hilo de consumo que dejó de sondear; un proceso caído lo detecta `session.timeout.ms`, que no cambia). Revisar también `OrphanWatch:MaxAge` (15 min), que debe superar el total por orden (4 intentos de 120 s + backoff ≈ 8,1 min). Solo se valida con Kafka configurado y el adaptador encendido.

**Qué pasa cuando vence `OrderTimeout`:** la llamada en vuelo se corta, la orden falla como indisponibilidad de LOGAWARE (infraestructura: no consume reintentos, pausa el consumo y, agotado `InfrastructureProbeLimit`, va a la DLQ) y la correlación queda «en curso», igual que con cualquier otra indisponibilidad: la reentrega la retoma y repite la llamada, idempotente por `erpCodigo`; si no llega, el vigilante (4.5) la detecta. Si LOGAWARE responde de forma sostenida cerca del tope, subirlo es una decisión que se mide: cada segundo de `OrderTimeout` obliga a subir `HandlerTimeout` y, pasado ~72 s de plazo, `MaxPollInterval`.

### 2.2 Aduana, régimen y otros datos adicionales

SIL no envía la aduana ni el régimen: XMS los toma de su configuración (`config/adapters/LGW-ORT-06.json`), que el entorno puede ampliar. Todo cambio exige **reiniciar el host**, y un valor inválido no lo deja arrancar (1.1).

| Qué | Cómo |
| :--- | :--- |
| Añadir un puerto de embarque | Pedir el código de aduana al área usuaria, nunca deducirlo, y poner `Xms__Adapters__LGW-ORT-06__CustomsOffices__<PUERTO>=<tres dígitos>`, con el UN/LOCODE del puerto. Un lugar propio del puerto (`PECLL-DT01`) ya usa el código de su puerto; solo necesita entrada si su aduana es otra |
| Añadir un tipo de operación | `Xms__Adapters__LGW-ORT-06__CustomsRegimes__<OPERACIÓN>=<código>`. No basta para enviarla: la operación necesita además su plantilla de tramos (`ort06.operation.unsupported`) |
| Activar otro dato | Confirmar antes que está registrado en el TMS de LOGAWARE y que SIL lo envía ([contrato](../02-diseno/contrato-lgw-ort06-xms-001.es.md), secciones 2 y 6). Después, añadirlo en la siguiente posición libre de la lista: `Xms__Adapters__LGW-ORT-06__AdditionalData__17=dato18` (de 0 a 16 van `dato01` a `dato17`) |
| Dejar de enviar un dato | Quitarlo de `AdditionalData` en el archivo: por entorno la lista se amplía o se cambia por posición, pero no se acorta |

Lo que deba valer en todos los ambientes va en el archivo versionado, no en el entorno de cada uno.

## 3. Qué vigilar

| Señal | Dónde | Qué significa | Alerta (`alertas-xms.yml`) |
| :--- | :--- | :--- | :--- |
| `xms_kafka_dead_lettered_total` | Métrica | Una orden fue a `dlq.xms-lgw-ort-06` | `XmsDlqConMensajes` (crítica) |
| `unimar_resilience_circuit_opened_total` (etiqueta `resilience_key` = código del adaptador; antes `xms_circuit_opened_total`, D-045) | Métrica | LOGAWARE falla de forma sostenida | `XmsCircuitBreakerAbierto` |
| `xms_orders_accepted_without_number_total` | Métrica | LOGAWARE aceptó una orden sin devolver `ortNumero` y XMS no conoce ningún n.° de ORT de ella (B-15). **No es lo esperado**: LOGAWARE lo devuelve al aceptar un alta. Se cuenta al cerrar la orden (4.6) | `XmsLogawareAceptoSinNumeroDeOrt` (**informativa**, solo adaptadores de LOGAWARE) |
| `unimar_sessions_logins_total{session_name, session_reason}` (antes `xms_session_logins_total`, D-047) | Métrica | Inicios de sesión correctos de la shell `Sessions`, por sesión (`session_name` = código del adaptador, p. ej. `LGW-ORT-06`) y motivo (`initial`, `proactive`, `reactive`). Se agrupa por adaptador con `session_name` | `XmsLogawareSesionesEnTormenta` (más de 5 en 5 min) |
| `unimar_sessions_login_failures_total{session_name, session_reason}` (nueva, D-047) | Métrica | Inicios de sesión fallidos (LO-01 rechaza, no responde, no trae token o está en enfriamiento). Antes no se contaba | — |
| Registro de error «LOGAWARE rechazó las credenciales de LGW-ORT-06 en LO-01 … no se intenta otro inicio de sesión hasta …» | Log | Rechazo de credenciales: empieza el enfriamiento (`Session:RejectedLoginCooldown`). Una línea por rechazo, sin usuario ni compañía | — (ver 4.4) |
| `xms_provider_calls_total{xms_call_outcome}` | Métrica | Llamadas por código de llamada interna (`LGW-LO-01`, `LGW-CLI-01`, `LGW-PRO-01`, `LGW-ORT-06`) y desenlace | `XmsLogawareLlamadasFallidas` |
| `xms_orders_quota_waiting{unimar_adapter_code}` y registro «Espera cupo de llamadas a LGW-ORT-06» | Métrica y log | 1 mientras hay una orden detenida porque no cabe en las 60 llamadas por hora; el registro dice cuántas van y en cuántos minutos sale | `XmsLogawareSinCupoDeLlamadas` (más del 90 % de dos horas) |
| `xms_orders_quota_wait_seconds` | Métrica (histograma) | Cuánto esperó cada orden que tuvo que esperar cupo | — |
| `unimar_resilience_ratelimit_exhausted_total` (antes `xms_provider_ratelimit_exhausted_total`, D-045) | Métrica | Llamadas cuya espera por el límite agotó `RateLimit:MaxWait` (D-033): la demanda supera el límite de forma sostenida. **No** alimenta el circuit breaker | `XmsLogawareEsperasDeLimitadorAgotadas` (> 0 durante 10 min) |
| `unimar_resilience_ratelimit_waited_total`, `unimar_resilience_ratelimit_wait_seconds` y `unimar_resilience_ratelimit_paused_total` (antes `xms_provider_ratelimit_*`, D-045) | Métrica | Llamadas que esperaron su turno, cuánto esperaron y pausas por un 429 de LOGAWARE (D-033). Esperas sin agotarse son normales en una carga masiva; una pausa por 429 dice que el límite configurado supera al real | — |
| `leadership_held{leadership_resource}` (recurso `xms:leader:<código>`) | Métrica (indicador de la shell `Leadership`) | 1 en la réplica que es líder del adaptador y consume; 0 en las que esperan (D-036, D-048). Con dos réplicas, **«una en 1 y otra en 0» es lo sano**; «todas en 0» es un adaptador que no consume | `XmsAdaptadorSinLider` (todas en 0 durante 5 min; crítica) |
| `leadership_acquire_attempts_total{leadership_resource, leadership_outcome}` (antes `xms_leader_acquire_attempts_total`, D-046) | Métrica | Intentos de tomar el candado del recurso `xms:leader:<código>`: `acquired`, `busy` (lo tiene otro proceso) o `error` (SQL Server no responde). Una réplica en espera suma `busy` cada `Leader:AcquireInterval`; un líder estable no suma nada | — |
| `xms_outbox_failed_messages`, `xms_outbox_oldest_pending_age` | Métrica | El resultado no llega a SIL | `XmsOutboxConMensajesFallidos`, `XmsOutboxPendienteAntiguo` |
| `xms_orders_stale{unimar_adapter_code}` | Métrica (indicador) | Órdenes `Received` con más de `OrphanWatch:MaxAge` sin resultado: agotaron reintentos o cayó el proceso (D-028). El vigilante no las reprocesa | `XmsOrdenEnCursoHuerfana` (> 0 durante 5 min), `XmsOrdenesHuerfanasEnAumento` (≥ 10) |
| `xms_order_phase_duration{xms_phase}` y `xms_db_transactions_open` | Métrica | Duración de la fase 1 (`reserve`) y la fase 3 (`close`) y transacciones cortas abiertas ahora (D-029). Durante la llamada a LOGAWARE no hay ninguna; si `xms_db_transactions_open` crece con la latencia del tercero, algo retiene conexión | — |
| Registro «está en curso sin resultado» | Log | Advertencia, una vez por orden y versión, con `orderId`, `transactionId` y desde cuándo | — |
| Línea de error del borde | Log | Una sola por fallo, con `stage` (`validate`, `homologate`, `precheck`, `translate`, `call`) y `probableCause` | — |

Todo se filtra por `unimar.adapter.code` (`LGW-ORT-06`), por familia (`LGW-ORT`) o por sistema (`LGW`). Las llamadas internas llevan su propio código en la traza (`LGW-LO-01`, `LGW-CLI-01`, `LGW-PRO-01`) y `xms.call.parent` con el adaptador que las origina. Para reconstruir la vida de una orden se parte del `transactionId`, del `erpCodigo` o del n.° de ORT y se sigue la tabla `xms_correlation.OrderCorrelations` y los registros con ese localizador.

## 4. Procedimientos (propuesta)

### 4.1 Una orden llegó rechazada

El rechazo **es un resultado**, no un fallo: SIL lo recibe en `xms.tms-order.event` como acuse `xms.tms-order.rejected` de ADR-0304, con el código del primer error (`reasonCode`) y **todos** los motivos en `reason` («código: mensaje (campo)», separados por «; »; [D-057](../../DECISIONS.md#decisiones-locales)). Una entrega que agota sus reintentos o es permanente deja antes de la DLQ el acuse `xms.tms-order.failed` (`xms.delivery.exhausted` o `xms.delivery.permanent`). El código dice a quién acudir (`ort06.*` es de XMS, `lgw.*` de LOGAWARE): `xms-validation` y `xms-homologation` son datos que faltan o vienen mal (se corrigen en SIL, MDM o las equivalencias de XMS, y el rechazo no llegó a LOGAWARE); `provider` es una decisión de LOGAWARE. Por código:

| Código | Qué hacer |
| :--- | :--- |
| `ort06.homologation.missing` | Mirar el campo del motivo. **Equivalencia:** cargarla en `xms_homologation.Equivalences`. **`cliente`:** SIL no envió su RUC (PE-RUC) y no tiene fila vigente; completar el RUC en SIL o cargar su fila en `[xms_lgw_ort06].[Sil_Logaware_Clientes]`. **`transportista`:** cargar su fila en `[xms_lgw_ort06].[Sil_Logaware_Transportistas]`. Después, SIL reenvía la orden con una versión nueva |
| `ort06.location.missing` | MDM debe proyectar el lugar (vigente); no se corrige en XMS. Si el motivo dice que XMS solo tiene ese código en **otro lugar**, el de la orden aún no ha llegado de MDM: comprobar el retraso del grupo `xms-mdm-locations` y su cola de errores o, si se acaba de actualizar XMS, rellenar los ids (4.9). En el depósito de vacíos solo sale si SIL no envió la dirección elegida completa (línea de dirección y UBIGEO): completarla en MDM también lo resuelve |
| `ort06.location.ambiguous` | Varias empresas usan ese código en MDM y la orden llegó sin el id del lugar, que SIL envía siempre: revisar en SIL por qué falta. En el puerto, que se busca solo por código, el código del terminal coincide con el de lugares de varias empresas: hay que cambiarlo en MDM |
| `ort06.customer.not_found` | Dar de alta al cliente en LOGAWARE (CLI-02 o el TMS) con el RUC que envía SIL y reenviar; XMS no lo crea. Si el cliente tiene fila en `[xms_lgw_ort06].[Sil_Logaware_Clientes]`, comprobar antes que su documento sea el correcto: la fila vigente manda sobre el RUC de SIL |
| `ort06.contract.length` | Una equivalencia o un dato de lugar no cabe en ORT-06: corregir el valor en su dueño, nunca truncarlo. Si el motivo nombra un código SIL de tipo de carga (producto) o de categoría de carga (tipo de producto), registrar su equivalencia en `xms_homologation.Equivalences`, con código y nombre de hasta 20 caracteres; SIL reenvía la orden con una versión nueva |
| `ort06.cargo.*`, `ort06.schedule.*`, `ort06.field.*`, `ort06.customer.ruc.invalid` | El dato viene mal de SIL: corregir en SIL y reenviar. Si el motivo de `ort06.customer.ruc.invalid` habla del documento mapeado, lo que se corrige es la fila del cliente en XMS |
| `ort06.contact.mail.missing` | El usuario que transfirió la orden no tiene un correo válido (formato de correo, hasta 60 caracteres): registrarlo en su usuario y volver a transferir la orden desde SIL. Si pasa con **todos** los usuarios, SIL no envía `dispatch.senderEmail`: comprobar su versión y, mientras tanto, configurar `DefaultContact__Mail`. Al anular, el correo es el de quien anula (`senderEmail` de la petición) y se corrige igual |
| `ort06.customs.office.missing` | El puerto de embarque que nombra el motivo no tiene código de aduana en XMS. Si el puerto es correcto, pedir el código al área usuaria, añadirlo (2.2) y reiniciar; si no lo es, corregirlo en SIL. En ambos casos, SIL reenvía la orden con una versión nueva |
| `ort06.customs.regime.missing` | El tipo de operación que nombra el motivo no tiene régimen en XMS: pedir el código al área usuaria, añadirlo (2.2) y reiniciar; SIL reenvía la orden con una versión nueva |
| `lgw.ort06.already_planned` | LOGAWARE no admite cambios tras planificar: se resuelve fuera de SIL y no se reintenta; no hay tarea automática (D-019 de SIL) |
| `lgw.rejected` | Leer los errores del motivo; si el texto describe una falla técnica y no una regla, ajustar `Ort06ErrorRules` (B-08) |

**Fila de un cliente en XMS.** Solo hace falta si LOGAWARE lo tiene registrado con otro RUC. Darla de baja no bloquea al cliente: vuelve a viajar su RUC de SIL. No conviene crearla, cambiarla ni darla de baja mientras el cliente tenga órdenes que aún se puedan anular: la anulación vuelve a mirar la tabla y llevaría un RUC distinto del que llevó el alta. Lo mismo vale para los lugares, las equivalencias y la configuración: la anulación envía la orden completa y la arma de nuevo con lo vigente (G-078).

### 4.2 Una orden está en la cola de errores (`dlq.xms-lgw-ort-06`)

1. La alerta `XmsDlqConMensajes` avisa; el registro conserva la clave (id de la orden), el grupo, los intentos y la causa en las cabeceras `unimar.dlq.*`.
2. Distinguir la causa: `InfrastructureFailureLimitExceeded` es LOGAWARE caído o circuito abierto (volver a intentar cuando responda); `attempts` = 4 sin esa causa es una respuesta que no se pudo interpretar o un fallo de la propia orden (mirar la línea de error con `stage` y `probableCause`).
3. Corregir la causa (restablecer LOGAWARE, ajustar el catálogo de errores, cargar una equivalencia).
4. **Repetir** la orden con la herramienta de operación ([4.2.1](#421-repetir-una-orden-de-la-cola-de-errores)), nunca publicando a mano: a mano se pierde la clave (rompe el orden por orden), la cabecera del `transactionId` o se repiten mensajes que no tocaban.
5. No purgar la DLQ ni reiniciar pods para «destrabar»: la partición sigue sola tras la DLQ.

#### 4.2.1 Repetir una orden de la cola de errores

**Responsable: operación de TI** (D-032). La herramienta **no corrige datos ni decide por sí sola qué repetir**: lo decide quien opera, con el motivo ya corregido. Es `scripts/ops/reprocesar-dlq.sh`, un envoltorio de `Unimar.Xms.Tools.DlqReplay`. Lee `dlq.xms-<código>` y republica cada mensaje elegido en `sil.solicitud.evento` con la **misma clave** y **todas sus cabeceras** (`ce_*`, `traceparent`, `baggage` con el `transactionId`), más `xms-replay` (ejecución, hora y posición de origen) para dejar rastro. Quita solo las `unimar.dlq.*` (el motivo del fallo anterior). **No borra ni modifica la cola de errores.**

**Cuándo repetir y cuándo no:**

| Qué muestran las cabeceras `unimar.dlq.*` | ¿Repetir? |
| :--- | :--- |
| `InfrastructureFailureLimitExceeded`: LOGAWARE caído o circuito abierto | Sí, **cuando LOGAWARE responda** (ver 4.3 y 4.4) y el circuito haya cerrado |
| Respuesta que no se pudo interpretar o fallo de la propia orden (`attempts` = 4) | Sí, **tras corregir la causa** (catálogo de errores, equivalencia cargada, defecto corregido) |
| Cuerpo ilegible u orden sin `orderId` y versión válidos (mensaje veneno, `attempts` = 1) | **No.** La herramienta lo omite (`cuerpo-ilegible`, `orden-invalida`): repetirlo volvería a la cola de errores. Corregir el emisor y pedir a SIL una **versión nueva** |
| Un rechazo de negocio | **No es un mensaje de la cola de errores:** es un resultado (4.1). **Nunca se repite sin corregir primero la causa**; `origin` y `errors[]` del rechazo ([D-031](../../DECISIONS.md#decisiones-locales)) dicen quién rechazó y por qué. Corregido el dato, SIL reenvía con una versión nueva |

**Pasos:**

```bash
export Messaging__Kafka__BootstrapServers=<servidores>        # y SecurityProtocol / certificados: ver el README de scripts/ops; nunca en el repositorio
# 1. Simulacro (por omisión): lista lo que se repetiría, sin publicar nada
bash scripts/ops/reprocesar-dlq.sh --adaptador LGW-ORT-06 --erp-codigo <erpCodigo>
# 2. Ejecución real, con el mismo filtro (exige al menos uno)
bash scripts/ops/reprocesar-dlq.sh --adaptador LGW-ORT-06 --erp-codigo <erpCodigo> --ejecutar
```

Filtros: `--orden` y `--erp-codigo` (repetibles), `--desde-offset`/`--hasta-offset` y `--desde`/`--hasta` (hora UTC del registro en la cola de errores). `--tope` limita cuántos mensajes repite la ejecución (10 por omisión, máximo 1000). Un solo adaptador por ejecución. Cada mensaje repetido queda en la salida y, con `--ejecutar`, en `reprocesar-dlq-<ejecución>.jsonl` (orden, `erpCodigo`, `transactionId`, posiciones; sin cuerpo ni datos personales): adjuntarlo al incidente. Salida: 0 correcto, 1 uso, 2 sin conexión, 3 fallo al leer o publicar (la ejecución se detuvo en ese mensaje; repetirla es seguro).

**Qué pasa al repetir** (probado de extremo a extremo con Kafka real y el simulador):

| Situación | Resultado |
| :--- | :--- |
| La orden **nunca se aplicó** (cayó a la cola de errores por infraestructura) | Se aplica una sola vez; el acuse sale por el outbox con el mismo `transactionId`. Los intentos fallidos no dejan la orden como aplicada |
| La orden **ya se aplicó** (se repite dos veces, o un reintento posterior la resolvió) | No se vuelve a aplicar: la guarda de versión descarta una versión igual o menor a la aplicada; sin acuse nuevo ni llamada al tercero (la herramienta conserva el `ce_id`, así que el inbox tampoco ve un mensaje distinto) |
| **Hay una versión posterior** ya aplicada | La versión repetida es menor y se descarta sin acuse ni llamada a LOGAWARE (la misma guarda de versión). Repetir versiones antiguas es inofensivo, pero no aporta nada: filtrar por `erpCodigo` y revisar qué versión es la vigente |
| La orden **ya fue anulada** (`OrderCorrelations.Status = 'Cancelled'`) | «Anulada» es un estado final (historia funcional XMS-001 §10.2): cualquier versión posterior se descarta sin acuse ni llamada a LOGAWARE, con un aviso en el registro y `xms.orders.discarded` con `xms.discard.reason = cancelled`. Si SIL necesita la orden de nuevo, debe emitir una orden nueva |
| **Mensaje veneno** | Omitido y contado en el resumen; no se publica |
| **LOGAWARE sigue caído** | La orden vuelve a la cola de errores (hasta el techo de reintentos): confirmar que LOGAWARE responde **antes** de ejecutar |
| El bróker no confirma una publicación | La herramienta se detiene en ese mensaje (no salta al siguiente: rompería el orden por orden) |

El resumen cuenta cuántos se leyeron, cuántos se republicaron y cuántos se omitieron por motivo (`fuera-de-filtro`, `sin-clave`, `sin-cuerpo`, `cuerpo-ilegible`, `orden-invalida`, `clave-incoherente`, `sin-topic-origen`, `topic-origen-inesperado`). Tras ejecutar: la correlación pasa a `Accepted` o `Rejected` y `xms_kafka_dead_lettered_total` deja de crecer; los mensajes repetidos **siguen** en la cola de errores hasta que vence su retención (30 días): es el historial, no una tarea pendiente. La alerta `XmsDlqConMensajes` se apaga cuando pasa la ventana de la métrica, no al repetir.

### 4.3 LOGAWARE no responde

1. `XmsCircuitBreakerAbierto` y `XmsLogawareLlamadasFallidas` indican la caída. Con el circuito abierto se pausan las llamadas y los mensajes esperan en el topic de SIL (retención de al menos 7 días): **no se pierde nada**.
2. Un fallo de infraestructura no consume reintentos de la orden (D-008); si dura más que el límite de pruebas de infraestructura, la orden va a la DLQ con esa causa (4.2).
3. Cuando LOGAWARE responde, el circuito pasa a semiabierto y se reanuda solo.

### 4.4 La sesión con LOGAWARE falla

- `XmsLogawareSesionesEnTormenta`: muchos inicios de sesión juntos. Causas posibles: dos procesos consumiendo a la vez (P-04: se desconoce si un nuevo inicio invalida el token anterior) o LO-01 que rechaza. Con el candado de líder (D-036) **no debería haber dos consumiendo**: comprobar en 4.8 que solo una réplica tiene `leadership_held` en 1 para el recurso del adaptador; si hay dos en 1, es un defecto del candado (revisar la base y el registro «perdió el candado de líder») y se deja **una** réplica mientras se corrige.
- **Aviso: la cuenta de LOGAWARE se bloquea por intentos fallidos** (el umbral no está documentado). Tras un rechazo de credenciales (400, 401, 403 o `Successful` falso), XMS **no vuelve a intentar** durante `Session:RejectedLoginCooldown` (15 min): las órdenes fallan como indisponibilidad sin salir a LOGAWARE y queda un registro de error con la hora hasta la que espera. **No reiniciar el host en bucle ni probar credenciales a mano contra LOGAWARE:** cada intento cuenta para el bloqueo. Corregir `XMS_LGW_USER`, `XMS_LGW_PASSWORD` o `XMS_LGW_COMPANY` (el código de compañía también se valida), reiniciar **una vez** y, si persiste, pedir a LOGAWARE que revise o desbloquee la cuenta. Un 5xx o un plazo agotado de LO-01 no activan el enfriamiento.
- Un inicio de sesión rechazado (credenciales mal cargadas o rotadas) es **infraestructura**, no un fallo de cada orden: abre el circuito en vez de llenar la DLQ. Revisar las referencias `env:` o `file:` y el valor en el almacén de secretos.
- El token y las credenciales **nunca** aparecen en logs, trazas ni mensajes de rechazo; si aparecen, es un defecto grave (S-43, RNF-XMS-07).

### 4.5 Una orden quedó «en curso» sin resultado

La correlación (`xms_correlation.OrderCorrelations`) con `Status = Received` y sin acuse ni rechazo es una orden que se reservó y no llegó a registrarse: el proceso cayó durante la llamada a LOGAWARE o el fallo agotó los reintentos (D-027). El vigilante (D-028) la detecta cuando supera `OrphanWatch:MaxAge`: sube `xms_orders_stale`, salta `XmsOrdenEnCursoHuerfana` y el registro trae una advertencia por orden con su `transactionId`. **XMS no la reprocesa solo:** reprocesar es decisión de operación. Cómo se retoma (propuesta):

1. **Ubicar la orden:** buscar en el registro «está en curso sin resultado» por `transactionId`, o consultar `OrderCorrelations` por adaptador, `Status = 'Received'` y `UpdatedAt` antigua. Confirmar que sigue `Received` (si una versión posterior la adelantó, ya no lo está).
2. **Si el mensaje está en la DLQ** (`dlq.xms-lgw-ort-06`): repetirlo como en 4.2, tras corregir la causa.
3. **Si no está en la DLQ** y el consumo está activo (el proceso cayó a mitad de la llamada y el offset avanzó): pedir a SIL que **reemita la solicitud de esa misma orden y versión**, o, si el mensaje sigue en el topic por la retención, mover el offset del grupo `xms-lgw-ort-06` a esa posición con el grupo detenido (`kafka-consumer-groups --reset-offsets --to-offset`). La reentrega ve la misma versión `Received`, la retoma (`VersionVerdict.Resume`), repite la llamada (idempotente por `erpCodigo`, RN-XMS-03) y registra el resultado una sola vez (el inbox y `AwaitsResultOf` lo garantizan).
4. **Comprobar:** la correlación pasa a `Accepted` o `Rejected`, el resultado sale por el outbox y `xms_orders_stale` baja a 0 en la pasada siguiente (`OrphanWatch:Period`); la alerta se apaga sola.

Si la orden vuelve a quedar huérfana tras la reentrega, el motivo es de infraestructura (LOGAWARE caído, ver 4.3 y 4.4). Una orden `Received` que no avanza con el consumo activo, sin mensaje en la DLQ y sin reentrega posible es un defecto: revisar el offset del grupo.

### 4.6 LOGAWARE aceptó sin número de ORT

**No es lo esperado:** LOGAWARE devuelve el número en la raíz de la aceptación, como `ortNumero`, aunque el Swagger de test-api documente solo `{"isSuccess": true}`. La orden **quedó aceptada** y se publicó con la ORT nula (SIL la admite): no hay que reenviarla. Al cerrarla, XMS registra una advertencia, sube `xms_orders_accepted_without_number_total` y salta `XmsLogawareAceptoSinNumeroDeOrt`, **informativa** y filtrada a los adaptadores de LOGAWARE (`unimar_adapter_system="LGW"`).

1. **Ubicar la orden:** buscar en el registro «sin número de ORT y XMS no conoce ninguno»; la línea trae la orden.
2. **Obtener el número:** se confirma en el TMS (o por la conciliación por ORT-03, fuera de alcance de este adaptador).
3. **Si pasa en todas las órdenes:** LOGAWARE pudo cambiar la respuesta de ORT-06; contrastarla con el [contrato](../02-diseno/contrato-lgw-ort06-xms-001.es.md) (sección 3) y avisar a desarrollo.

Un reenvío que no repite un número ya conocido, o una anulación sin él, **no** sube el contador ni avisa. En la anulación LOGAWARE sí lo repite; en el reenvío falta comprobarlo (G-068). En el reenvío, el acuse de ese envío sale con la ORT nula aunque XMS conserve la anterior.

### 4.7 El límite de llamadas a LOGAWARE se agota o LOGAWARE responde 429

**Cupo de 60 llamadas por hora (`Quota`).** Una orden gasta normalmente 1 llamada, y hasta 5 en el peor caso (sesión, cliente, transportista, orden y un token rechazado). XMS solo empieza una orden si caben las 5. Con el cupo vacío salen sin espera unas 50 órdenes (menos si son de clientes que XMS no ha comprobado ese día: cada uno gasta una llamada más); las siguientes esperan en Kafka, en orden, y salen solas a medida que vencen las llamadas de hace una hora.

- **No hay que hacer nada** mientras esperan: no gastan reintentos, no van a la cola de errores, no abren el circuito y el bróker no expulsa al consumidor. `XmsLagDeConsumo` puede saltar en una carga masiva; el registro «Espera cupo de llamadas» lo explica. Un reintento que espera cupo más de `OrphanWatch:MaxAge` también aparece como orden en curso: no es huérfana.
- **Una anulación no espera.** Usa las llamadas que las órdenes dejan libres y, si no queda ninguna, responde al momento `503` «Sin cupo de llamadas al TMS» con `Retry-After`. No se guardó nada: se repite después. SIL muestra su propio texto de TMS no disponible.
- **Reiniciar XMS pone la cuenta a cero.** Está en memoria: tras un reinicio, un cambio de líder o con la anulación atendida por otra réplica, XMS puede pasar de 60 en esa hora. No reiniciar durante una carga masiva. Si LOGAWARE responde 429, XMS deja de llamar lo que diga `Retry-After`, o 10 minutos, y sigue. Con otro código (no consta cuál usa) cuenta como un fallo de LOGAWARE y puede acabar en la cola de errores.
- **Si LOGAWARE amplía el límite**, subir `Xms__Adapters__LGW-ORT-06__Quota__Limit` y reiniciar.

**Ritmo por segundo (`RateLimit`).**

El limitador (D-033) hace **esperar** a la llamada cuando se excede `RateLimit:PermitsPerSecond`: no falla, conserva el orden por orden y no gasta el plazo de la llamada ni retiene conexión de base. Qué mirar:

1. **`XmsLogawareEsperasDeLimitadorAgotadas`:** hay llamadas cuya espera pasó de `RateLimit:MaxWait`. Cada una dejó un registro de advertencia «agotó el tope» con su `transactionId` y falló como indisponibilidad transitoria: **se reintenta en sitio** y no consume el techo de reintentos ni abre el circuito. Si la causa es una carga masiva puntual, no hay que hacer nada: el reintento la absorbe. Si es sostenida: revisar `PermitsPerSecond`; no cambia el cupo por hora.
2. **`unimar_resilience_ratelimit_paused_total` crece:** LOGAWARE respondió 429 y XMS cerró el cupo lo que dijo `Retry-After` (o `Quota:PauseWithoutRetryAfter`). El 429 también cuenta como fallo del circuito (D-026). Sin un reinicio reciente, el límite real es menor que `Quota:Limit`: bajarlo y preguntar a LogAware.
3. **Una pausa más larga que `MaxWait`** hace fallar (y reintentar en sitio) a las llamadas que esperan; no es un defecto. Una pausa nunca pasa de `MaxPause`.
4. **Una repetición masiva de la cola de errores** ([4.2.1](#421-repetir-una-orden-de-la-cola-de-errores)) hereda el límite: las órdenes tardan más, no fallan. Usar `--tope` bajo si hay prisa por ver el efecto.
5. El cubo y el cupo son **por proceso**, y como solo consume el líder de cada adaptador (D-036) el límite efectivo es el configurado y no se multiplica con las réplicas. Si algún día consumieran dos réplicas a la vez, el límite real sería su suma (misma condición que el circuit breaker local, D-010).

### 4.8 Operar dos réplicas: activa y en espera, y cómo leer el candado (D-036)

Cada adaptador encendido tiene su **candado de líder** en la base de XMS (recurso `xms:leader:<código>`, p. ej. `xms:leader:LGW-ORT-06`; un candado por adaptador, así que ECO-TST-00 y LGW-ORT-06 eligen su líder por separado). Solo el proceso que lo tiene arranca el consumidor Kafka de ese adaptador; los demás **esperan sin consumir** y reintentan cada `Leader:AcquireInterval`.

**Estado sano con dos réplicas: una activa y una en espera.** La segunda réplica **no suma capacidad ni límite**: es respaldo. Se despliega igual que la primera (misma base, mismo Kafka, mismas credenciales), sin cambiar nada más.

| Qué ves | Qué significa |
| :--- | :--- |
| `leadership_held{leadership_resource="xms:leader:LGW-ORT-06"}` = 1 en una réplica y 0 en la otra | Sano: la primera consume y la otra espera |
| Registro «Tomó el candado de líder de xms:leader:LGW-ORT-06; trabaja tras 00:00:04 de relevo» | Esa réplica es la líder (el relevo evita consumir antes de que la anterior haya parado) |
| Registro «Espera el candado de líder de xms:leader:LGW-ORT-06 (lo tiene otro proceso)» | Esa réplica espera; sale una sola vez por periodo de espera |
| `leadership_acquire_attempts_total{leadership_resource="xms:leader:LGW-ORT-06", leadership_outcome="busy"}` crece cada ~10 s en la réplica que espera | Normal: son los reintentos de la que espera. En la líder no debe crecer |
| `leadership_acquire_attempts_total{leadership_resource="xms:leader:LGW-ORT-06", leadership_outcome="error"}` crece | SQL Server no responde o rechaza la conexión: sin base no hay candado ni consumo (la correlación y el outbox también dependen de ella) |
| Registro «Perdió el candado de líder de xms:leader:LGW-ORT-06: deja de trabajar y vuelve a esperar» | La líder dejó de poder comprobar su candado (la conexión se cortó o la base no contestó en `Leader:HeartbeatTimeout`): paró su consumidor y compite de nuevo; la otra réplica asumirá |
| `XmsAdaptadorSinLider` | Hay réplicas esperando y **ninguna** lidera durante 5 min: el adaptador no consume. Ver «Sin líder» abajo |

**Conmutación esperada.** Si la líder cae (o se la detiene), SQL Server libera su candado al cerrarse su conexión; la que espera lo toma en su siguiente intento (hasta `Leader:AcquireInterval`, 10 s), espera el relevo (4 s) y arranca su consumidor. A eso se suma la reasignación de particiones de Kafka: con una parada ordenada es inmediata, tras una muerte brusca espera la sesión del grupo (45 s por omisión del cliente). Una orden que la líder tuviera en vuelo puede terminar a la vez que la nueva empieza; el inbox y la guardia de versión la absorben (sin acuse duplicado). Todos estos tiempos son propuesta, por medir.

**Sin líder (`XmsAdaptadorSinLider`).** (1) Mirar `leadership_acquire_attempts_total` (filtrar `leadership_resource=~"xms:leader:.*"`) por resultado: `busy` sostenido en todas las réplicas indica que alguien retiene el candado sin consumir (p. ej. una conexión a medias que SQL Server aún no dio por muerta: se libera sola cuando lo hace); `error` indica problema con la base. (2) En la base de XMS: `SELECT request_session_id FROM sys.dm_tran_locks WHERE resource_type = 'APPLICATION' AND resource_description LIKE '%xms:leader:LGW-ORT-06%'` da la sesión que tiene el candado y `sys.dm_exec_sessions` (`program_name = 'xms-leader'`) de qué host viene. (3) Si esa sesión es de un proceso que ya no existe, `KILL <sesión>` libera el candado y la espera asume. Nunca matar la sesión de una líder sana: solo provoca una conmutación.

**Qué NO hace el candado.** No sustituye a la idempotencia (la corrección sigue en el inbox, la guardia de versión y la llamada idempotente por `erpCodigo`) ni resuelve P-04: mientras LogAware no responda si un nuevo inicio de sesión invalida el anterior, el diseño sigue exigiendo un solo consumidor. Si P-04 se responde con «no invalida», se puede estudiar consumir en más de una réplica, pero eso exige antes un limitador y un breaker compartidos (D-010, D-033) y es otra decisión.

### 4.9 Rellenar los ids de los lugares de MDM

La tabla `xms_homologation.MdmLocations` nace vacía y se llena con lo que llega de `mdm.party.state`. Los lugares que XMS ya había leído no vuelven solos: el grupo `xms-mdm-locations` sigue desde su offset. Hay que hacerlo una vez al actualizar desde una versión sin esa tabla, y también después de volver a una versión anterior y actualizar de nuevo.

**Mientras no se haga**, un lugar que aún no tiene su id se busca por su código, como antes: si dos empresas lo comparten, puede salir la dirección de la otra. Cuando ya llegó el lugar de una de ellas, la orden de la otra se rechaza con `ort06.location.missing`.

1. Elegir un momento sin órdenes en curso y aplicar la migración (`Unimar.Xms.Migrator`). Solo crea la tabla: la versión anterior puede seguir funcionando.
2. Detener **todas** las réplicas de XMS. Kafka no deja mover el offset de un grupo con miembros; tras una parada brusca, esperar 45 s.
3. Volver el grupo al principio del topic, que es compactado y conserva el último estado de cada empresa:

   ```bash
   kafka-consumer-groups.sh --bootstrap-server <servidores> --group xms-mdm-locations \
     --topic mdm.party.state --reset-offsets --to-earliest --execute
   ```

4. Arrancar XMS y esperar a que el grupo quede sin retraso (`--describe`, columna `LAG` en 0).
5. Comprobar en la base de XMS:

   ```sql
   -- Lugares que solo tienen código: deben quedar solo los sembrados a mano (terminales y datos de prueba).
   SELECT l.PlaceCode, l.Name FROM [xms_homologation].[Locations] l
   WHERE NOT EXISTS (SELECT 1 FROM [xms_homologation].[MdmLocations] m WHERE m.PlaceCode = l.PlaceCode);
   -- Códigos que usan varias empresas: los que antes se pisaban.
   SELECT PlaceCode, COUNT(DISTINCT OwnerReferenceId) AS Empresas FROM [xms_homologation].[MdmLocations]
   GROUP BY PlaceCode HAVING COUNT(DISTINCT OwnerReferenceId) > 1;
   ```

Repetirlo no hace daño: cada mensaje deja las mismas filas, y no se tocan las sembradas a mano ni el código ERP. No borrar filas de `Locations`: guarda los terminales y es la única tabla que lee la versión anterior.

## 5. Probar y reproducir en local

```bash
bash scripts/dev-infra/dev-infra.sh up                          # Kafka + SQL Server + observabilidad
bash scripts/dev-infra/migrar-local.sh                          # esquema
bash scripts/dev-infra/simulador-logaware.sh up                 # LOGAWARE simulado: APIs en /test-api, LO-01 en /lms-mobile/api/LoginWebAPI (usuario y clave «simulador», compañía UNITST; bloquea tras 3 fallos, /sim/reset desbloquea)
bash scripts/dev-infra/e2e-lgw-ort06.sh                         # (también lo corre el pre-push, D-037) E2E local: todos los casos contra el simulador y, al final, dos réplicas con el candado de líder (kill -9 de la líder)
bash scripts/dev-infra/simulador-logaware.sh expirar            # vence los tokens: prueba la re-autenticación
bash scripts/dev-infra/dev-infra.sh instancia                   # qué instancia y qué puertos (XMS_DEV_INFRA_ID; sin él, los de siempre)
# Con una orden SIM-500-… en la cola de errores: restablecer LOGAWARE y repetirla (simulacro por omisión; ver 4.2.1)
# (18080 y 9092 son los de la instancia predeterminada; en otra, los que imprime `dev-infra.sh instancia`)
curl -X POST "http://127.0.0.1:18080/sim/recover?erp=<erpCodigo>"
Messaging__Kafka__BootstrapServers=localhost:9092 Messaging__Kafka__SecurityProtocol=Plaintext Messaging__Kafka__AllowPlaintext=true \
  bash scripts/ops/reprocesar-dlq.sh --adaptador LGW-ORT-06 --erp-codigo <erpCodigo> --ejecutar
```

Si el E2E o `dev-infra.sh up` se detienen con código 3 (`Login failed for user 'sa'`), 4 o 5, o con «E2E excedió el tiempo» (124), sigue [Esperas con tope y qué hacer cuando fallan](../../scripts/dev-infra/README.md#esperas-con-tope-y-qué-hacer-cuando-fallan-d-053): la causa habitual es una clave de `sa` distinta en el volumen compartido de la instancia y se resuelve con `dev-infra.sh reset` (con el mismo `XMS_DEV_INFRA_ID`, si lo usas) o con una instancia propia ([Instancias](../../scripts/dev-infra/README.md#instancias-un-juego-de-infraestructura-por-worktree-d-054)).

El escenario de cada orden lo elige su `erpCodigo` (`SIM-REJECT-…`, `SIM-PLANNED-…`, `SIM-500-…`, `SIM-500ONCE-…`, `SIM-TIMEOUT-…`, `SIM-LATE-…`, `SIM-NONUM-…`, `SIM-GARBAGE-…`, `SIM-429-…`: 429 con `Retry-After` la primera vez y acepta después); el resto se acepta. El simulador anota la hora real de cada llamada que recibe (`GET /sim/state` trae `arrivals` y `rateLimited`). Ver [semillas](../../scripts/dev-infra/semillas/README.md).

## Verificación de este documento

`validate-docs`, `validate-ubicacion-artefactos`, `validate-cadena-artefactos` y markdownlint; enlaces relativos resueltos; sin fechas (S-24).

## Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.27.0 | 2026-12-29 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | Orden para activar en UMS el permiso `tms_order.cancel` de la anulación (1.7) |
| 0.26.0 | 2026-12-29 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | `contactoMail` es el correo de quien transfiere la orden en SIL: `DefaultContact` pasa a respaldo opcional, parámetro `RequireContactMail` y qué hacer con `ort06.contact.mail.missing` (4.1) |
| 0.25.0 | 2026-12-28 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | Cupo de 60 llamadas por hora a LOGAWARE: parámetros `Quota`, señales, alerta y procedimiento 4.7. Guía de encendido 1.6 con el error de cada variable, comprobada arrancando, y carga oficial de la homologación con `Unimar.Xms.Migrator seed` |
| 0.24.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | Lugares de MDM por su id: tabla `MdmLocations`, cómo rellenarla al actualizar (4.9) y qué hacer con `ort06.location.ambiguous` y `ort06.location.missing` (4.1) |
| 0.23.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | El cliente viaja con su RUC de SIL y su fila de mapeo es opcional (enmienda de D-061): qué hacer con `ort06.homologation.missing`, `ort06.customer.not_found` y `ort06.customer.ruc.invalid`, y cuándo tocar la fila de un cliente (4.1) |
| 0.22.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | Parámetro `ConsolidatedShipmentTypes` (F-008) y `ort06.location.missing` en el depósito de vacíos, que ya sale de la dirección elegida en SIL |
| 0.21.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | `Defaults:Modality` pasa a `F` y `Defaults:Priority` a `MEDIA` (F-008 y F-015 del seguimiento v0.2) |
| 0.20.0 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | `ort06.contract.length` (4.1): un código de producto o de tipo de producto que no cabe se resuelve registrando su equivalencia (enmienda de D-056, punto 5) |
| 0.19.0 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | Aduana y régimen de ORT-06 fijos en la configuración: parámetros `AdditionalData`, `CustomsOffices` y `CustomsRegimes`, sección 2.2 (añadir un puerto, activar otro dato) y qué hacer ante `ort06.customs.office.missing` y `ort06.customs.regime.missing` (D-072) |
| 0.18.0 | 2026-12-22 | Redacción técnica, con el agente `unimar-tech-writer` | Aceptación sin número de ORT (3 y 4.6): deja de ser lo esperado porque XMS ya lee `ortNumero`; se avisa y se cuenta al cerrar la orden, solo si XMS no conoce ningún número; la alerta sigue informativa y solo cuenta los adaptadores de LOGAWARE; pasos para soporte (D-071, G-037) |
| 0.17.0 | 2026-12-22 | Redacción técnica, con el agente `unimar-tech-writer` | `ContainerSpecs` con el peso del lleno y del vacío (`EmptyWeightKg`) por tipo; la aceptación sin número se explica porque XMS todavía no lee `ortNumero` |
| 0.16.0 | 2026-12-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Contacto por omisión de ORT-06 (`DefaultContact:*`, variables `Xms__Adapters__LGW-ORT-06__DefaultContact__Mail`, `__Name` y `__Mobile`): LOGAWARE rechazó un alta sin `contactoMail` en la prueba real contra UNITST |
| 0.15.0 | 2026-12-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Contrato real de LOGAWARE (Swagger de test-api y prueba en vivo): `LoginUrl` y `XMS_LGW_COMPANY` para encender, `BaseUrl` con el prefijo `/test-api`, rutas del Swagger, token JWT de 30 minutos, enfriamiento `Session:RejectedLoginCooldown` con el **aviso de bloqueo de la cuenta**, guarda de arranque con `LoginUrl` y `CompanyCodeRef`, sin `TokenPlacement`, y la aceptación sin número como lo esperado con su alerta informativa |
| 0.14.0 | 2026-12-10 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Mapeo de cliente y transportista en XMS (D-061): tablas `[xms_lgw_ort06].[Sil_Logaware_Clientes]` y `[Sil_Logaware_Transportistas]` (las carga el negocio, por código SIL o RUC; sin fila vigente la orden se rechaza con `ort06.homologation.missing`), comprobación del transportista por PRO-01 (`LGW-PRO-01`, `CarrierCacheTtl`, rechazo `ort06.carrier.not_found`) y hasta 5 llamadas por orden |
| 0.12.0 | 2026-11-23 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Tres ambientes `Development`, `Uat` y `Production` (D-051): archivo versionado de cada uno sin secretos, secretos solo por entorno, guarda de arranque en `Uat` y `Production` (secreto ausente o LOGAWARE apuntando a un simulador no arranca) y pendientes G-019 a G-021 |
| 0.13.0 | 2026-11-23 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Valores por omisión de la v0.2 (`Modality` `L`, `DeliveryInOneTrip` `false`) y parámetro `Budget` (D-052); rechazos nuevos `ort06.operation.unsupported` con el tipo y `ort06.reefer.temperature.invalid` |
| 0.11.0 | 2026-11-20 | aarroyo, con el agente `unimar-dev-backend-dotnet` | El indicador de líder pasa a la métrica de la shell `Leadership` 0.1.1 (D-048, cierra G-015): `xms_leader_held{unimar_adapter_code}` se retira y es `leadership_held{leadership_resource="xms:leader:<código>"}`; `XmsAdaptadorSinLider` conserva su semántica sobre ella |
| 0.10.0 | 2026-11-20 | aarroyo, con el agente `unimar-dev-backend-dotnet` | La elección de líder pasa a la shell `Leadership` (D-046): el contador de intentos es `leadership_acquire_attempts_total{leadership_resource, leadership_outcome}`; `xms_leader_held` y la alerta no cambian |
| 0.9.0 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Borde HTTP (D-040): `AllowedHosts` por entorno (sin él fuera de `Development` no arranca), sondas con host permitido, HTTPS con 308 y HSTS con rampa, `transactionId` acuñado por HTTP y fallos de arranque enmascarados |
| 0.8.0 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Bordes que fallan cerrado (D-038): errores de arranque nuevos (sin Kafka con adaptadores encendidos, opciones inválidas), bandera `Xms:AllowInertConsumer` solo para desarrollo, sonda `GET /health/ready` real, `https` obligatorio y rutas relativas |
| 0.7.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Candado de líder por adaptador (D-036): solo consume una réplica por adaptador; parámetros `Leader:*`, señales `xms_leader_held` y `xms_leader_acquire_attempts_total` con la alerta `XmsAdaptadorSinLider`, y procedimiento 4.8 para operar dos réplicas activa/espera y leer el candado |
| 0.6.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Presupuesto de llamadas por orden y tope de tiempo total `OrderTimeout` (D-035): `HandlerTimeout` 120 s, `MaxPollInterval` 10 min, fórmula del guard, qué pasa al vencer el tope y cómo salir de un arranque fallido |
| 0.5.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Plazo del manejador `Messaging:Kafka:HandlerTimeout` explícito (D-034): valor, relación con `RateLimit:MaxWait` y `CallTimeout`, y qué hacer si la validación de arranque falla |
| 0.4.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Límite de llamadas a LOGAWARE (D-033): parámetros `RateLimit:*` (propuesta, por confirmar con LogAware), señales y alerta de esperas agotadas, procedimiento 4.7 y escenario `429` del simulador |
| 0.3.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Herramienta de repetición de la cola de errores (D-032): responsable, cuándo repetir y cuándo no, pasos, qué pasa si la orden ya se aplicó, hay una versión posterior o es veneno, y reproducción local con `/sim/recover` |
| 0.2.0 | 2026-11-17 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Vigilante de órdenes huérfanas (D-028): parámetros `OrphanWatch`, señal `xms_orders_stale` con sus alertas y procedimiento 4.5 con cómo se retoma; métricas de fase y transacciones abiertas (D-029) |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Borrador inicial: encendido, parámetros, señales y alertas, procedimientos de rechazo, cola de errores, caída del tercero, sesión y aceptación sin número, y reproducción local |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

# Contrato de `LGW-ORT-06`: lo que entra de SIL y lo que sale a ORT-06

> **Artefacto:** Contrato del adaptador (documento de diseño)
> **Identificador:** `CTR-XMS-001`
> **Fase:** 2 — Diseño y Arquitectura
> **Alcance:** local
> **Estado:** Borrador (propuesta)
> **Versión:** 0.9.0
> **Plantilla canónica:** sin plantilla canónica
> **Deriva de:** [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md), [Blueprint](./blueprint-xms-001.es.md) §6.5 y el Excel de integración de LOGAWARE (PDF v3, ORT-06)

---

## Resumen ejecutivo

El Blueprint dejó pendiente el contrato campo a campo («bloqueado por el Swagger»). Este documento lo fija **tal como está construido** y marca **propuesta** todo lo que ni el PDF v3 ni SIL confirman. Tiene tres partes: lo que XMS **exige** de `data` en los eventos de SIL, cómo cada dato **llega** a ORT-06, y las **discrepancias** del Excel que el código resuelve de una forma declarada. La versión 0.7.0 lo alinea con la **v0.2 de la interfaz** (hoja «3. Estructura ORT-06» con el seguimiento de UNILOG y el «Ejemplo de solicitud» actualizado) y con las reglas de negocio de los tramos y de la carga ([D-052](../../DECISIONS.md#decisiones-locales), propuesta).

**Dos tramos, siempre.** SIL no define planes: XMS arma el **tramo 1** (recojo en el **depósito temporal**, entrega en el **lugar de llenado**) y el **tramo 2** (recojo en el lugar de llenado, entrega en el **puerto de embarque con su institución portuaria**). La **carga** son los contenedores a mover manifestados en la OTR: una línea por tipo y clase de contenedor, igual en `carga[]` y en `plan[].cargas[]` de cada tramo, sin «Lleno» ni «Vacío». La plantilla de tramos la elige `Unimar.Shells.Net.Factory` por el modelo homologado de la orden; hoy solo `EXPO` con contenedores tiene plantilla.

Todo el contrato vive en el adaptador (ACL): el formato de ORT-06 no sale de `Unimar.Xms.Adapters.Lgw.Ort06` y el núcleo no contiene ningún tipo de LOGAWARE ([D-006](../../DECISIONS.md#decisiones-locales), [D-016](../../DECISIONS.md#decisiones-locales)).

## 1. Entrada: `data` del evento de SIL (propuesta a SIL)

> **Sustituida desde la 0.8.0** por la [sección 6](#6-entrada-desde-serviceordersent-de-sil-d-055-d-056): SIL publica `ServiceOrderSent` y la forma de abajo ya no llega de fuera. Se conserva porque es el **modelo interno** del adaptador (`Ort06OrderData`): el lector de la foto lo rellena y las reglas de validación, con sus nombres de campo, siguen siendo estas.

SIL fija el contenido de su evento; el Excel deja «Campo SIL» por identificar en toda la matriz (B-04). XMS **propone** esta forma (`SilOrderData`), con lector tolerante: ignora lo que no usa. Las citas son instantes **con zona obligatoria** (`Z` o `±hh:mm`, RFC 3339): un texto sin offset o solo con fecha se rechaza (`ort06.appointment.offset.required`, con el campo) y nunca se interpreta en la zona del servidor ([D-038](../../DECISIONS.md#decisiones-locales)); el adaptador las pasa a hora de Lima.

| Elemento de `data` | Tipo | Obligatorio | Se valida |
| :--- | :--- | :--- | :--- |
| `tipoOperacion` | texto | Sí | Con la clase de carga (hoy: hay `contenedores[]`) elige la plantilla de tramos. Solo `EXPO` con contenedores tiene plantilla (SP-XMS-08); otro tipo se rechaza **antes de consultar nada** con `ort06.operation.unsupported`, cuyo mensaje nombra el tipo (importación, carga suelta, bobinas y autos vendrán con su plantilla) |
| `transportista.{codigo,ruc}` | texto | No | F-003 ([D-061](../../DECISIONS.md#decisiones-locales)): código SIL o RUC del transportista terrestre, hasta 64 y 20 caracteres; con mapeo vigente en `[xms_lgw_ort06].[Sil_Logaware_Transportistas]` y el documento mapeado existente en LOGAWARE por PRO-01. Si viene sin código ni RUC, `ort06.field.required`. Sin él no se envía `transportistaDctoIdentidadNumero` |
| `cliente.{codigo,ruc}` | texto | Sí, uno de los dos | F-002 ([D-061](../../DECISIONS.md#decisiones-locales)): llave código SIL y, de respaldo, RUC; con mapeo vigente en `[xms_lgw_ort06].[Sil_Logaware_Clientes]` (sin fila: `ort06.homologation.missing`; con código no se cae al RUC). El documento mapeado debe ser un RUC válido (R-09, `ort06.customer.ruc.invalid`) y existir en LOGAWARE por CLI-01 |
| `cliente.contacto.{nombre,correo,celular}` | texto | No | Largos del PDF; celular sin guiones |
| `tipoCarga`, `categoriaCarga`, `centroCosto` | código SIL | Sí | Hasta 64 caracteres (`ort06.field.length`) y con equivalencia en XMS (R-08) |
| `tipoServicio`, `unidad` | código SIL | No (`unidad` por omisión `CONTENEDOR`) | Hasta 64 caracteres y con equivalencia si vienen |
| `prioridad`, `valorReferencial`, `refrigerada` | texto, número, booleano | No | `ALTA`, `MEDIA` o `BAJA`; valor entre 1 y 999999999.99 PEN |
| `reefer.temperatura` | texto con signo (`-0.5`) | No | Con `refrigerada` verdadera debe ser un número con hasta dos decimales dentro de NUMERIC(8,2) (`ort06.reefer.temperature.invalid`); sin refrigeración no se valida ni se envía como `temperatura` |
| `contenedores[].{tipoIso,cantidad,pesoKg,volumenM3}` | lista | Sí, al menos una línea | Cantidad entera > 0 de hasta 8 dígitos; peso y volumen > 0, declarados o estimables (R-05); el **estimado** (`peso_estimado × cantidad`, `volumen_nominal × cantidad`) debe caber en NUMERIC(12,2) y (8,2), si no se rechaza con el campo `contenedores[n]` (`ort06.cargo.weight.invalid`, `ort06.cargo.volume.invalid`) |
| `ubicaciones.{depositoTemporal,planta,terminal}` | código de lugar de MDM | Sí | Hasta 64 caracteres; proyectado y vigente en XMS (D-011). `depositoTemporal` (recojo del tramo 1) es el dato adicional del servicio de transporte de SIL y es **propuesta** (reemplaza a `depositoVacios`, G-022); `planta` es el lugar de llenado y `terminal`, el puerto con su institución portuaria |
| `citas.{retiroVacio,llenado,ingresoPuerto}` | `{inicio, fin?}` | Sí (con inicio) | `inicio` y `fin` con offset de zona obligatorio (`ort06.appointment.offset.required`); orden recojo en el depósito temporal (`retiroVacio`) < llenado < ingreso a puerto ≤ `citas.cutOff` (R-06) |
| `expediente`, `booking`, `notas` | texto | No | Largos del PDF (100, 100, 500) |
| `maritimo`, `reefer` | objetos | No | Van a «Datos adicionales» (R-10); `maritimo.etd`, como las citas, con offset de zona obligatorio |
| `motivoAnulacion` | texto | No (solo anulación) | Hasta 500 caracteres; viaja en `notas` del mensaje «C» |

Además del `data`, del evento salen `orderId`, `version`, `erpCodigo` (SP-XMS-01) y el localizador. El `erpCodigo` es la **clave** de la orden en LOGAWARE: obligatorio y de hasta 20 caracteres; XMS no lo deriva ni le agrega prefijo de sociedad (TN-XMS-02 sigue abierta).

## 2. Salida: de la orden a ORT-06

`POST /api/TransportOrder/TransportOrder-06`, JSON, un `cabecera[]` por orden. Los nombres de campo son los del PDF v3; una prueba comprueba que ninguno enviado falta en el «Ejemplo de solicitud» y otra, que el cuerpo cumple los obligatorios, largos y formatos de la tabla.

| Dato de ORT-06 | De dónde sale | Regla |
| :--- | :--- | :--- |
| `erpCodigo` | `erpCodigo` del evento | R-01: reenviar actualiza, un código nuevo crea |
| `clienteDctoIdentidadNumero` | Documento mapeado del cliente en la tabla de XMS (también en la anulación) | R-09, [D-061](../../DECISIONS.md#decisiones-locales) |
| `dctoReferenciaA`, `dctoReferenciaB` | `expediente` y `booking` (mayúsculas, sin controles) | F-004 y F-005 del seguimiento v0.2 (D-052); ver discrepancia 1 |
| `transportistaDctoIdentidadNumero` | Documento mapeado del transportista, si SIL lo informa | F-003, [D-061](../../DECISIONS.md#decisiones-locales), **propuesta** a SIL (G-042) |
| `ftlltl`, `prioridadNombre`, `valor` | Valores por omisión `L`, `BAJA` y 1 PEN si SIL no trae el dato | F-008 (v0.2: LTL por defecto), R-16, **propuesta** |
| `temperatura` | `reefer.temperatura` como número, solo con carga refrigerada y temperatura válida | F-096, **por confirmar** con LogAware (G-025) |
| `presupuesto` (objeto) | Vacío por omisión: el seguimiento no indica ningún valor a enviar; lo configurado en `Xms:Adapters:LGW-ORT-06:Budget` viaja tal cual | F-097, F-028 a F-036; G-025 |
| `tipoCarga*`, `categoriaCarga*`, `tipoServicioNombre`, `centroCostoCodigo` | Tablas de equivalencia de XMS | R-08, R-13 |
| `aireAcondicionado` | `refrigerada` (solo se envía si es verdadero) | M-50 |
| `puntoaPunto`, `entregaTotalUnViaje` | `false` (dos recojos y dos entregas) y valor configurable (`false`, F-023 de la v0.2) | M-49, **propuesta**; G-027 |
| `fechaInicioReq`, `fechaFinReq` | Inicio de la cita de retiro y fin de la ventana de ingreso a puerto | M-27, M-53, **propuesta** |
| `contacto*` de la cabecera | `cliente.contacto` | R-11 |
| `notas` | `notas` (alta) o `motivoAnulacion` (anulación) | M-44, B-12 **propuesta** |
| `carga[]`, `plan[].cargas[]` | Los contenedores manifestados en la OTR: una línea por tipo y clase de contenedor, «Contenedor {ISO}», **sin «Lleno» ni «Vacío»**; la misma carga en la cabecera y en cada tramo. `carga[].dctoRef` lleva el booking (se omite si pasa de 20 caracteres) | R-04 (desactualizada, G-023), F-043 a F-046, F-044 |
| `recojo[]`, `entrega[]`, `plan[]` | Plantilla de embarque de contenedores (`ExportFclTemplate`): `recojo[]` = depósito temporal y lugar de llenado; `entrega[]` = lugar de llenado y puerto con su institución portuaria; `plan[1]` = depósito temporal → lugar de llenado y `plan[2]` = lugar de llenado → puerto | R-03, D-052 |
| Nombre, dirección y UBIGEO de cada lugar | Proyección de MDM en XMS, **sin modificar** | R-07, CA-XMS-007 |
| Código de lugar, latitud y longitud | El código no se envía («No soportado», F-054, F-065); latitud y longitud viajan como `0.0` (F-057, F-058, F-068, F-069) | Seguimiento v0.2 |
| Ventanas | Hora de Lima sin zona: `YYYY-MM-DDTHH:MM` (recojo, entrega y recojo del plan) o `...:SS` (cabecera y entrega del plan); sin fin, inicio + tolerancia (60 min) | R-06 |
| `datosAdicionales` | `dato01` a `dato17` | R-10, **propuesta** (ver abajo) |
| `evento` | `C` solo en la anulación | F-027 |

**No se envía** (decisión del Excel o fuera de la Fase 1): contrato del cliente, encargado, presupuesto de venta y compra y clasificación de activo (M-09, M-45, M-58, M-59); **`paquetes[]`** hasta que SIL capture contenedores individuales (G-024; una prueba deja la omisión explícita); el código de cada lugar y los contactos por lugar («No soportado» sin valor por defecto); número de contenedor, sigla, serie y precintos (RN-ORT-03, M-40, M-41); contactos por lugar (M-52, sin dato en la propuesta de SIL); sociedad y centro de beneficio (B-05, sin campo destino); adjuntos por ORT-07 (R-12, fuera de alcance del PRD).

**Posiciones de «Datos adicionales»** (propuesta, B-01): 01 naviera · 02 nave · 03 viaje · 04 ETD · 05 cut-off · 06 POL · 07 POD · 08 N.° de cita del depósito · 09 N.° de cita de puerto · 10 temperatura · 11 ventilación · 12 cold treatment · 13 SENASA · 14 fumigación · 15 gasificación · 16 carta de temperatura · 17 peso estimado («Sí» cuando algún peso salió de la tabla). Fechas en hora de Lima; Sí/No normalizados; textos en mayúsculas donde corresponde.

## 3. Llamadas de apoyo (propuesta hasta el Swagger)

| Llamada | Código | Lo que asume el adaptador |
| :--- | :--- | :--- |
| Inicio de sesión | `LGW-LO-01` | `POST /api/Login/Login-01` con `{usuario, clave}`; responde `{token}` y, opcional, `{expiraEn}` en segundos. El token dura 20 minutos y no se renueva solo (F-001) |
| Comprobación del cliente | `LGW-CLI-01` | `POST /api/Customer/Customer-01` con `{numeroIdentificacion}` = documento **mapeado** del cliente (D-061); éxito = existe; 404 o rechazo = no existe; el resto, falla técnica. Caché `CustomerCacheTtl` (1 día) solo de los que existen |
| Comprobación del transportista | `LGW-PRO-01` | `POST /api/Provider/Provider-01` (`Endpoints:Carrier`, ruta **propuesta** hasta el Swagger, G-043) con `{numeroIdentificacion}` = documento mapeado del transportista; mismas reglas que CLI-01 y caché `CarrierCacheTtl` (1 día). Solo si la orden trae transportista |
| Orden de transporte | `LGW-ORT-06` | Responde `{resultado, numero, errores[]}`; `numero` es el n.° de ORT (STRING 10, B-15); sin `numero` se acepta, se publica y se alerta |
| Token en la llamada | — | Cabecera `Authorization: Bearer` por omisión; campo `token` del cuerpo si se configura (`TokenPlacement`): el PDF lo lista como campo y no aclara |

## 4. Clasificación de las respuestas (B-08)

LOGAWARE responde textos y no entrega catálogo de códigos. La clasificación es un **punto de ajuste explícito**: `LogawareReplyReader` decide por código HTTP y `LogawareErrorCatalog` refina por texto; las reglas propias de ORT-06 están en `Ort06ErrorRules`. Regla de cierre: **ante la duda, falla técnica**.

| Respuesta | Tratamiento | Qué pasa con la orden |
| :--- | :--- | :--- |
| 2xx con `resultado` verdadero y sin errores | Éxito | `aceptada`, con el n.° de ORT |
| 400, 409 o 422; o 2xx con `resultado` falso o con errores | Rechazo de negocio | `rechazada` con los errores; no se reintenta |
| Texto «planificad…» | Rechazo de negocio con código `lgw.ort06.already_planned` | `rechazada`; sin tarea (D-019 de SIL) |
| 401, o texto de token inválido o vencido | Autenticación | Se vuelve a autenticar **una sola vez** y se repite con el mismo `erpCodigo`; si persiste, falla técnica |
| 403, 404, 408, 429, 5xx, plazo agotado, corte de red, inicio de sesión rechazado | Indisponibilidad (infraestructura) | Alimenta el circuit breaker; no cuenta contra el techo de la orden (D-008). Un **429** además pausa el límite de llamadas (ver abajo) |
| Cualquier otra cosa, o un cuerpo que no es JSON | Sin clasificar | Reintento en sitio (3) y DLQ |

### 4.0 Límite de llamadas y `Retry-After` (propuesta, [D-033](../../DECISIONS.md#decisiones-locales))

XMS limita sus llamadas a LOGAWARE (LO-01, CLI-01 y PRO-01 sin caché, y ORT-06) con un cubo de fichas por adaptador: `RateLimit:PermitsPerSecond`, `Burst`, `MaxWait`, `DefaultPause` y `MaxPause`. **LogAware no ha informado ningún límite** (SP-XMS-10): los valores por omisión son un **valor propuesto, por confirmar con LogAware**, no un dato del tercero.

| Situación | Tratamiento |
| :--- | :--- |
| Se excede el límite | La llamada **espera su turno** (no falla; se conserva el orden por orden) |
| La espera pasaría de `MaxWait` | Falla como indisponibilidad transitoria: reintento en sitio (D-008), **sin contar para el circuit breaker**. El plazo del manejador (`Messaging:Kafka:HandlerTimeout`) es explícito y mayor que el menor entre el tope de la orden (`OrderTimeout`) y (`MaxWait` + `CallTimeout`) × llamadas por orden, más un margen: el host lo exige al arrancar ([D-034](../../DECISIONS.md#decisiones-locales), [D-035](../../DECISIONS.md#decisiones-locales)) |
| 429 con `Retry-After` en segundos o fecha HTTP | Todos los llamadores esperan ese tiempo (tope `MaxPause`); se reanuda sin ráfaga |
| 429 sin `Retry-After` o con un valor que no se entiende | Pausa `DefaultPause` |

**Pendiente de LogAware:** el límite real por API o global, si responde 429 y si envía `Retry-After` y en qué forma.

### 4.1 Cuerpo del rechazo que vuelve a SIL (propuesta a SIL)

Todo rechazo —de XMS o de LOGAWARE— se publica como acuse `xms.tms-order.rejected` de ADR-0304 ([D-057](../../DECISIONS.md#decisiones-locales), [AsyncAPI](./asyncapi-acuse-tms-xms-001.yaml)): `reasonCode` es el código del primer error y `reason` reúne **todos** los motivos en una línea («código: mensaje (campo)», separados por «; »). Desde la 0.8.0 ya no viajan `origin` ni `errors[]` (D-031 queda sustituida en el cuerpo); el origen se lee del código (`ort06.*` de XMS, `lgw.*` de LOGAWARE).

| Campo | Tipo | Siempre | Contenido |
| :--- | :--- | :--- | :--- |
| `orderId`, `version`, `transactionId`, `erpCodigo`, `occurredAt` | texto, entero, texto, texto, fecha-hora UTC | `erpCodigo` solo si SIL lo conoce | Los de la orden rechazada |
| `reasonCode` | texto | Sí | Código del primer error (compatibilidad hacia atrás) |
| `reason` | texto | Sí | Los motivos de todos los errores unidos con «; » (compatibilidad hacia atrás) |
| `origin` | texto cerrado | Sí | `xms-validation`: regla propia de XMS, sin consultar nada. `xms-homologation`: falta una equivalencia o un lugar, o el valor homologado no cabe en ORT-06. `provider`: rechazó LOGAWARE (ORT-06, `ort06.customer.not_found` de CLI-01 u `ort06.carrier.not_found` de PRO-01: el tercero mapeado no existe en el TMS) |
| `errors[]` | lista de objetos | Sí, con al menos un elemento | `code` (texto), `field` (opcional: se omite si el error no es de un solo dato; por ejemplo `cliente`, `centroCosto`, `ubicaciones.planta`) y `message` (sin PII ni secretos) |

La validación y la homologación reúnen **todos** los errores de la orden, no solo el primero. En un rechazo de LOGAWARE, cada elemento de `errores[]` de ORT-06 pasa a un elemento de `errors[]` con el código de la clasificación (`lgw.rejected` o el de `Ort06ErrorRules`), hasta 50 elementos de 480 caracteres como máximo; ningún tipo de LOGAWARE sale del adaptador. La homologación solo comprueba la longitud de los valores homologados cuando ya no falta ninguna equivalencia.

### 4.2 Errores de validación de borde ([D-038](../../DECISIONS.md#decisiones-locales))

Todos son `origin = xms-validation`, con `field` cuando el error es de un solo dato, y **ningún mensaje repite el valor recibido**: los valores de SIL que se citan (equivalencia o lugar sin proyectar) se recortan a 64 caracteres, de modo que un rechazo nunca supera el tamaño publicable.

| Código | Cuándo | `field` (ejemplo) |
| :--- | :--- | :--- |
| `ort06.appointment.offset.required` | Una cita (`citas.*.inicio`, `citas.*.fin`, `citas.cutOff`, `maritimo.etd`) viene sin offset de zona o solo con fecha | `citas.cutOff` |
| `ort06.data.unreadable` | `data` ausente o con otra forma; una cita que no es texto o no es un instante | — |
| `ort06.field.length` | Un código de SIL (`tipoCarga`, `categoriaCarga`, `centroCosto`, `tipoServicio`, `unidad`, `ubicaciones.*`) pasa de 64 caracteres, o un texto pasa del largo del PDF | `tipoCarga` |
| `ort06.cargo.weight.invalid`, `ort06.cargo.volume.invalid` | El peso o el volumen, declarado o **estimado** por cantidad, no cabe en NUMERIC(12,2) o (8,2) | `contenedores[1]` |

**Pendiente de decisión del propietario:** el texto libre que devuelve LOGAWARE en un rechazo (§4.1) se reenvía tal cual; el enmascarado de datos personales de ese texto no forma parte de este cambio.

## 5. Discrepancias del Excel y cómo las resuelve el código

| # | Discrepancia | Resolución (propuesta) |
| :--- | :--- | :--- |
| 1 | F-004 y F-005 describen `dctoReferenciaA` como expediente y `B` como booking; la matriz (M-02, M-03) y el resumen decían lo contrario | **Cambia en la v0.7.0:** el seguimiento v0.2 fija **expediente en `A` y booking en `B`** (D-052); hasta la 0.6.0 el código enviaba el booking en `A` |
| 2 | F-058: la tabla repite `localRecojoLatitud` para la longitud; el ejemplo usa `ortRECLocalLongitud` | Se envía `ortRECLocalLongitud` (el nombre del ejemplo); una sola constante lo define (B-16) |
| 3 | F-073: el correo de la entrega mide 20 caracteres (probable error del PDF) | No aplica: la propuesta no envía contactos por lugar |
| 4 | `tipoCargaCodigoERP` dice «Nombre» en su descripción | Se envía el código en `tipoCargaCodigoERP` y el nombre en `tipoCargaNombre` |
| 5 | El PDF documenta solo `dato01`, `dato02` y `dato20` | Se usan `dato01` a `dato17`; hay que confirmar que existen `dato03` a `dato19` (B-16) |
| 6 | `fragil` es STRING(5) en la tabla y booleano en el ejemplo | No se envía (opcional; `paquetes[]` completo se omite, G-024) |
| 7 | F-022: el seguimiento dice `puntoaPunto` «True por defecto», pero la ORT lleva dos recojos y dos entregas | Se envía `false` (la definición de LogAware es «un solo recojo y una sola entrega»); pendiente de decidir con el propietario (G-027) |
| 8 | F-047 y F-048: «enviaremos por ahora 1» de peso y volumen; el código estima por tipo ISO (R-05) | Se conserva la estimación hasta decidirlo (G-027) |
| 9 | F-017 «CeBe-SIL» por defecto, F-015 prioridad «MEDIA», F-008 `ftlltl` «F por defecto» y F-024 `fechaInicioReq` «fecha y hora de llenado» | Se conservan la homologación del centro de costo de SIL, la prioridad por omisión `BAJA`, `ftlltl` = `L` y el inicio del retiro del vacío hasta decidirlo (G-027) |
| 10 | F-002 y F-003 (columna MDM): cliente y transportista deben mapearse entre SIL y el TMS | **Cambia en la v0.9.0:** el mapeo es de XMS, una tabla propia por adaptador y sistema externo, con llave código SIL y respaldo por RUC, y el destino se comprueba en LOGAWARE (CLI-01, PRO-01) antes de enviar ([D-061](../../DECISIONS.md#decisiones-locales)) |
| 11 | F-067: la planta de llenado se digita en SIL | `fillingPlace` llega como código de MDM; un lugar sin proyectar se rechaza con `ort06.location.missing` (G-045) |
| 12 | F-043: el nombre de la carga es «CONTENEDOR 20' FCL» | Se envía «Contenedor {ISO}» hasta fijar un formato (G-047) |
| 13 | F-052: `carga[].notas` confirmado | No se envía: `ServiceOrderSent` no trae el dato (G-048) |
| 14 | F-093 a F-095: `datosAdicionales` «No soportado» | Se envían `dato01` a `dato17` (R-10, propuesta) hasta que LogAware confirme (G-049) |
| 15 | F-097: moneda `PEN` definida | `Budget` vacío por omisión no la envía; se configura en `Budget:CurrencyCode` (G-025) |

## 6. Entrada desde `ServiceOrderSent` de SIL (D-055, D-056)

SIL publica EV-06 `ServiceOrderSent` en `sil.job.event` (`ce_type` `sil.job.service-order-sent`, AsyncAPI `asyncapi-expediente-sil-001.yaml` 0.8.0 de `unimar-scm`). `ServiceOrderSentReader` lee la foto con lector tolerante y la lleva al modelo interno de la sección 1; lo que la foto no trae lo completa con los valores por omisión de [D-056](../../DECISIONS.md#decisiones-locales) (propuesta). La prueba `ServiceOrderSentReaderTest` recorre esta tabla con el ejemplo del AsyncAPI 0.8.0 de SIL como fixture.

| Dato del modelo interno | Origen en `ServiceOrderSent` | Si falta |
| :--- | :--- | :--- |
| Identidad de la orden (`orderId`) | `sentOrder.id` | Mensaje permanente: DLQ con acuse `failed` |
| Versión comparable | `sentRequest.version × 1 000 000 + dispatch.sequence` (D-055) | Mensaje permanente |
| `erpCodigo` (Número ERP) | `sentOrder.code` | Rechazo `ort06.erp.missing`; más de 20 caracteres, `ort06.erp.length` |
| Sistema destino | `dispatch.targetSystem.{code, mdmReferenceId}`; solo `LOGAWARE_TMS` entra a `LGW-ORT-06` | Sin `dispatch` u otro sistema: se ignora y se confirma |
| `tipoOperacion` | `job.operationType` | Rechazo `ort06.operation.unsupported` |
| `expediente` | `job.code` | No viaja |
| `booking` | `job.bookingNumber` | No viaja |
| `cliente.codigo` | `job.customer.code` (**propuesta a SIL**, G-042; el ejemplo del AsyncAPI ya lo trae) | Se usa el RUC |
| `cliente.ruc` | `job.customer.taxIdentifier.number` si `type` es `PE-RUC` | Sin código ni RUC: `ort06.field.required` en `cliente`. Ambos se traducen con la tabla de mapeo ([D-061](../../DECISIONS.md#decisiones-locales)) |
| `cliente.contacto` | — (no está en la foto) | No viaja (opcional en ORT-06) |
| `transportista.{codigo,ruc}` | `sentOrder.transport.carrier.{code, taxIdentifier}` (**propuesta a SIL**, G-042; `job.carrier` es la naviera) | No viaja `transportistaDctoIdentidadNumero`; presente sin código ni PE-RUC: `ort06.field.required` |
| `tipoCarga` | `REFRIGERADA` si algún grupo vigente es reefer (tipo que empieza por `R`), si no `SECA` | — |
| `categoriaCarga` | `job.containerGroups[primero vigente].productType.code` | Rechazo `ort06.field.required` |
| `tipoServicio` | `job.operationType` | — |
| `unidad` | `sentOrder.service.unitCode` | `CONTENEDOR` |
| `centroCosto` | `job.site.code` | Rechazo `ort06.field.required` |
| `prioridad`, `valorReferencial` | — | `Defaults:Priority` y `Defaults:CargoValue` (D-016) |
| `refrigerada` | Algún grupo vigente reefer | `false` |
| `contenedores[]` | Grupos con `status` `CURRENT`: `tipoIso` = `containerSize.code` + `containerType.code` (`40` + `RH` → `40RH`), `cantidad` = `containerCount` | Sin grupos: `ort06.cargo.missing` |
| `contenedores[].pesoKg`, `volumenM3` | — | Estimación por tipo de R-05 (`ContainerSpecs`) |
| `ubicaciones.depositoTemporal` | `sentOrder.transport.emptyContainerDepotAddress.code`; sin dirección, `emptyContainerDepot.code` | Rechazo `ort06.field.required` |
| `ubicaciones.planta` | `sentOrder.transport.fillingPlace.code` | Rechazo `ort06.field.required` |
| `ubicaciones.terminal` | `job.portInstitution.code`; sin institución, `job.portOfLoading.code` | Rechazo `ort06.field.required` |
| `citas.llenado` | `sentOrder.transport.fillingAt` | Rechazo `ort06.field.required` |
| `citas.retiroVacio` | — | Llenado − `Defaults:EmptyPickupLead` (4 h) |
| `citas.ingresoPuerto` | — | Llenado + `Defaults:PortEntryLead` (6 h), sin pasar del cut-off |
| `citas.cutOff` | `job.cutOff` | Sin tope |
| `notas` | `sentOrder.transport.observations` y `job.observations`, unidas por « · » | No viaja |
| `maritimo.{naviera, nave, viaje, etd, pol, pod}` | `job.carrier.name`, `job.vessel.name`, `job.voyage.number`, `job.sailing`, `job.portOfLoading.code`, `job.portOfDischarge.code` | No viaja |
| `reefer.temperatura` | — | No viaja |
| `reefer.cartaTemperatura` | Un documento `TEMPERATURE_LETTER` vigente en `job.documents` | `false` |

La **anulación** ya no llega por evento: SIL llama a `POST /api/v1/tms/order-cancellations` ([D-058](../../DECISIONS.md#decisiones-locales), [contrato OpenAPI](./openapi-anulacion-tms-xms-001.yaml)), y el documento del mensaje «C» es el del cliente mapeado ([D-061](../../DECISIONS.md#decisiones-locales)) a partir del envío que XMS registró al recibir el `ServiceOrderSent`.

## Verificación de este documento

`validate-docs`, `validate-ubicacion-artefactos`, `validate-cadena-artefactos` y markdownlint; enlaces relativos resueltos. Cada fila de la sección 2 corresponde a código con prueba en la [matriz RF → CA → prueba](./matriz-rf-ca-prueba-xms-001.es.md).

## Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Borrador inicial: entrada propuesta a SIL, salida a ORT-06 por campo, llamadas de apoyo, clasificación de respuestas y discrepancias del Excel |
| 0.2.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Cuerpo del rechazo a SIL con `origin` y `errors[]` (propuesta a SIL, D-031) |
| 0.3.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Límite de llamadas y `Retry-After` (D-033): valor propuesto, por confirmar con LogAware |
| 0.4.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | La espera agotada del limitador cabe en el plazo del manejador, que el host valida al arrancar (D-034) |
| 0.5.0 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Una orden hace hasta 4 llamadas y tiene un tope de tiempo total (`OrderTimeout`, D-035): el plazo del manejador cubre el menor entre el tope y las llamadas de la orden |
| 0.6.0 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Citas con offset de zona obligatorio, topes de 64 a los códigos de SIL, peso y volumen estimados acotados y los errores nuevos de validación de borde (D-038) |
| 0.9.0 | 2026-12-10 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Mapeo de cliente y transportista en XMS ([D-061](../../DECISIONS.md#decisiones-locales)): tablas `[xms_lgw_ort06].[Sil_Logaware_Clientes]` y `[Sil_Logaware_Transportistas]` con llave código SIL y respaldo RUC, propuesta a SIL de `job.customer.code` y `sentOrder.transport.carrier`, comprobación por CLI-01 y PRO-01 (`LGW-PRO-01`, `ort06.carrier.not_found`) y discrepancias 10 a 15 del análisis frente a las hojas 3 y 6 |
| 0.8.0 | 2026-12-01 | aarroyo, con Claude | Entrada desde `ServiceOrderSent` de SIL con su tabla de verdad y valores por omisión (D-055, D-056); la sección 1 queda como modelo interno; anulación síncrona (D-058) |
| 0.7.0 | 2026-11-23 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Alineado con la v0.2 de la interfaz (D-052, propuesta): dos tramos siempre (depósito temporal → lugar de llenado → puerto con su institución portuaria), carga sin «Lleno»/«Vacío», selección de la plantilla con `Unimar.Shells.Net.Factory`, `depositoTemporal` y `transportista.documento` como propuestas a SIL, `presupuesto` como objeto, `temperatura`, `carga[].dctoRef`, `paquetes[]` omitido y `dctoReferenciaA` = expediente |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

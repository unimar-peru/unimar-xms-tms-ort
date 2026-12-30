# Contrato de `LGW-ORT-06`: lo que entra de SIL y lo que sale a ORT-06

> **Artefacto:** Contrato del adaptador (documento de diseño)
> **Identificador:** `CTR-XMS-001`
> **Fase:** 2 — Diseño y Arquitectura
> **Alcance:** local
> **Estado:** Borrador (propuesta)
> **Versión:** 0.20.0
> **Plantilla canónica:** sin plantilla canónica
> **Deriva de:** [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md), [Blueprint](./blueprint-xms-001.es.md) §6.5, el Excel de integración de LOGAWARE (PDF v3, ORT-06) y, desde la 0.10.0, el **Swagger** de LOGAWARE (`https://unimar.logaware.net/test-api/swagger/v1/swagger.json`) y las pruebas en vivo contra el entorno de pruebas UNITST (de solo lectura el 2026-12-18; altas de prueba el 2026-12-22)

---

## Resumen ejecutivo

El Blueprint dejó pendiente el contrato campo a campo («bloqueado por el Swagger»). Este documento lo fija **tal como está construido** y marca **propuesta** todo lo que ni el PDF v3 ni SIL confirman. Tiene tres partes: lo que XMS **exige** de `data` en los eventos de SIL, cómo cada dato **llega** a ORT-06, y las **discrepancias** del Excel que el código resuelve de una forma declarada. La versión 0.7.0 lo alinea con la **v0.2 de la interfaz** (hoja «3. Estructura ORT-06» con el seguimiento de UNILOG y el «Ejemplo de solicitud» actualizado) y con las reglas de negocio de los tramos y de la carga ([D-052](../../DECISIONS.md#decisiones-locales), propuesta).

**Dos tramos, siempre.** SIL no define planes: XMS arma el **tramo 1** (recojo en el **depósito temporal**, entrega en el **lugar de llenado**) y el **tramo 2** (recojo en el lugar de llenado, entrega en el **puerto de embarque con su institución portuaria**). La **carga** son los contenedores a mover manifestados en la OTR: una línea por tipo y clase de contenedor en cada tramo. El tramo 1 los lleva vacíos («Contenedor {ISO} Vacio») y el tramo 2, llenos («Contenedor {ISO} Lleno»); `cargas[]` de la orden es la **suma por nombre** de lo repartido en los tramos, porque LOGAWARE rechaza la orden si no cuadra ([D-069](../../DECISIONS.md#decisiones-locales), discrepancia 20). La plantilla de tramos la elige `Unimar.Shells.Net.Factory` por el modelo homologado de la orden; hoy solo `EXPO` con contenedores tiene plantilla.

**Contrato real (0.10.0).** Donde el PDF v3 y el Swagger discrepan, **manda el Swagger**, contrastado con la prueba en vivo: ORT-06 recibe una **orden plana** (sin `{"cabecera": [...]}`) con las listas `cargas`, `localRecojos`, `lugarEntregas` y `planes`; el inicio de sesión es un `PUT` a otro host; CLI-01 y PRO-01 son `GET`; y toda API responde con el sobre `{"errors", "data", "isSuccess"}`. El extracto literal del esquema de ORT-06 viaja en el simulador (`Samples/swagger-test-api-ort06.json`) y es el contrato ejecutable de las pruebas. Lo que el Swagger no aclara queda como **pregunta abierta a LOGAWARE** (sección 3.1), nunca inventado.

Todo el contrato vive en el adaptador (ACL): el formato de ORT-06 no sale de `Unimar.Xms.Adapters.Lgw.Ort06` y el núcleo no contiene ningún tipo de LOGAWARE ([D-006](../../DECISIONS.md#decisiones-locales), [D-016](../../DECISIONS.md#decisiones-locales)).

## 1. Entrada: `data` del evento de SIL (propuesta a SIL)

> **Sustituida desde la 0.8.0** por la [sección 6](#6-entrada-desde-serviceordersent-de-sil-d-055-d-056): SIL publica `ServiceOrderSent` y la forma de abajo ya no llega de fuera. Se conserva porque es el **modelo interno** del adaptador (`Ort06OrderData`): el lector de la foto lo rellena y las reglas de validación, con sus nombres de campo, siguen siendo estas.

SIL fija el contenido de su evento; el Excel deja «Campo SIL» por identificar en toda la matriz (B-04). XMS **propone** esta forma (`SilOrderData`), con lector tolerante: ignora lo que no usa. Las citas son instantes **con zona obligatoria** (`Z` o `±hh:mm`, RFC 3339): un texto sin offset o solo con fecha se rechaza (`ort06.appointment.offset.required`, con el campo) y nunca se interpreta en la zona del servidor ([D-038](../../DECISIONS.md#decisiones-locales)); el adaptador las pasa a hora de Lima.

| Elemento de `data` | Tipo | Obligatorio | Se valida |
| :--- | :--- | :--- | :--- |
| `tipoOperacion` | texto | Sí | Con la clase de carga (hoy: hay `contenedores[]`) elige la plantilla de tramos. Solo `EXPO` con contenedores tiene plantilla (SP-XMS-08); otro tipo se rechaza **antes de consultar nada** con `ort06.operation.unsupported`, cuyo mensaje nombra el tipo (importación, carga suelta, bobinas y autos vendrán con su plantilla) |
| `transportista.{codigo,ruc}` | texto | No | F-003 ([D-061](../../DECISIONS.md#decisiones-locales)): código SIL o RUC del transportista terrestre, hasta 64 y 20 caracteres; con mapeo vigente en `[xms_lgw_ort06].[Sil_Logaware_Transportistas]` y el documento mapeado existente en LOGAWARE por PRO-01. Si viene sin código ni RUC, `ort06.field.required`. Sin él no se envía `transportistaDctoIdentidadNumero` |
| `cliente.{codigo,ruc}` | texto | Sí, uno de los dos | F-002 ([D-061](../../DECISIONS.md#decisiones-locales)): viaja el RUC de SIL. La fila en `[xms_lgw_ort06].[Sil_Logaware_Clientes]` es **opcional**: si hay una vigente por código o, sin ella, por RUC, manda la fila. Con código, sin fila y sin PE-RUC: `ort06.homologation.missing`. El documento que viaja, venga de la fila o de SIL, debe ser un RUC válido (R-09, `ort06.customer.ruc.invalid`) y existir en LOGAWARE por CLI-01 (`ort06.customer.not_found`) |
| `cliente.contacto.{nombre,correo,celular}` | texto | No | Largos del PDF; celular sin guiones |
| Correo de quien transfiere (`dispatch.senderEmail`) o de quien anula (`senderEmail` de la petición), fuera de `data` | texto | No | Toda alta y toda anulación necesitan **algún** correo de contacto válido: este, el de `cliente.contacto` o el de `DefaultContact`. Sin ninguno, `ort06.contact.mail.missing` (4.2) |
| `centroCosto` | código SIL | Sí | Hasta 64 caracteres (`ort06.field.length`) y con equivalencia en XMS (R-08) |
| `tipoCarga`, `categoriaCarga` | código SIL | Sí | El producto y su tipo de producto. Hasta 64 caracteres (`ort06.field.length`); la equivalencia en XMS es **opcional** y, sin ella, el código debe caber en 20 (`ort06.contract.length`) |
| `tipoCargaNombre`, `categoriaCargaNombre` | texto | No | Viajan solo sin equivalencia y si caben en 20 caracteres; si no, viaja el código como nombre |
| `tipoServicio`, `unidad` | código SIL | No (`unidad` por omisión `CONTENEDOR`) | Hasta 64 caracteres y con equivalencia si vienen |
| `prioridad`, `valorReferencial`, `refrigerada` | texto, número, booleano | No | `ALTA`, `MEDIA` o `BAJA`; valor entre 1 y 999999999.99 PEN |
| `reefer.temperatura` | texto con signo (`-0.5`) | No | Con `refrigerada` verdadera debe ser un número con hasta dos decimales dentro de NUMERIC(8,2) (`ort06.reefer.temperature.invalid`); sin refrigeración no se valida ni se envía como `temperatura` |
| `contenedores[].{tipoIso,cantidad,pesoKg,volumenM3}` | lista | Sí, al menos una línea | Cantidad entera > 0 de hasta 8 dígitos; peso y volumen > 0, declarados o estimables (R-05); el **estimado** (`peso_estimado × cantidad`, `volumen_nominal × cantidad`) y el peso de los vacíos (`EmptyWeightKg × cantidad`) deben caber en NUMERIC(12,2) y (8,2), si no se rechaza con el campo `contenedores[n]` (`ort06.cargo.weight.invalid`, `ort06.cargo.volume.invalid`) |
| `ubicaciones.{depositoTemporal,planta,terminal}` | código de lugar de MDM | Sí | Hasta 64 caracteres; proyectado y vigente en XMS (D-011). `depositoTemporal` (recojo del tramo 1) es el dato adicional del servicio de transporte de SIL y es **propuesta** (reemplaza a `depositoVacios`, G-022); `planta` es el lugar de llenado y `terminal`, el puerto con su institución portuaria |
| `ubicaciones.depositoTemporalNombre` | texto | No | Nombre del depósito de vacíos, solo si SIL trae una dirección elegida. Hasta 60 caracteres (`ort06.field.length`); no se recorta |
| `ubicaciones.{depositoTemporalDireccion,depositoTemporalUbigeo}` | texto | No | Dirección elegida del depósito, de la foto de SIL; van los dos o ninguno. Hasta 200 y 20 caracteres (`ort06.field.length`); no se recortan. Con ellos y el nombre, `depositoTemporal` no necesita estar proyectado |
| `tipoEmbarque` | código SIL | No | No se valida ni rechaza la orden |
| `citas.{retiroVacio,llenado,ingresoPuerto}` | `{inicio, fin?}` | Sí (con inicio) | `inicio` y `fin` con offset de zona obligatorio (`ort06.appointment.offset.required`); orden recojo en el depósito temporal (`retiroVacio`) < llenado < ingreso a puerto ≤ `citas.cutOff` (R-06) |
| `expediente`, `booking`, `notas` | texto | No | Largos del PDF (100, 100, 500) |
| `maritimo`, `reefer` | objetos | Solo `maritimo.pol` | Del puerto de embarque (`maritimo.pol`) sale la aduana: sin él, `ort06.field.required`. El resto es opcional y alimenta «Datos adicionales»: lo que falta viaja como texto vacío (R-10, sección 2); `maritimo.etd`, como las citas, con offset de zona obligatorio |
| `motivoAnulacion` | texto | No (solo anulación) | Hasta 500 caracteres; viaja en `notas` del mensaje «C», delante de las notas de la orden. SIL no lo envía hoy |

Además del `data`, del evento salen `orderId`, `version`, `erpCodigo` (SP-XMS-01) y el localizador. El `erpCodigo` es la **clave** de la orden en LOGAWARE: obligatorio y de hasta 20 caracteres; XMS no lo deriva ni le agrega prefijo de sociedad (TN-XMS-02 sigue abierta).

## 2. Salida: de la orden a ORT-06

`POST <BaseUrl>/api/TransportOrder/TransportOrder-06` (con `BaseUrl` = `https://…/test-api`, el prefijo se conserva), JSON, **una orden plana por llamada** (esquema `TransportOrderTransportOperationCriteriaModel` del Swagger, con `additionalProperties: false`). Los nombres de campo son los del Swagger; las pruebas comprueban que el cuerpo cumple el esquema (obligatorios, largos, tipos, mínimos y máximos, fechas) y que no lleva ningún nombre que el Swagger no declare. Los 11 obligatorios de la orden son `clienteDctoIdentidadNumero`, `ftlltl`, `valor`, `categoriaCargaCodigoERP`, `categoriaCargaNombre`, `tipoCargaCodigoERP`, `tipoCargaNombre`, `prioridadNombre`, `centroCostoCodigo`, `puntoaPunto` y `entregaTotalUnViaje`.

| Dato de ORT-06 | De dónde sale | Regla |
| :--- | :--- | :--- |
| `erpCodigo` | `erpCodigo` del evento | R-01: reenviar actualiza, un código nuevo crea |
| `clienteDctoIdentidadNumero` | RUC del cliente que envía SIL o, si tiene fila vigente en la tabla de XMS, el documento de la fila. La anulación usa la misma regla | R-09, [D-061](../../DECISIONS.md#decisiones-locales) |
| `dctoReferenciaA`, `dctoReferenciaB` | `expediente` y `booking` (mayúsculas, sin controles) | F-004 y F-005 del seguimiento v0.2 (D-052); ver discrepancia 1 |
| `transportistaDctoIdentidadNumero` | Documento mapeado del transportista, si SIL lo informa | F-003, [D-061](../../DECISIONS.md#decisiones-locales), **propuesta** a SIL (G-042) |
| `ftlltl` | Tipo de embarque de SIL (`tipoEmbarque`): `L` si su código está en `ConsolidatedShipmentTypes` (`LCL`, `LCL-LCL`, `CONS-TERRESTRE`, `CONS-AEREO`); cualquier otro, y el dato ausente, `F`. Un embarque mixto (`FCL-LCL`) va con `F`: el Excel reserva `L` para el que es todo consolidado | F-008 de la v0.2 |
| `prioridadNombre`, `valor` | Valores por omisión `MEDIA` y 1 PEN si SIL no trae el dato (hoy siempre) | F-015 de la v0.2; R-16 |
| `temperatura` | `reefer.temperatura` como número, solo con carga refrigerada y temperatura válida | F-096, **por confirmar** con LogAware (G-025) |
| `presupuesto` (**lista** de objetos en el Swagger) | Vacío por omisión: el seguimiento no indica ningún valor a enviar. Si se configura `Xms:Adapters:LGW-ORT-06:Budget`, viaja **un** elemento con `presupuestoMonedaAbreviatura` obligatoria y los ocho indicadores como **texto** (el Swagger no los declara booleanos; sus valores permitidos son pregunta abierta) | F-097, F-028 a F-036; G-025; Swagger `TransportOrderBudgetCriteriaModel` |
| `categoriaCargaCodigoERP`, `categoriaCargaNombre` | Tipo de producto de SIL (`categoriaCarga`) | F-010 a F-013. Ver «Producto y tipo de producto» (abajo) |
| `tipoCargaCodigoERP`, `tipoCargaNombre` | Producto de SIL (`tipoCarga`) | F-010 a F-013. Ver «Producto y tipo de producto» (abajo) |
| `tipoServicioNombre` | Tabla de equivalencia de XMS: el código del tipo de operación, `EXPO` | F-014 |
| `centroCostoCodigo` | Tabla de equivalencia de XMS | R-08, R-13; F-017 pide «CeBe-SIL» (G-027) |
| `aireAcondicionado` | `refrigerada` (solo se envía si es verdadero) | M-50 |
| `puntoaPunto`, `entregaTotalUnViaje` | `false` (dos recojos y dos entregas) y valor configurable (`false`, F-023 de la v0.2) | M-49, **propuesta**; G-027 |
| `fechaInicioReq`, `fechaFinReq` | Fecha y hora de **llenado** y fin de la ventana de ingreso a puerto. El inicio es posterior a la primera ventana de recojo (el retiro del vacío): ni el Swagger ni el simulador comparan las dos fechas; qué hace LOGAWARE está sin comprobar | F-024 de la v0.2; el fin, M-53, **propuesta** |
| `contactoMail` | El primer correo válido (formato de correo y hasta 60 caracteres) entre: `cliente.contacto.correo` (hoy `ServiceOrderSent` nunca lo trae), el de **quien transfiere la orden en SIL** (`dispatch.senderEmail`) o, en la anulación, el de **quien la anula** (`senderEmail` de la petición), y `Xms:Adapters:LGW-ORT-06:DefaultContact:Mail`. Sin ninguno, la orden se rechaza antes de llamar (`ort06.contact.mail.missing`); con `RequireContactMail` en `false`, viaja sin el campo | R-11; discrepancia 19 |
| `contactoNombre`, `contactoCelular` | `cliente.contacto`; si la orden no trae contacto, `DefaultContact:Name` y `DefaultContact:Mobile`, también cuando el correo es el de quien transfiere | R-11 |
| `notas` | `notas`. En la anulación, `motivoAnulacion` · `notas`; si juntos pasan de 500 caracteres, solo el motivo | M-44, B-12 **propuesta** |
| `cargas[]`, `planes[].cargas[]` | Los contenedores manifestados en la OTR, una línea por tipo y clase de contenedor (dos líneas del mismo tipo se suman en una). `planes[1].cargas[]` lleva «Contenedor {ISO} Vacio» (sin tilde: es el texto que LOGAWARE aceptó) y `planes[2].cargas[]`, «Contenedor {ISO} Lleno». `cargas[]` no se arma aparte: es la **suma por nombre** de cantidad, peso y volumen de los tramos. Pesos y volúmenes, en «Peso y volumen de la carga» (abajo). `cargas[].dctoRef` lleva el booking (se omite si pasa de 20 caracteres). El Swagger acota `cantidad` y `peso` a 999999.99 por línea (ver discrepancia de la sección 5) | R-04, F-043 a F-046; discrepancias 12 y 20 |
| `localRecojos[]`, `lugarEntregas[]`, `planes[]` | Plantilla de embarque de contenedores (`ExportFclTemplate`): `localRecojos[]` = depósito temporal y lugar de llenado; `lugarEntregas[]` = lugar de llenado y puerto con su institución portuaria; `planes[1]` = depósito temporal → lugar de llenado y `planes[2]` = lugar de llenado → puerto. La longitud del recojo es `localRecojoLongitud` (obligatoria; el ejemplo del PDF decía `ortRECLocalLongitud`, que LOGAWARE no lee) | R-03, D-052 |
| Nombre, dirección y UBIGEO de cada lugar | Proyección de MDM en XMS, **sin modificar**. Excepción: si SIL trae la dirección elegida del depósito, su nombre (en `localRecojos[]` y en `planes[1]`), su dirección y su UBIGEO salen de la foto de SIL, que también son datos de MDM. La dirección se escribe igual que en la proyección: «línea 1, distrito». La planta y el depósito sin dirección elegida se buscan por el id de MDM que envía SIL, porque dos empresas pueden usar el mismo código (sección 6.1) | R-07, CA-XMS-007; F-053 y F-075 de la v0.2 |
| `undCantidadNombre` | Tabla de equivalencia de XMS: `CNT` para los códigos de SIL `CONTENEDOR`, `CNT` y `CONTAINER` | F-045 |
| Código de lugar, latitud y longitud | El código no se envía («No soportado», F-054, F-065); latitud y longitud viajan como `0.0` (F-057, F-058, F-068, F-069) | Seguimiento v0.2 |
| Ventanas | Hora de Lima sin zona: `YYYY-MM-DDTHH:MM` (recojo, entrega y recojo del plan) o `...:SS` (cabecera y entrega del plan); sin fin, inicio + tolerancia (60 min) | R-06 |
| `datosAdicionales` | `dato01` a `dato17`, siempre los 17: el que la orden no trae viaja como texto vacío | R-10; ver «Datos adicionales» (abajo) |
| `evento` | `C` solo en la anulación, que lleva además **todos los campos del alta** | F-027; «Anulación» (abajo) |

**Producto y tipo de producto** (enmienda de [D-056](../../DECISIONS.md#decisiones-locales), punto 5). La categoría de carga es el tipo de producto que SIL eligió y el tipo de carga, el producto. LOGAWARE crea los que no conoce, admite 20 caracteres en código y nombre y rechaza un nombre que ya existe con otro código; por eso XMS nunca los trunca. Cada uno se resuelve así, en este orden:

| Caso | Qué viaja |
| :--- | :--- |
| Hay una equivalencia vigente en `xms_homologation.Equivalences` (`CargoCategory` o `CargoType`) | El código y el nombre de la fila. Si no caben, rechazo `ort06.contract.length` |
| Sin equivalencia, el código de SIL cabe en 20 | El código de SIL y su nombre; si el nombre falta o pasa de 20, el código también como nombre |
| Sin equivalencia, el código de SIL pasa de 20 | Nada: rechazo previo `ort06.contract.length`, que pide registrar una equivalencia |

SIL admite más largo que LOGAWARE: 30 (código) y 200 (nombre) en productos, y 20 y 200 en tipos de producto. En UNITST se aceptó el 2026-12-23 una orden con `REFRIGERADO` / «Refrigerado» y `PALTA-HASS` / «Palta Hass fresca».

**Peso y volumen de la carga** (R-05, [D-070](../../DECISIONS.md#decisiones-locales)). El **lleno** lleva el peso declarado en la orden o, si falta (hoy siempre: SIL no lo envía), `EstimatedWeightKg` × cantidad: es la carga máxima del tipo, **sin sumar la tara**. El **vacío** lleva `EmptyWeightKg` (la tara) × cantidad y, si el tipo no la tiene configurada, el mismo peso que el lleno. El **volumen** es el mismo en los dos: el declarado o `NominalVolumeM3` × cantidad. Los valores por omisión están en `Xms:Adapters:LGW-ORT-06:ContainerSpecs`, por contenedor; los pesos los dio el área usuaria, salvo los marcados como supuesto (G-064):

| Tipo | Vacío (kg) | Lleno (kg) | Volumen (m³) | Supuesto por confirmar |
| :--- | ---: | ---: | ---: | :--- |
| `20DV` | 2300 | 28200 | 33.2 | — |
| `20GP` | 2300 | 28200 | 33.2 | Pesos iguales a los de `20DV` |
| `20HC` | 2500 | 28200 | 37.4 | Volumen por medidas internas estándar |
| `20RF`, `20RH` | 3100 | 27500 | 28.3 | — |
| `40DV` | 3800 | 28700 | 67.7 | — |
| `40GP` | 3800 | 28700 | 67.7 | Pesos iguales a los de `40DV` |
| `40HC` | 4000 | 28600 | 76.3 | — |
| `40RF`, `40RH` | 4800 | 29000 | 67.3 | — |

Un tipo sin ficha y sin peso ni volumen declarados se rechaza antes de llamar a LOGAWARE (`ort06.cargo.weight.missing`, `ort06.cargo.volume.missing`).

**No se envía** (decisión del Excel o fuera de la Fase 1): contrato del cliente, encargado, presupuesto de venta y compra y clasificación de activo (M-09, M-45, M-58, M-59); **`paquetes[]`** hasta que SIL capture contenedores individuales (G-024; una prueba deja la omisión explícita); el código de cada lugar y los contactos por lugar («No soportado» sin valor por defecto); número de contenedor, sigla, serie y precintos (RN-ORT-03, M-40, M-41); contactos por lugar (M-52, sin dato en la propuesta de SIL); sociedad y centro de beneficio (B-05, sin campo destino); adjuntos por ORT-07 (R-12, fuera de alcance del PRD).

**Anulación.** LOGAWARE pide la orden íntegra por la misma API con `evento` = `C` (UNITST, 2026-12-29: aceptó la «C» completa y devolvió el mismo `ortNumero`). XMS no guarda el cuerpo que envió: vuelve a homologar la foto del envío con las mismas reglas del alta, con las tablas, los lugares y la configuración **del momento de anular** (G-078). No se repiten la comprobación del cliente ni la del transportista en LOGAWARE, ni la coherencia de las citas: la orden ya se aceptó. Un rechazo previo de XMS no se guarda: corregida la causa, la misma petición sirve.

**Datos adicionales** (R-10). En altas, reenvíos y anulaciones viajan **siempre** los que lista `Xms:Adapters:LGW-ORT-06:AdditionalData`: los 17 que el área usuaria registró en el TMS, todos como texto. El que la orden no trae va vacío (`""`), por regla del área usuaria. UNITST aceptó el 2026-12-29 una orden con los 17, varios vacíos (ORT 2026120024). La aduana y el régimen nunca van vacíos: sin ellos se rechaza la orden.

| Posición | Dato | De dónde sale | Valores configurados | Sin valor configurado |
| :--- | :--- | :--- | :--- | :--- |
| `dato01` | Aduana | Puerto de embarque (`maritimo.pol`), en `CustomsOffices` | `PECLL` → `118`; `PEPAI` → `046` | Rechazo previo `ort06.customs.office.missing` |
| `dato02` | Régimen aduanero | Tipo de operación (`tipoOperacion`), en `CustomsRegimes` | `EXPO` → `40` | Rechazo previo `ort06.customs.regime.missing` |

La aduana depende del puerto y no de la sede: un expediente de una sede puede embarcar por el puerto de otra. Viaja como texto de tres dígitos, con sus ceros. Un lugar propio dentro de un puerto (`PECLL-DT01`) usa su entrada y, si no la tiene, la de su puerto (`PECLL`).

Las demás: 03 viaje · 04 ETD · 05 cut-off · 06 POL · 07 POD · 08 naviera · 09 nave · 10 temperatura · 11 ventilación · 12 cold treatment · 13 SENASA · 14 fumigación · 15 gasificación · 16 carta de temperatura · 17 peso estimado («Sí» cuando algún peso salió de la tabla; si no, «No»). SIL no envía hoy 10 a 15, que viajan vacíos. Siguen **definidas y apagadas** (propuesta) 18, N.° de cita del depósito, y 19, N.° de cita de puerto. Fechas en hora de Lima (`2026-12-04T00:00`); puertos como UN/LOCODE; Sí/No normalizados; textos en mayúsculas donde corresponde. Un dato que se envía y pasa de 200 caracteres rechaza la orden (`ort06.field.length`). Cómo añadir un puerto o activar otro dato: sección 2.2 del [runbook](../05-entrega/runbook-xms-lgw-ort06.es.md).

## 3. Llamadas de apoyo (contrato real: Swagger y prueba en vivo)

| Llamada | Código | Contrato |
| :--- | :--- | :--- |
| Inicio de sesión | `LGW-LO-01` | `PUT <LoginUrl>` (otro host que la API: `…/lms-mobile/api/LoginWebAPI`) con `{"UserName", "Password", "CompanyCode"}` en PascalCase; responde `{"Errors": [], "Token": "<JWT>", "UserName", "URLService", "Successful": true}`. Éxito solo con 2xx, `Successful` verdadero y `Token` no vacío. El token es un JWT de **30 minutos**: el vencimiento sale de su `exp` (sin validar la firma); si no se puede leer, la sesión se renueva a los `Session:RenewAfter` (15 min). `URLService` no se usa para enrutar: si difiere de `BaseUrl` solo se registra un aviso |
| Rechazo del inicio de sesión | `LGW-LO-01` | HTTP 400, 401 o 403, o 2xx con `Successful` distinto de verdadero: **rechazo de credenciales**. La cuenta de LOGAWARE se bloquea por intentos fallidos, así que XMS no vuelve a intentar durante `Session:RejectedLoginCooldown` (15 min, propuesta): las órdenes fallan como indisponibilidad sin salir a LOGAWARE y se registra un error (sin usuario ni compañía). Un 5xx o un plazo agotado no activan el enfriamiento |
| Comprobación del cliente | `LGW-CLI-01` | `GET <BaseUrl>/api/Client/Client-01` con el cuerpo `{"identificador": "<RUC>"}` = el documento del cliente que viaja, el de su fila o el RUC de SIL (D-061). Si no existe, la orden se rechaza y el motivo pide dar de alta al cliente: XMS no crea clientes en LOGAWARE; `data` es una **lista** (vacía si no existe; el Swagger la declara objeto y se toleran ambas). Existe solo si algún elemento tiene `identificador` igual al documento. Un rechazo de la consulta (400 o `isSuccess` falso) es error de protocolo; un 404 y el resto, indisponibilidad (ya no significan «no existe»). Caché `CustomerCacheTtl` (1 día) solo de los que existen |
| Comprobación del transportista | `LGW-PRO-01` | `GET <BaseUrl>/api/Supplier/Supplier-01` **sin cuerpo**: lista todos los proveedores (`proveedorGUID`, `numero`, `nombre`, `erpCodigo`, `identificador`, `propiedad`, `tipo`) y XMS filtra por `identificador`. Mismas reglas que CLI-01 y caché `CarrierCacheTtl` (1 día). Solo si la orden trae transportista. Cierra G-043 |
| Orden de transporte | `LGW-ORT-06` | El Swagger documenta `{"isSuccess": true}` (`Responses.SuccessResponse`), sin número de ORT, pero en UNITST (2026-12-22) la aceptación lo trae **en la raíz, como `ortNumero`**: `{"errors":[],"ortNumero":"2026120001","isSuccess":true}`. XMS lee ese campo y ningún otro, y lo publica como `externalReference` del acuse. Si falta, la orden se acepta igual y el acuse sale con ORT nula; si XMS tampoco lo conocía de un envío anterior, al cerrar la orden registra una advertencia, sube el contador `xms.orders.accepted_without_number` y salta una alerta informativa (discrepancia 21) |
| Token en la llamada | — | Solo cabecera `Authorization: Bearer` (el Swagger declara el esquema Bearer); el token en el cuerpo y la opción `TokenPlacement` se retiraron |

### 3.1 Preguntas abiertas a LOGAWARE (no se inventan)

| Pregunta | Qué hace XMS mientras tanto |
| :--- | :--- |
| Umbral del bloqueo de la cuenta y forma del rechazo de LO-01 | Enfriamiento de 15 min tras el primer rechazo; el simulador supone un 200 con `Successful` falso y bloqueo tras 3 fallos |
| ¿UAT y PRODUCCIÓN crean solos el tipo y la categoría de carga nuevos, como UNITST (2026-12-23), y traen ya productos con otros códigos? | Envía el producto y el tipo de producto de SIL; si LOGAWARE ya tiene alguno con otro código, se registra una equivalencia |
| ¿Devuelve `ortNumero` también al reenviar? En UNITST llegó en la raíz al aceptar un alta (2026-12-22) y, con el mismo número, al anular (2026-12-29); el Swagger no lo declara | Si un reenvío no lo repite, XMS conserva el número que ya conocía y no avisa, pero el acuse de ese envío sale con ORT nula |
| ¿Reconoce los lugares por nombre o por código? | Envía nombre, dirección y UBIGEO de MDM, sin código |
| Valores de `prioridadNombre`, de los indicadores del presupuesto y textos de error reales | `ALTA`/`MEDIA`/`BAJA`; presupuesto no viaja por omisión; las reglas de texto del catálogo siguen siendo propuesta |

## 4. Clasificación de las respuestas (B-08)

LOGAWARE responde textos y no entrega catálogo de códigos. La clasificación es un **punto de ajuste explícito**: `LogawareReplyReader` decide por código HTTP y `LogawareErrorCatalog` refina por texto; las reglas propias de ORT-06 están en `Ort06ErrorRules`. Regla de cierre: **ante la duda, falla técnica**.

| Respuesta | Tratamiento | Qué pasa con la orden |
| :--- | :--- | :--- |
| 2xx con un objeto con `isSuccess` verdadero | Éxito | `aceptada` (con el n.° de ORT si viene; si no, con ORT nula) |
| 400, 409 o 422; o 2xx con `isSuccess` falso | Rechazo de negocio con los mensajes de `errors` | `rechazada` con los errores; no se reintenta |
| 2xx sin `isSuccess` (por ejemplo, el sobre antiguo con `resultado`) | Sin clasificar (D-038) | Reintento en sitio |
| Texto «planificad…» | Rechazo de negocio con código `lgw.ort06.already_planned` | `rechazada`; sin tarea (D-019 de SIL) |
| 401, o texto de token inválido o vencido | Autenticación | Se vuelve a autenticar **una sola vez** y se repite con el mismo `erpCodigo`; si persiste, falla técnica |
| 403, 404, 408, 429, 5xx, plazo agotado, corte de red, inicio de sesión rechazado | Indisponibilidad (infraestructura) | Alimenta el circuit breaker; no cuenta contra el techo de la orden (D-008). Un **429** además cierra el cupo de llamadas (ver abajo) |
| Cualquier otra cosa, o un cuerpo que no es JSON | Sin clasificar | Reintento en sitio (3) y DLQ |

### 4.0 Límite de llamadas y `Retry-After` ([D-033](../../DECISIONS.md#decisiones-locales))

**LOGAWARE admite 60 llamadas por hora** (área usuaria, 2026-12-28). No consta si es por API o en total, así que XMS cuenta juntas LO-01, CLI-01, PRO-01 y ORT-06, reintentos incluidos: nunca más de `Quota:Limit` en ninguna ventana de `Quota:Window`.

| Situación | Tratamiento |
| :--- | :--- |
| Quedan menos de 5 llamadas (las que puede necesitar una orden) | La orden **espera sin entregarse al manejador** y sale sola cuando caben, en su orden. No gasta reintentos ni plazos, no abre el circuito y no va a la DLQ |
| Anulación síncrona | No espera: usa las llamadas libres y, sin ninguna, `503` al momento con `Retry-After` ([OpenAPI](./openapi-anulacion-tms-xms-001.yaml)) |
| 429 | Nadie llama durante `Retry-After` (tope, la ventana) o, sin él, `Quota:PauseWithoutRetryAfter` |
| Reinicio de XMS | La cuenta empieza en cero: esa hora se puede pasar de 60 |

Aparte, XMS evita las llamadas demasiado seguidas con un cubo de fichas por adaptador: `RateLimit:PermitsPerSecond`, `Burst`, `MaxWait`, `DefaultPause` y `MaxPause`. Sus valores por omisión son **propuesta** de XMS, no un dato del tercero.

| Situación | Tratamiento |
| :--- | :--- |
| Se excede el ritmo | La llamada **espera su turno** (no falla; se conserva el orden por orden) |
| La espera pasaría de `MaxWait` | Falla como indisponibilidad transitoria: reintento en sitio (D-008), **sin contar para el circuit breaker**. El plazo del manejador (`Messaging:Kafka:HandlerTimeout`) es explícito y mayor que el menor entre el tope de la orden (`OrderTimeout`) y (`MaxWait` + `CallTimeout`) × llamadas por orden, más un margen: el host lo exige al arrancar ([D-034](../../DECISIONS.md#decisiones-locales), [D-035](../../DECISIONS.md#decisiones-locales)) |
| 429 con `Retry-After` en segundos o fecha HTTP | Todos los llamadores esperan ese tiempo (tope `MaxPause`); se reanuda sin ráfaga |
| 429 sin `Retry-After` o con un valor que no se entiende | Pausa `DefaultPause` |

**Pendiente de LogAware:** si las 60 llamadas son por API o en total, qué responde al pasarse y si envía `Retry-After`.

### 4.1 Cuerpo del rechazo que vuelve a SIL (propuesta a SIL)

Todo rechazo —de XMS o de LOGAWARE— se publica como acuse `xms.tms-order.rejected` de ADR-0304 ([D-057](../../DECISIONS.md#decisiones-locales), [AsyncAPI](./asyncapi-acuse-tms-xms-001.yaml)): `reasonCode` es el código del primer error y `reason` reúne **todos** los motivos en una línea («código: mensaje (campo)», separados por «; »). Desde la 0.8.0 ya no viajan `origin` ni `errors[]` (D-031 queda sustituida en el cuerpo); el origen se lee del código (`ort06.*` de XMS, `lgw.*` de LOGAWARE).

| Campo | Tipo | Siempre | Contenido |
| :--- | :--- | :--- | :--- |
| `orderId`, `version`, `transactionId`, `erpCodigo`, `occurredAt` | texto, entero, texto, texto, fecha-hora UTC | `erpCodigo` solo si SIL lo conoce | Los de la orden rechazada |
| `reasonCode` | texto | Sí | Código del primer error (compatibilidad hacia atrás) |
| `reason` | texto | Sí | Los motivos de todos los errores unidos con «; » (compatibilidad hacia atrás) |
| `origin` | texto cerrado | Sí | `xms-validation`: regla propia de XMS, sin consultar nada. `xms-homologation`: falta una equivalencia o un lugar, o el valor homologado no cabe en ORT-06. `provider`: rechazó LOGAWARE (ORT-06, `ort06.customer.not_found` de CLI-01 u `ort06.carrier.not_found` de PRO-01: el tercero no existe en el TMS) |
| `errors[]` | lista de objetos | Sí, con al menos un elemento | `code` (texto), `field` (opcional: se omite si el error no es de un solo dato; por ejemplo `cliente`, `centroCosto`, `ubicaciones.planta`) y `message` (sin PII ni secretos) |

La validación y la homologación reúnen **todos** los errores de la orden, no solo el primero. En un rechazo de LOGAWARE, cada elemento de `errors[]` de ORT-06 pasa a un elemento de `errors[]` con el código de la clasificación (`lgw.rejected` o el de `Ort06ErrorRules`), hasta 50 elementos de 480 caracteres como máximo; ningún tipo de LOGAWARE sale del adaptador. La homologación solo comprueba la longitud de los valores homologados cuando ya no falta ninguna equivalencia; el código de producto o de tipo de producto que no cabe y no tiene equivalencia sale junto con las que faltan, porque se resuelve igual: registrándola.

### 4.2 Errores de validación de borde ([D-038](../../DECISIONS.md#decisiones-locales))

Todos son `origin = xms-validation`, con `field` cuando el error es de un solo dato, y **ningún mensaje repite el valor recibido**: los valores de SIL que se citan (equivalencia o lugar sin proyectar) se recortan a 64 caracteres, de modo que un rechazo nunca supera el tamaño publicable.

| Código | Cuándo | `field` (ejemplo) |
| :--- | :--- | :--- |
| `ort06.appointment.offset.required` | Una cita (`citas.*.inicio`, `citas.*.fin`, `citas.cutOff`, `maritimo.etd`) viene sin offset de zona o solo con fecha | `citas.cutOff` |
| `ort06.data.unreadable` | `data` ausente o con otra forma; una cita que no es texto o no es un instante | — |
| `ort06.field.length` | Un código de SIL (`tipoCarga`, `categoriaCarga`, `centroCosto`, `tipoServicio`, `unidad`, `ubicaciones.*`) pasa de 64 caracteres, o un texto pasa del largo del PDF | `tipoCarga` |
| `ort06.cargo.weight.invalid`, `ort06.cargo.volume.invalid` | El peso o el volumen, declarado o **estimado** por cantidad, o el peso de los contenedores vacíos por cantidad, no cabe en NUMERIC(12,2) o (8,2) | `contenedores[1]` |
| `ort06.customs.office.missing` | Se envía la aduana (`dato01`) y el puerto de embarque no tiene código en `CustomsOffices`; el mensaje nombra el puerto. Si falta el propio puerto, `ort06.field.required` | `maritimo.pol` |
| `ort06.customs.regime.missing` | Se envía el régimen (`dato02`) y el tipo de operación no tiene código en `CustomsRegimes`; el mensaje nombra el tipo. Un tipo sin plantilla de tramos no da este código, sino `ort06.operation.unsupported` | `tipoOperacion` |
| `ort06.contact.mail.missing` | Un alta o una anulación sin ningún correo de contacto válido: «El usuario que transfirió la orden no tiene un correo válido registrado.» o «El usuario que anula la orden…». No gasta llamadas. No se aplica con `RequireContactMail` en `false` | `contacto.correo` |

**Pendiente de decisión del propietario:** el texto libre que devuelve LOGAWARE en un rechazo (§4.1) se reenvía tal cual; el enmascarado de datos personales de ese texto no forma parte de este cambio.

## 5. Discrepancias del Excel y cómo las resuelve el código

| # | Discrepancia | Resolución (propuesta) |
| :--- | :--- | :--- |
| 1 | F-004 y F-005 describen `dctoReferenciaA` como expediente y `B` como booking; la matriz (M-02, M-03) y el resumen decían lo contrario | **Cambia en la v0.7.0:** el seguimiento v0.2 fija **expediente en `A` y booking en `B`** (D-052); hasta la 0.6.0 el código enviaba el booking en `A` |
| 2 | F-058: la tabla repite `localRecojoLatitud` para la longitud; el ejemplo usa `ortRECLocalLongitud` | **Cambia en la v0.10.0:** el Swagger la llama `localRecojoLongitud` y la exige; `ortRECLocalLongitud` no existe en el esquema (LOGAWARE la ignoraría y respondería 400 por falta de la longitud) |
| 3 | F-073: el correo de la entrega mide 20 caracteres (probable error del PDF) | No aplica: la propuesta no envía contactos por lugar |
| 4 | `tipoCargaCodigoERP` dice «Nombre» en su descripción | Se envía el código en `tipoCargaCodigoERP` y el nombre en `tipoCargaNombre` |
| 5 | El PDF documenta solo `dato01`, `dato02` y `dato20` | El Swagger declara `dato01` a `dato20`, textos de hasta 200 caracteres. **Cambia en la v0.12.0:** se envían solo `dato01` y `dato02`; `dato03` a `dato19` quedan definidos y apagados, y `dato20` no se usa. **v0.20.0:** se envían `dato01` a `dato17`, registrados en el TMS |
| 6 | `fragil` es STRING(5) en la tabla y booleano en el ejemplo | No se envía (opcional; `paquetes[]` completo se omite, G-024) |
| 7 | F-022: el seguimiento dice `puntoaPunto` «True por defecto», pero la ORT lleva dos recojos y dos entregas | Se envía `false` (la definición de LogAware es «un solo recojo y una sola entrega»); pendiente de decidir con el propietario (G-027) |
| 8 | F-047 y F-048: «enviaremos por ahora 1» de peso y volumen; el código estima por tipo ISO (R-05) | Se conserva la estimación hasta decidirlo (G-027); desde la v0.11.0, con los pesos de vacío y de lleno por tipo de la sección 2 |
| 9 | F-017 «CeBe-SIL» por defecto, F-015 prioridad «MEDIA», F-008 `ftlltl` «F por defecto» y F-024 `fechaInicioReq` «fecha y hora de llenado» | **Cambia en la v0.14.0:** se siguen F-008 (`F`), F-015 (`MEDIA`) y F-024 (llenado). Se conserva la homologación del centro de costo de SIL: el área usuaria confirmó el 2026-12-28 que en esta fase se usa solo `OPE`, en pruebas y en producción (G-027); lo cargan las filas oficiales de `Unimar.Xms.Migrator seed` |
| 10 | F-002 y F-003 (columna MDM): cliente y transportista deben mapearse entre SIL y el TMS | **Cambia en la v0.9.0:** el mapeo es de XMS, una tabla propia por adaptador y sistema externo, con llave código SIL y respaldo por RUC, y el destino se comprueba en LOGAWARE (CLI-01, PRO-01) antes de enviar ([D-061](../../DECISIONS.md#decisiones-locales)). **Cambia en la v0.16.0:** el mapeo del cliente es opcional y, sin él, viaja su RUC de SIL; el del transportista sigue siendo obligatorio |
| 11 | F-067: la planta de llenado se digita en SIL | `fillingPlace` llega como código de MDM; un lugar sin proyectar se rechaza con `ort06.location.missing` (G-045) |
| 12 | F-043: el nombre de la carga es «CONTENEDOR 20' FCL» | Se envía «Contenedor {ISO} Vacio» y «Contenedor {ISO} Lleno» hasta fijar un formato (G-047) |
| 13 | F-052: `cargas[].notas` confirmado | No se envía: `ServiceOrderSent` no trae el dato (G-048) |
| 14 | F-093 a F-095: `datosAdicionales` «No soportado» | **Cambia en la v0.12.0:** se envían solo la aduana (`dato01`) y el régimen (`dato02`), con los códigos de la configuración (sección 2). Hasta la 0.11.1 se enviaban `dato01` a `dato17`, con la naviera en `dato01` y la nave en `dato02` (G-049). **v0.20.0:** se envían los 17 que el área usuaria registró en el TMS, vacíos si no hay dato (G-070) |
| 15 | F-097: moneda `PEN` definida | `Budget` vacío por omisión no la envía; se configura en `Budget:CurrencyCode`, que es obligatoria si se configura algo del presupuesto (G-025) |
| 16 | El PDF v3 envuelve la orden en `{"cabecera": [...]}` y nombra las listas `carga`, `recojo`, `entrega` y `plan`; el Swagger recibe la orden plana con `cargas`, `localRecojos`, `lugarEntregas` y `planes` | **v0.10.0:** manda el Swagger (con el envoltorio, LOGAWARE respondía 400 por los 11 obligatorios ausentes) |
| 17 | El PDF describe `presupuesto` como objeto con indicadores booleanos; el Swagger, como lista de objetos con indicadores de texto | **v0.10.0:** lista con un elemento e indicadores de texto |
| 19 | El Swagger declara `contactoMail` opcional (`nullable`, formato `email`) y F-019 del Excel v0.2 lo dejaba «pendiente de definición» | **v0.10.1:** en la prueba real contra UNITST del **2026-12-18**, ORT-06 rechazó un alta sin contacto con HTTP 400 «El campo 'Correo de contacto' no tiene un formato válido.»: en la práctica es **obligatorio**. La prueba del **2026-12-22** lo confirmó: lo rechaza si falta y también si va vacío (G-065). **v0.19.0:** viaja el correo de quien transfirió la orden en SIL y `DefaultContact:Mail` queda como respaldo opcional; sin ninguno válido, XMS rechaza la orden sin llamar. Si LOGAWARE lo hace opcional, basta `RequireContactMail=false`. **v0.20.0:** la «C» sin correo se rechaza igual (UNITST, 2026-12-29); viaja el de quien anula. El simulador imita los dos rechazos (opción `RequireContactMail`, encendida por omisión) y valida el formato `email` del Swagger |
| 18 | El seguimiento v0.2 acota el peso de una línea a NUMERIC(12,2) y el Swagger fija `maximum` 999999.99 para `cantidad` y `peso` de cada carga | **Pendiente de decisión:** XMS sigue validando contra NUMERIC(12,2); una línea estimada de más de 999999.99 kg (por ejemplo, 35 contenedores `40RH` llenos, de 29 t) la rechazaría LOGAWARE con 400. El simulador ya aplica el máximo del Swagger |
| 20 | El Swagger no declara que `cargas[]` deba cuadrar con `planes[].cargas[]`. En UNITST (**2026-12-22**), una orden con la misma carga completa en los dos tramos se rechazó con «La cantidad distribuida de “…” no coincide de la cantidad total de la carga.» | **v0.11.0:** vacío en el tramo 1, lleno en el tramo 2 y `cargas[]` como suma por nombre de los tramos. LOGAWARE aceptó ese reparto el mismo día, también en una orden enviada desde SIL por XMS ([D-069](../../DECISIONS.md#decisiones-locales)). El simulador aplica la regla a cantidad, peso y volumen; que el mensaje sea el mismo para peso y volumen es un supuesto |
| 21 | El Swagger documenta la aceptación de ORT-06 sin número de ORT; en UNITST (**2026-12-22**) llegó en la raíz como `ortNumero` | **v0.11.1:** XMS lee `ortNumero` y ningún otro campo (sección 3). Comprobado el mismo día en UNITST con una orden enviada desde SIL por XMS, aceptada con su número de ORT. El punto 3 de [D-065](../../DECISIONS.md#decisiones-locales) daba por esperado que faltara y preveía leer `data.numero`; lo enmienda D-071. Al anular repite el mismo número (UNITST, 2026-12-29); sigue abierto si lo repite al reenviar (sección 3.1, G-068) |

## 6. Entrada desde `ServiceOrderSent` de SIL (D-055, D-056)

SIL publica EV-06 `ServiceOrderSent` en `sil.job.event` (`ce_type` `sil.job.service-order-sent`, AsyncAPI `asyncapi-expediente-sil-001.yaml` 0.8.0 de `unimar-scm`). `ServiceOrderSentReader` lee la foto con lector tolerante y la lleva al modelo interno de la sección 1; lo que la foto no trae lo completa con los valores por omisión de [D-056](../../DECISIONS.md#decisiones-locales) (propuesta). La prueba `ServiceOrderSentReaderTest` recorre esta tabla con el ejemplo del AsyncAPI 0.8.0 de SIL como fixture.

| Dato del modelo interno | Origen en `ServiceOrderSent` | Si falta |
| :--- | :--- | :--- |
| Identidad de la orden (`orderId`) | `sentOrder.id` | Mensaje permanente: DLQ con acuse `failed` |
| Versión comparable | `sentRequest.version × 1 000 000 + dispatch.sequence` (D-055) | Mensaje permanente |
| `erpCodigo` (Número ERP) | `sentOrder.code` | Rechazo `ort06.erp.missing`; más de 20 caracteres, `ort06.erp.length` |
| Sistema destino | `dispatch.targetSystem.{code, mdmReferenceId}`; solo `LOGAWARE_TMS` entra a `LGW-ORT-06` | Sin `dispatch` u otro sistema: se ignora y se confirma |
| `tipoOperacion` (de él sale el régimen, `dato02`) | `job.operationType` | Rechazo `ort06.operation.unsupported` |
| `tipoEmbarque` | `job.shipmentType.code` | `ftlltl` va con `F` |
| `expediente` | `job.code` | No viaja |
| `booking` | `job.bookingNumber` | No viaja |
| `cliente.codigo` | `job.customer.code`: SIL lo envía siempre (el código del cliente en MDM) | Se usa el RUC |
| `cliente.ruc` | `job.customer.taxIdentifier.number` si `type` es `PE-RUC` | Un cliente extranjero no trae PE-RUC: vale su fila en la tabla de mapeo, por código; sin fila, `ort06.homologation.missing`. Sin código ni RUC, `ort06.field.required` en `cliente` ([D-061](../../DECISIONS.md#decisiones-locales)) |
| `cliente.contacto` | — (no está en la foto) | Valen el correo de quien transfiere y `DefaultContact` (sección 2) |
| Correo de quien transfiere | `dispatch.senderEmail`: el correo registrado del usuario que transfirió la orden. Opcional, puede venir nulo; `schemaVersion` sigue en 1 | `DefaultContact:Mail`; sin él, rechazo `ort06.contact.mail.missing` |
| `transportista.{codigo,ruc}` | `sentOrder.transport.carrier.{code, taxIdentifier}` (**propuesta a SIL**, G-042; `job.carrier` es la naviera) | No viaja `transportistaDctoIdentidadNumero`; presente sin código ni PE-RUC: `ort06.field.required` |
| `categoriaCarga`, `categoriaCargaNombre` | `productType.{code, name}` del primer grupo de `job.containerGroups` vigente que trae tipo de producto | Sin código, rechazo `ort06.field.required` en `categoriaCarga` (y en `tipoCarga`); sin nombre, viaja el código |
| `tipoCarga`, `tipoCargaNombre` | `product.{code, name}` de **ese mismo grupo**. Los demás grupos no cuentan: ORT-06 admite un solo par por orden | Sin código, rechazo `ort06.field.required` en `tipoCarga`; sin nombre, viaja el código. SIL exige los dos datos al planificar |
| `tipoServicio` | `job.operationType` | — |
| `unidad` | `sentOrder.service.unitCode` | `CONTENEDOR` |
| `centroCosto` | `job.site.code` | Rechazo `ort06.field.required` |
| `prioridad`, `valorReferencial` | — | `Defaults:Priority` y `Defaults:CargoValue` (D-016) |
| `refrigerada` | Algún grupo vigente reefer (tipo de contenedor que empieza por `R`) | `false` |
| `contenedores[]` | Grupos con `status` `CURRENT`: `tipoIso` = `containerSize.code` + `containerType.code` (`40` + `RH` → `40RH`), `cantidad` = `containerCount` | Sin grupos: `ort06.cargo.missing` |
| `contenedores[].pesoKg`, `volumenM3` | — | Estimación por tipo de R-05 (`ContainerSpecs`): peso del lleno, peso del vacío y volumen (sección 2) |
| `ubicaciones.depositoTemporal` | `sentOrder.transport.emptyContainerDepotAddress.code`; sin dirección, `emptyContainerDepot.code` | Rechazo `ort06.field.required` |
| `ubicaciones.depositoTemporalNombre` | `sentOrder.transport.emptyContainerDepot.name`, solo si hay dirección elegida | Viaja el nombre de la dirección elegida |
| `ubicaciones.{depositoTemporalDireccion, depositoTemporalUbigeo}` | `sentOrder.transport.emptyContainerDepotAddress`: `addressLine1` y `district` unidos por «, », y `ubigeo`. `addressLine2`, `reference`, `province` y `department` no viajan, como en la proyección | Sin `addressLine1` o sin `ubigeo`, se usan la dirección y el UBIGEO proyectados de MDM (6.1) |
| `ubicaciones.depositoTemporalId` | `sentOrder.transport.emptyContainerDepotAddress.mdmReferenceId`; sin dirección, `emptyContainerDepot.mdmReferenceId` | Se busca por código (6.1) |
| `ubicaciones.planta` | `sentOrder.transport.fillingPlace.code` | Rechazo `ort06.field.required` |
| `ubicaciones.plantaId` | `sentOrder.transport.fillingPlace.mdmReferenceId` | Se busca por código (6.1) |
| `ubicaciones.terminal` | `job.portInstitution.code`; sin institución, `job.portOfLoading.code` | Rechazo `ort06.field.required` |
| `citas.llenado` | `sentOrder.transport.fillingAt` | Rechazo `ort06.field.required` |
| `citas.retiroVacio` | — | Llenado − `Defaults:EmptyPickupLead` (4 h) |
| `citas.ingresoPuerto` | — | Llenado + `Defaults:PortEntryLead` (6 h), sin pasar del cut-off |
| `citas.cutOff` | `job.cutOff` | Sin tope |
| `notas` | `sentOrder.transport.observations` y `job.observations`, unidas por « · » | No viaja |
| `maritimo.{naviera, nave, viaje, etd, pol, pod}` | `job.carrier.name`, `job.vessel.name`, `job.voyage.number`, `job.sailing`, `job.portOfLoading.code`, `job.portOfDischarge.code` | Sin `pol`, rechazo `ort06.field.required`: de él sale la aduana (`dato01`). Los demás son opcionales y, si faltan, viajan vacíos (sección 2) |
| `reefer.temperatura` | — | No viaja |
| `reefer.cartaTemperatura` | Un documento `TEMPERATURE_LETTER` vigente en `job.documents` | `false` |

La **anulación** ya no llega por evento: SIL llama a `POST /api/v1/tms/order-cancellations` ([D-058](../../DECISIONS.md#decisiones-locales), [contrato OpenAPI](./openapi-anulacion-tms-xms-001.yaml)), y el mensaje «C» es la misma orden del alta, armada otra vez desde el envío que XMS registró al recibir el `ServiceOrderSent` (sección 2, «Anulación»). Sale igual que en el alta mientras no cambien entre los dos mensajes la fila del cliente ([D-061](../../DECISIONS.md#decisiones-locales)), las equivalencias, los lugares ni la configuración: XMS no guarda el cuerpo que envió. Tampoco guarda el correo de quien transfirió, que es un dato personal y se quita de la foto antes de registrarla: la petición de anulación trae el de quien anula (`senderEmail`, opcional), que no se guarda ni se registra. Mientras SIL no lo envíe, una anulación solo pasa con `DefaultContact:Mail` configurado.

### 6.1 Cómo se busca un lugar proyectado de MDM

El código de una planta o de una dirección solo es único dentro de su empresa; el id de MDM (`mdmReferenceId`) es único en toda la suite. La planta de llenado y el depósito sin dirección elegida completa se buscan así:

| Qué trae la orden | Qué hay en XMS | Resultado |
| :--- | :--- | :--- |
| Id | Un lugar con ese id | Sus datos; si está dado de baja, `ort06.location.missing` |
| Id | Ningún lugar con ese id, y el código es de otro lugar de MDM | `ort06.location.missing`: no se envía con la dirección del otro |
| Id | Solo una fila sin id (sembrada a mano o anterior a los ids) con ese código | La fila, por su código |
| Solo código | El código es de una sola empresa o de una fila sin id | La fila, por su código |
| Solo código | El código es de varias empresas | `ort06.location.ambiguous` |

El puerto se busca solo por código: XMS no proyecta las instalaciones portuarias de MDM.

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
| 0.20.0 | 2026-12-29 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | «Datos adicionales»: viajan siempre `dato01` a `dato17`, vacíos si la orden no trae el dato (cierra G-070; discrepancias 5 y 14). Anulación con la orden íntegra y el correo de quien anula, `senderEmail` de la petición (cierra G-054; discrepancias 19 y 21); un rechazo previo de XMS ya no se guarda por clave |
| 0.19.0 | 2026-12-29 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | `contactoMail` es el correo de quien transfirió la orden en SIL (`dispatch.senderEmail`), con `DefaultContact:Mail` como respaldo opcional; rechazo previo `ort06.contact.mail.missing` y opción `RequireContactMail`; el correo no se guarda con el envío (discrepancia 19) |
| 0.18.0 | 2026-12-28 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | Límite de 60 llamadas por hora informado por el área usuaria: cupo por ventana deslizante, espera de las órdenes y anulación sin espera (4.0). Centro de costo `OPE` confirmado para esta fase |
| 0.17.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | La planta de llenado y el depósito sin dirección elegida se buscan por el id de MDM que ya envía SIL y no solo por su código; rechazo nuevo `ort06.location.ambiguous` (sección 6.1) |
| 0.16.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | El cliente viaja con el RUC que envía SIL; su fila en la tabla de mapeo pasa a ser opcional y, si está vigente, manda, también en la anulación (enmienda de D-061, punto 2, solo para el cliente); discrepancia 10 |
| 0.15.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | `ftlltl` sale del tipo de embarque de SIL, con la lista `ConsolidatedShipmentTypes` (F-008); la dirección y el UBIGEO del depósito de vacíos salen de la dirección elegida en SIL y no de la proyección por código |
| 0.14.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | Alineado con el seguimiento v0.2: `ftlltl` = `F` (F-008), prioridad `MEDIA` (F-015), `fechaInicioReq` = llenado (F-024), unidad `CNT` (F-045), tipo de servicio `EXPO` (F-014) y nombre del depósito de vacíos en el recojo aunque haya dirección elegida (F-053, F-075); discrepancia 9 (G-027) |
| 0.13.0 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | Viajan el tipo de producto (categoría de carga) y el producto (tipo de carga) que SIL eligió, del mismo grupo, en vez de `REFRIGERADA`/`SECA` y «General»; su equivalencia en XMS pasa a ser opcional y nada se trunca (enmienda de D-056, punto 5; G-053, G-025) |
| 0.12.0 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | «Datos adicionales»: viajan solo la aduana por puerto de embarque (`dato01`) y el régimen por tipo de operación (`dato02`), fijos en la configuración; las demás posiciones quedan definidas y apagadas (naviera y nave pasan a 08 y 09, y las citas de depósito y puerto, a 18 y 19); rechazos previos `ort06.customs.office.missing` y `ort06.customs.regime.missing`; el puerto de embarque pasa a ser obligatorio; discrepancias 5 y 14 (D-072) |
| 0.11.1 | 2026-12-22 | Redacción técnica, con el agente `unimar-tech-writer` | XMS lee el número de ORT de `ortNumero`, en la raíz de la aceptación, y de ningún otro campo; la advertencia y el contador salen al cerrar la orden y solo si XMS no conoce ningún número; sigue abierto si LOGAWARE lo repite al reenviar o al anular (D-071, G-068) |
| 0.11.0 | 2026-12-22 | Redacción técnica, con el agente `unimar-tech-writer` | Carga por tramo: «Contenedor {ISO} Vacio» en el tramo 1, «Contenedor {ISO} Lleno» en el tramo 2 y `cargas[]` como suma por nombre de los tramos (LOGAWARE rechaza la orden si no cuadra); pesos de vacío y de lleno y volumen por tipo (`EmptyWeightKg`); comprobado en UNITST: `ortNumero` en la raíz de la aceptación, que XMS todavía no lee, y `contactoMail` rechazado si falta o va vacío; discrepancias 20 y 21 (D-069, D-070) |
| 0.10.1 | 2026-12-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | `contactoMail` obligatorio en la práctica pese al Swagger (prueba real contra UNITST): contacto por omisión `DefaultContact` y discrepancia 19 |
| 0.10.0 | 2026-12-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Contrato real de LOGAWARE (Swagger de test-api y prueba en vivo de solo lectura): ORT-06 como orden plana con `cargas`, `localRecojos`, `lugarEntregas`, `planes` y `localRecojoLongitud`; `presupuesto` como lista con indicadores de texto; LO-01 por `PUT` a su propia URL con `CompanyCode`, token JWT de 30 minutos y enfriamiento tras un rechazo; CLI-01 y PRO-01 por `GET`; sobre `errors`/`data`/`isSuccess`; aceptación sin número con ORT nula; preguntas abiertas a LOGAWARE |
| 0.8.0 | 2026-12-01 | aarroyo, con Claude | Entrada desde `ServiceOrderSent` de SIL con su tabla de verdad y valores por omisión (D-055, D-056); la sección 1 queda como modelo interno; anulación síncrona (D-058) |
| 0.7.0 | 2026-11-23 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Alineado con la v0.2 de la interfaz (D-052, propuesta): dos tramos siempre (depósito temporal → lugar de llenado → puerto con su institución portuaria), carga sin «Lleno»/«Vacío», selección de la plantilla con `Unimar.Shells.Net.Factory`, `depositoTemporal` y `transportista.documento` como propuestas a SIL, `presupuesto` como objeto, `temperatura`, `carga[].dctoRef`, `paquetes[]` omitido y `dctoReferenciaA` = expediente |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

# Blueprint de Arquitectura — XMS: adaptador de LOGAWARE por ORT-06

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.2.13-042139?style=flat-square" alt="Versión">
  <img src="https://img.shields.io/badge/Plantilla-plantilla--blueprint--arquitectura%200.1.0-003c6b?style=flat-square" alt="Plantilla">
</p>

> **Artefacto:** Blueprint de Producto
> **Identificador:** `BP-XMS-001`
> **Fase:** 2 — Diseño y Arquitectura
> **Alcance:** local — **solo el adaptador `LGW-ORT-06` (EXPO, solo la ida)**
> **Estado:** Borrador
> **Plantilla canónica:** `plantilla-blueprint-arquitectura` (Hub de Plantillas del estándar, S-01)
> **Generado por el alta:** 2026-11-17 · [ADR-0149](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0149-scaffolding-artefactos-alta-satelite.es.md)
> **PRD padre:** [`PRD-XMS-001`](../01-concepcion/prd-xms-001.es.md) v0.1.3 · 15 historias [US-XMS-001](../01-concepcion/historia-usuario-xms-001.es.md) a [US-XMS-015](../01-concepcion/historia-usuario-xms-015.es.md)
> **Documentos de diseño hermanos:** [Plan de implementación](./plan-implementacion-xms-001.es.md) `PLAN-XMS-001` (orden de construcción) · [Catálogo de adaptadores](./catalogo-adaptadores-xms.es.md) `CAT-XMS-001` (código `LGW-ORT-06`) · [Visión de producto](../01-concepcion/vision-producto-xms.es.md) v0.2.1
> **Decisiones locales:** [D-001, D-003 a D-006, D-008 a D-011](../../DECISIONS.md#decisiones-locales) (runtime y host, paquetes `Unimar.Shells.Net.*`, simulador y sandbox, codificación de adaptadores, reintento en sitio, topics por agregado, circuit breaker en memoria y homologaciones repartidas) y el ADR local [ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md) (circuit breaker), `Aceptado` desde su fusión en `main` (S-27), y [D-039](../../DECISIONS.md#decisiones-locales) y [D-041](../../DECISIONS.md#decisiones-locales) (Value Objects)
> **Contraparte en SIL:** [PRD-SIL-002](https://github.com/unimar-peru/unimar-scm/blob/develop/docs/01-concepcion/prd-sil-002.es.md) y [Blueprint de SIL `BP-SIL-001`](https://github.com/unimar-peru/unimar-scm/blob/develop/docs/02-diseno/blueprint-sil-001.es.md) (en `unimar-scm`, rama `develop`)
> **Relacionado:** [Guía de mensajería de la suite](https://github.com/unimar-peru/unimar-scm/blob/develop/docs/02-diseno/guia-mensajeria-suite-001.es.md) `GU-SUITE-001` (cómo aplica un sistema el bus Kafka de [ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md), `Aceptado`) · [ADR-SIL-001](https://github.com/unimar-peru/unimar-scm/blob/develop/reference/architecture/adrs/SIL-001-integracion-sil-tms-logaware.es.md), [ADR-SIL-004](https://github.com/unimar-peru/unimar-scm/blob/develop/reference/architecture/adrs/SIL-004-persistencia-proyeccion-compartida-y-outbox-por-contexto.es.md) y [ADR-SIL-006](https://github.com/unimar-peru/unimar-scm/blob/develop/reference/architecture/adrs/SIL-006-agregados-consistencia-eventual-y-bitacora-como-libro-mayor.es.md), los tres `Borrador` (no vinculan, SD-03)

---

## Resumen ejecutivo

**Qué se diseña.** La pieza de XMS que lleva la orden de transporte de una exportación (`EXPO`, contenedor completo) desde el bus Kafka de la suite hasta la API ORT-06 de LOGAWARE y devuelve a SIL el acuse o el rechazo. Es el primer adaptador de XMS y fija el patrón de los siguientes. **Hoy no existe código**: este Blueprint es diseño de solución, trazado a los 15 RF-XMS y los 25 CA-XMS del PRD.

**Por qué no es un reenvío mudo.** LOGAWARE crea maestros por su cuenta si un nombre no coincide, sobrescribe la orden si se reenvía su clave, rechaza cambios de una orden planificada y cierra la sesión cada 20 minutos sin renovarla (PRD-XMS-001 §2; Excel R-01, R-07, R-08, F-001, B-09, B-17). El adaptador existe para que nada de eso llegue a SIL.

**La solución en siete decisiones de diseño.**

1. **Monolito modular, un host.** Una sola app `xms-api` (.NET 10, SQL Server) con el adaptador como proyecto: se separa el **código** con fronteras impuestas por pruebas de arquitectura, no el despliegue, porque no hay dos trenes de release ([D-003](../../DECISIONS.md#decisiones-locales), [ADR-0047](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0047-patrones-arquitectonicos-monolito-soa-microservicios.es.md)).
2. **Clean Architecture con puertos.** `Domain` ← `Application` ← `Infrastructure` y `Presentation`; el adaptador son tres proyectos (`Adapters.Common`, `Adapters.Lgw`, `Adapters.Lgw.Ort06`) que solo dependen hacia adentro y se componen en `Presentation`.
3. **Una tubería de cinco pasos** —validar, homologar, traducir, llamar, resultado— cada uno tras su puerto, con las preocupaciones transversales (registro, reintento, medición, correlación) como decoradores y no dentro de la lógica.
4. **Idempotencia en capas.** Inbox por evento (el bus entrega al menos una vez), guarda de versión por orden (un mensaje viejo no pisa a uno nuevo) y la clave `erpCodigo`, que hace que repetir la llamada actualice y no duplique.
5. **Errores con tres destinos.** Rechazo de negocio (no se reintenta, vuelve a SIL), falla técnica (reintento en sitio con espera creciente, corte automático y cola de errores `dlq.<grupo>` con alerta) y error de autenticación (una sola re-autenticación y repetición). Nada se descarta.
6. **Sesión propia del adaptador.** Un gestor de token con un solo inicio de sesión a la vez, renovación anticipada y recuperación reactiva, tras un puerto; sus cifras dependen de cuatro preguntas abiertas a LogAware.
7. **Datos por contexto en SQL Server**, sin claves foráneas cruzadas: correlación, versión por orden, inbox, outbox, homologaciones y configuración por adaptador.

**Qué es decisión y qué es propuesta.** Los ADR `Aceptado` que lo sostienen (ADR-0031, 0033, 0036, 0041, 0047, 0051, 0056, 0096, 0097, 0249, 0254 y 0284) están en la [sección 10](#10-decisiones-arquitectónicas-registro-consolidado). **Decidido por el propietario el 2026-11-17** ([D-008 a D-011](../../DECISIONS.md#decisiones-locales)): reintento en sitio sin topics de reintento, topics por agregado de integración con el adaptador como atributo, circuit breaker en memoria como **divergencia declarada** de ADR-0011 (ADR-XMS-001, `Aceptado` desde su fusión en `main`) y homologaciones repartidas (equivalencias en XMS, datos de lugar en MDM). Siguen como **propuesta** o **por validar**: `unimar.adapter.*`, política de sesión, clasificación de errores, el topic y los `ce_type` de entrada que fija SIL y el registro del agregado de salida en el catálogo de eventos.

**Lo que bloquea el cierre.** El Swagger de ORT-06 y «Datos adicionales» de LogAware (B-01, B-02), las cuatro preguntas del token, el modelo de datos de SIL (B-04) y la historia funcional `FS-XMS-001`, que sigue como plantilla del alta. El contrato campo a campo hacia ORT-06 (95 campos) queda como **entregable pendiente** propio.

## Tabla de Navegación

| Sección | Contenido |
| :--- | :--- |
| [1. Metadatos](#1-metadatos) | Identidad del artefacto |
| [2. Introducción y Objetivos](#2-introducción-y-objetivos) | Propósito, drivers y atributos de calidad obligatorios |
| [3. Restricciones Arquitectónicas](#3-restricciones-arquitectónicas) | Runtime, estilo, datos, ruta única, sin identidad propia |
| [4. Contexto y Alcance (C4 N1)](#4-contexto-y-alcance-c4-nivel-1) | Diagrama de contexto, sistemas externos, comportamiento degradado (S-42), frontera |
| [5. Estrategia de Solución](#5-estrategia-de-solución) | Decisiones de fondo por driver |
| [6. Vista de Bloques Constructivos](#6-vista-de-bloques-constructivos-c4-nivel-2--contenedores) | Contenedores, componentes por capa, patrones, modelo de datos y contratos |
| [7. Vista en Ejecución](#7-vista-en-ejecución-flujos-clave) | Cinco secuencias: camino feliz, token vencido, rechazo, falla técnica, mensaje obsoleto |
| [8. Vista de Despliegue](#8-vista-de-despliegue) | Despliegue lógico y entornos |
| [9. Conceptos Transversales](#9-conceptos-transversales) | Observabilidad, seguridad, resiliencia, configuración |
| [10. Decisiones Arquitectónicas](#10-decisiones-arquitectónicas-registro-consolidado) | ADR aceptados, candidatos a ADR y puntos abiertos |
| [11. Requisitos de Calidad y Escenarios](#11-requisitos-de-calidad-y-escenarios) | Cómo el diseño cumple cada RNF-XMS |
| [12. Riesgos y Deuda Técnica](#12-riesgos-y-deuda-técnica) | Riesgos de diseño y deuda declarada |
| [13. Glosario](#13-glosario) | Términos de esta vista |
| [14. Trazabilidad](#14-trazabilidad) | RF-XMS → componente, y cadena de artefactos |
| [15. Historial de Cambios](#15-historial-de-cambios) | Versiones |

---

## 1. Metadatos

- **Identificador:** `BP-XMS-001`
- **Producto:** XMS — Integration Broker de la suite UNIMAR; este Blueprint cubre solo el adaptador `LGW-ORT-06` (grupo `LGW-ORT`, sistema `LGW`), según el [catálogo de adaptadores](./catalogo-adaptadores-xms.es.md)
- **PRD padre:** [`PRD-XMS-001`](../01-concepcion/prd-xms-001.es.md) v0.1.3 (`Borrador`: la puerta «Aprobación de Negocio» sigue pendiente)
- **Versión:** 0.1.0
- **Estado:** Borrador
- **Fase de evolución actual:** Monolito Modular (un host `xms-api`; adaptadores como proyectos)
- **Runtime(s) primario(s):** .NET 10 LTS ([D-003](../../DECISIONS.md#decisiones-locales)); motor SQL Server (decisión de motor de la Fase 1 de la suite, [ADR-0051](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0051-estrategia-motor-base-datos-empresarial.es.md), `Aceptado`)
- **Autor(es):** aarroyo, con el agente `unimar-architect`
- **Aprobador de Arquitectura:** por designar — Architecture Board
- **Fecha de Aprobación:** — (pendiente de la puerta «Baseline de Diseño Aprobado»)
- **Verificación de ADR:** los estados citados se leyeron en el plugin `unimar-core` 1.116.0 el 2026-11-17; su estado en `main` se comprueba al aprobar (ADR-0176).

**Convenciones.** `RF-XMS`, `CA-XMS`, `RN-XMS`, `RNF-XMS`, `TN-XMS`, `SP-XMS` y `RR-XMS` son los identificadores del PRD; `F-xx`, `M-xx`, `R-xx` y `B-xx` citan el Excel de integración ORT-06 v0.1 (12-nov-2026, confidencial, no versionado) con la misma numeración de hojas que el PRD. **Propuesta** o **por validar** marca lo que ningún ADR `Aceptado` ni el propietario han decidido. Los nombres de .NET (proyectos, puertos, tipos) van en inglés y PascalCase y son **propuesta** de nombre: la lista de proyectos viene de [`PLAN-XMS-001`](./plan-implementacion-xms-001.es.md); los puertos y tipos los fija la construcción.

---

## 2. Introducción y Objetivos

### 2.1 Propósito del producto

SIL deja la orden de transporte de una exportación en el bus Kafka y nunca llama a LOGAWARE: el único camino es el adaptador de XMS ([D-014 y D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) de `unimar-scm`). El adaptador convierte esa orden en una llamada a ORT-06 válida, única y trazable, y devuelve a SIL el acuse con el número de ORT o el rechazo con sus motivos. Su criterio de éxito (PRD-XMS-001 §2): toda orden `EXPO` válida llega a LOGAWARE una sola vez, SIL recibe siempre acuse o rechazo, y ninguna falla se pierde ni queda sin alerta.

### 2.2 Objetivos arquitectónicos clave

| # | Driver | Qué condiciona en el diseño | Origen |
| :--- | :--- | :--- | :--- |
| 1 | **Ninguna orden se pierde ni se duplica** con entrega al menos una vez | Inbox + guarda de versión + `erpCodigo`; resultado por outbox; DLQ | RNF-XMS-02, O1, O2, O4 |
| 2 | **LOGAWARE es una caja negra hostil**: crea maestros solo, sobrescribe, cierra sesión a los 20 min | Validación y homologación antes de llamar; gestor de sesión; clasificador de errores | R-01, R-07, R-08, F-001, B-09, B-17 |
| 3 | **Una caída de LOGAWARE no se propaga** a otros adaptadores ni a SIL | Corte automático por tercero, reintento acotado, DLQ, consumo en pausa | RNF-XMS-05, O7 |
| 4 | **Todo se sigue de extremo a extremo** por un identificador | `transactionId` que SIL trae en el mensaje se adopta y nunca se regenera (por HTTP, XMS acuña el suyo: D-040); correlación `transactionId` ↔ `erpCodigo` ↔ número de ORT | RNF-XMS-04, O8, ADR-0096 |
| 5 | **El segundo adaptador no cuesta una reescritura** | Núcleo componible, puertos pequeños, regla de tres, códigos de adaptador | [D-006](../../DECISIONS.md#decisiones-locales), PLAN-XMS-001 |

### 2.3 Atributos de Calidad Obligatorios

| Atributo de Calidad | Objetivo medible | ADR / Estándar fuente |
| :--- | :--- | :--- |
| Duplicados en LOGAWARE | 0 solicitudes con más de una orden viva por reenvío o reentrega (O1) | RNF-XMS-02; [ADR-0033](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0033-patron-transactional-outbox.es.md) |
| Resultado garantizado | 0 mensajes válidos sin acuse, rechazo ni entrada en la cola de errores (O2) | [ADR-0036](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0036-estrategia-entrega-bus-mensajes-fifo-dlq.es.md), [ADR-0249 D10](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) |
| Trazabilidad | 0 órdenes cuya vida no se reconstruye desde `transactionId`, `erpCodigo` o número de ORT (O8, por validar) | [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) |
| Dato personal fuera del log | 0 campos personales en registros, trazas y métricas | S-34; [ADR-0065](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0065-pipeline-serilog-seguro-pii-dotnet.es.md) |
| Código mantenible | Funciones ≤ 50 líneas, ≤ 3 parámetros, complejidad ≤ 10, anidamiento ≤ 3, como `bloquea` | [ADR-0056](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0056-convenciones-nombre-diseno-empresarial.es.md) D4; S-37 |
| Pruebas | Pirámide y cobertura con el umbral que declare el satélite; cada CA con al menos una prueba | [ADR-0018](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0018-piramide-pruebas-gates-calidad.es.md); PLAN-XMS-001 |
| Latencia, tasa de llamadas, volumen | **No medidos**: la fuente no trae volúmenes ni tiempos; LOGAWARE admite 60 llamadas por hora (SP-XMS-10) y XMS lo cumple con un cupo ([D-078](../../DECISIONS.md#decisiones-locales)) | PRD-XMS-001 §4, §8.1 |

---

## 3. Restricciones Arquitectónicas

| # | Restricción | Origen | ¿Negociable? |
| :--- | :--- | :--- | :--- |
| 1 | **XMS es la única vía hacia LOGAWARE**: SIL → Kafka (outbox) → adaptador → ORT-06; toda respuesta vuelve por el mismo camino | RN-XMS-01; [ADR-0097](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0097-integracion-entre-sistemas-suite-eventos-xms.es.md); [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) | No |
| 2 | Backend .NET dentro del stack autorizado; .NET 10 LTS cumple «.NET 8+» | [ADR-0041](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0041-arquitectura-backend-canonica-dotnet.es.md); [D-003](../../DECISIONS.md#decisiones-locales) | No |
| 3 | Clean Architecture: dependencia solo hacia adentro, dominio sin EF ni Kafka | ADR-0041; PLAN-XMS-001 | No |
| 4 | Topología inicial = monolito modular: una app `xms-api`, el adaptador como proyecto | [ADR-0047](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0047-patrones-arquitectonicos-monolito-soa-microservicios.es.md); D-003 | Solo vía ADR |
| 5 | Paquetes `Unimar.Shells.Net.*` del feed `unimar`, con las mismas versiones que `unimar-unilog` | [D-004](../../DECISIONS.md#decisiones-locales); [ADR-0171](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0171-familia-shells-net-base-comun-del-backend-dotnet.es.md) (`Aceptado`) | No |
| 6 | Cliente Kafka `Confluent.Kafka` tras un puerto, con outbox e inbox propios sobre EF Core | [ADR-0254](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0254-el-cliente-kafka-de-dotnet-es-confluent-kafka-tras-un-puerto.es.md) (`Aceptado`) | Solo vía ADR |
| 7 | Esquema por contexto en SQL Server, sin claves foráneas entre contextos | [ADR-0031](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0031-esquema-por-contexto-catalogo-eventos-dominio.es.md) (`Aceptado`) | Solo vía ADR |
| 8 | **XMS no tiene usuarios ni permisos propios.** La identidad y la autorización de personas son de UMS, plataforma compartida que **no pasa por XMS** | Visión de producto §2.1; D-087 | No |
| 9 | XMS traduce y no inventa: no completa datos de negocio; los valores por defecto de ORT-06 los define SIL (tensión TN-XMS-05) | RN-XMS-16; [ADR-0097 D3](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0097-integracion-entre-sistemas-suite-eventos-xms.es.md) (tubería sin reglas de negocio; validar y homologar es traducción de frontera del ACL, [D-011](../../DECISIONS.md#decisiones-locales), P-09 cerrado) | No |
| 10 | Sin tareas de negocio: el adaptador informa el resultado; la cola de errores es operación técnica | RN-XMS-15; [D-019](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) | No |
| 11 | Credenciales y token fuera del código, de los registros y de los mensajes de rechazo | RNF-XMS-07 (propuesta); S-43 | No |
| 12 | Un solo adaptador en este Blueprint: SAP, SUNAT, VUCE/SENASA, GPS, navieras, ORT-03, ORT-07, eventos de viaje y webhooks son PRD posterior | RN-XMS-02 | Decisión del propietario |

---

## 4. Contexto y Alcance (C4 Nivel 1)

### 4.1 Diagrama de Contexto del Sistema

```mermaid
flowchart LR
    PLA(["Planificador de SIL"])
    SOP(["Soporte y TI"])
    SIL["SIL<br/>orden de transporte EXPO"]
    KFK["Kafka<br/>bus de la suite"]
    XMS["XMS<br/>adaptador LGW-ORT-06"]
    LGW["LOGAWARE TMS<br/>LO-01, CLI-01, ORT-06"]
    SQL[("SQL Server<br/>esquemas xms")]
    OBS["Observabilidad<br/>OTLP, trazas, registros, métricas"]

    PLA -->|"confirma, corrige o anula la solicitud"| SIL
    SIL -->|"EV-06 por outbox y relay"| KFK
    KFK -->|"consume con grupo xms"| XMS
    XMS -->|"HTTPS: sesión, cliente, orden"| LGW
    LGW -->|"acuse o rechazo síncrono"| XMS
    XMS -->|"acuse o rechazo por outbox"| KFK
    KFK -->|"resultado"| SIL
    XMS -->|"correlación, inbox, outbox"| SQL
    XMS -->|"OTLP"| OBS
    SOP -->|"sigue la orden por identificador y atiende la cola de errores"| OBS
```

El diagrama es la columna central del [diagrama conceptual del PRD](../01-concepcion/anexos/integracion-sil-logaware-ort06.svg). Quedan **fuera** del contexto: UMS (no interviene), el gateway web y la entrada de terceros del borde (no hay webhooks en este alcance), y cualquier otro tercero.

### 4.2 Sistemas externos e integraciones

| Sistema externo | Dirección | Contrato | Notas |
| :--- | :--- | :--- | :--- |
| Kafka (bus de eventos) | Entrante y saliente | CloudEvents binario sobre Kafka ([ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) D4, D6); el contrato de entrada lo emite SIL | Entra EV-06 por `sil.solicitud.evento` (propuesta a SIL; grupo `xms-lgw-ort-06`); salen el acuse y el rechazo por `xms.entrega-orden-transporte.evento`; DLQ `dlq.xms-lgw-ort-06` |
| SIL (consumidor del resultado) | Vía Kafka, nunca directa | EV-06 (ver §6.5.1) y el resultado de §6.5.2 | Su dueño es el equipo UNILOG SIL; el contenido de la orden lo define PRD-SIL-002 |
| LOGAWARE · ORT-06 | Saliente (HTTPS) | `POST /api/TransportOrder/TransportOrder-06`, 95 campos (Excel, hoja 4, a partir del PDF v3 de LogAware); Swagger **no disponible** (B-02) | Alta y reenvío son la misma llamada con el mismo `erpCodigo`; anular es el evento «C» (F-027) |
| LOGAWARE · LO-01 | Saliente | Inicio de sesión por credenciales de sistema; token de 20 minutos, sin refresh (F-001) | Código `LGW-LO-01`; llamada interna del adaptador, no es un adaptador |
| LOGAWARE · CLI-01 | Saliente | Consulta del cliente por RUC, con caché diaria (R-09) | Código `LGW-CLI-01`; llamada interna del adaptador; se asume que usa el mismo token (por validar) |
| SQL Server | Saliente | EF Core; esquemas `xms_*` por contexto | Un servidor por entorno ([ADR-0243](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0243-entornos-de-la-suite-y-promocion-de-despliegues.es.md)) |
| Plataforma de observabilidad | Saliente | OTLP; servicio `xms-acl` (el README de `dev-infra` de unilog ya lo cita) | Collector, trazas, registros y métricas; sin PII |
| Almacén de secretos | Saliente | **Propuesta**: referencias a secretos, nunca el valor en configuración | Producto no elegido; ver P-07 |

### 4.3 Comportamiento cuando una dependencia no responde

<!--comportamiento-degradado:inicio-->

| Dependencia | Si no responde | Por qué | Dónde se verifica |
| :--- | :--- | :--- | :--- |
| Kafka (bus de eventos) | `encolar` | Sin bus no hay entrada ni salida: el consumo se detiene y el mensaje espera en el topic de SIL (retención ≥ 7 días, ADR-0249 D4); el resultado ya decidido espera en el outbox `xms_messaging` hasta que el relay pueda publicar. El outbox no tiene tope ni retención declarados todavía (ver RB-09 en §12); si la cola se llena, la escritura falla y el mensaje de entrada no se confirma, de modo que no se pierde | Prueba de integración del relay con Kafka no disponible (Testcontainers), por escribir en el incremento 1 |
| SIL (consumidor del resultado) | `encolar` | XMS no llama a SIL: el resultado se encola en el outbox y de ahí en el topic de resultado, donde espera mientras SIL no lea (retención ≥ 7 días, ADR-0249 D4). Si el topic se llena o la retención vence, el relay no puede publicar y el outbox crece hasta su tope, aún sin declarar (RB-09). La falta de SIL no detiene al adaptador | Prueba E2E con el consumidor de SIL detenido, por escribir |
| LOGAWARE · ORT-06 | `encolar` | Falla técnica: reintento en sitio con espera creciente y techo (un fallo de infraestructura no cuenta contra el techo de la orden); con falla sostenida el corte automático pausa todas las particiones y la cola es el topic de SIL, donde el mensaje espera sin perderse mientras dure su retención (≥ 7 días); agotado el techo va a la cola de errores `dlq.<grupo>` (30 días) con alerta. Nunca se descarta ni se confirma como entregado | Pruebas contra el simulador (5xx, tiempo agotado, respuesta tardía) en 2d; sandbox como compuerta final |
| LOGAWARE · LO-01 | `encolar` | Sin sesión no hay llamada: se trata como falla técnica (reintento, corte, DLQ). Ante un error de autenticación se reintenta **una sola vez** tras volver a iniciar sesión; si LO-01 mismo no responde, la orden se encola igual que ante ORT-06, esperando en el topic de SIL y, agotado el techo, en `dlq.<grupo>` | Pruebas del gestor de sesión con simulador (vencimiento, 401, inicio concurrente), 2c |
| LOGAWARE · CLI-01 | `encolar` | Sin poder comprobar el RUC no se puede asegurar RN-XMS-08: no se envía ni se rechaza por «cliente inexistente» (sería falso); se trata como falla técnica y la orden se encola igual que ante ORT-06 (espera en el topic de SIL y, agotado el techo, en `dlq.<grupo>`). Con caché diaria vigente se usa la última respuesta del día | Prueba del validador con CLI-01 caído y con caché vigente, 2a |
| SQL Server | `fallar` | Sin almacén no hay inbox, versión, correlación ni outbox: el adaptador no puede garantizar idempotencia ni rastro, así que **no procesa**. El mensaje no se confirma en el bus y espera; `readiness` se pone en rojo | Prueba de integración con la base detenida y de `readiness`, incremento 1 |
| Plataforma de observabilidad | `degradar` | El adaptador sigue procesando: la telemetría se pierde o se acumula en el exportador con tope, pero la orden no depende de ella. El rastro de negocio que importa (correlación, rechazos) vive en SQL Server, no en el collector | Prueba con el collector detenido, por escribir; retención de señales pendiente (ver RB-10) |
| Almacén de secretos | `denegar` | Sin credencial no hay inicio de sesión: el adaptador no llama a LOGAWARE y no usa valores por defecto ni copias locales; el consumo espera como ante LO-01 | Prueba con la referencia sin resolver, 2e |

<!--comportamiento-degradado:fin-->

> **Ninguna dependencia resuelve en `permitir`.** XMS nunca envía una orden por no haber podido verificar el cliente o la sesión. Las filas `encolar` de LOGAWARE usan la **espera en el topic** (con el consumo en pausa) y no una cola propia: es lo que hace compatible el reintento con el orden por orden (ver §6.5.3 y D-008). Un tope declarado para el outbox y la retención de la telemetría quedan como deuda (RB-09, RB-10).

### 4.4 Frontera con XMS, SIL, UMS y el borde

| Pieza | Responde por | NO responde por |
| :--- | :--- | :--- |
| **SIL** | La orden, su versión, su clave y el `transactionId`; mostrar el acuse o el rechazo; los valores por defecto de ORT-06 (TN-XMS-05, por decidir) | Llamar a LOGAWARE; saber si la orden está planificada |
| **XMS · `LGW-ORT-06`** | Todo entre el evento y LOGAWARE: descartar lo viejo, validar, homologar, traducir, autenticarse, llamar, clasificar, devolver el resultado, correlacionar y dejar rastro | Reglas de negocio de la orden; alta de clientes o maestros en LOGAWARE (CLI-02); crear tareas (D-019) |
| **LOGAWARE** | Su lógica, sus maestros y su disponibilidad | — (XMS lo contiene, no lo corrige) |
| **UMS** | Identidad y permisos de personas en la suite | **Nada de esto pasa por XMS**: el adaptador es de sistema a sistema y no autentica personas |
| **Entrada de terceros del borde** | Webhooks de terceros hacia el ACL | Fuera de alcance: este adaptador solo hace la ida |
| **Borde HTTP de XMS** | Solo las sondas `/health` y `/health/ready`: hosts declarados por entorno (con `*` no arranca), HTTPS con 308 y HSTS con rampa, sondas con host permitido y sin rutas eximidas ([ADR-0258](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0258-fuera-de-la-estacion-la-api-se-sirve-solo-por-https-con-sus-hosts-declarados.es.md), D-040) | Autenticación, CORS, versionado ni OpenAPI: no hay API de negocio |

---

## 5. Estrategia de Solución

| Driver | Enfoque elegido | ADR |
| :--- | :--- | :--- |
| Estilo arquitectónico | Hexagonal sobre Clean Architecture; monolito modular con un host. Pregunta rectora: ¿separar el **despliegue** o el **código**? Hoy un solo repositorio y un solo tren de release: se separa el código con pruebas de arquitectura | [ADR-0041](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0041-arquitectura-backend-canonica-dotnet.es.md), [ADR-0047](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0047-patrones-arquitectonicos-monolito-soa-microservicios.es.md) |
| Entrega sin pérdida ni duplicados | Outbox con relay propio para salir; inbox idempotente en la misma transacción que el resultado para entrar (con la llamada al tercero fuera de toda transacción, D-027); guarda de versión por orden | [ADR-0033](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0033-patron-transactional-outbox.es.md), [ADR-0036](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0036-estrategia-entrega-bus-mensajes-fifo-dlq.es.md), [ADR-0249 D6, D7](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) |
| Orden por orden | Clave del registro = id de la orden: una orden se lee siempre en orden en su partición | ADR-0249 D4 (clave y particiones) |
| Reintento y errores | Consumo con orden por clave: reintento **en sitio** con espera creciente y techo, partición en pausa; agotado el techo, `dlq.<grupo>` con alerta. El reintento escalonado por topics queda **descartado para este consumidor** ([D-008](../../DECISIONS.md#decisiones-locales); P-02 cerrado) | ADR-0249 D10 |
| Tercero inestable | Corte automático, reintento y aislamiento por tercero, **tras un puerto** | [ADR-0011](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0011-patrones-resiliencia-tolerancia-fallos.es.md) (el estado del circuito vive en memoria: divergencia declarada en [ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md), `Aceptado` desde su fusión en `main`; ver T-01 en §10.4) |
| Errores como valores | `Result` de la shell con error estructurado y el borde que mapea por tipo, no por texto | [ADR-0172](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0172-flujo-de-errores-dotnet-result-con-error-estructurado.es.md) es `Borrador`: se usa como **propuesta**, no como norma |
| Límites de datos | Esquema por contexto en SQL Server, sin FK cruzadas | [ADR-0031](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0031-esquema-por-contexto-catalogo-eventos-dominio.es.md), ADR-0051 |
| Trazabilidad | `transactionId` adoptado del mensaje de SIL (nunca regenerado) y acuñado por XMS por HTTP (D-040), `unimar.transaction.id` en Baggage, una sola línea de error en el borde | [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md), [ADR-0284](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0284-el-transaction-id-lo-acuna-el-primer-servidor-de-la-suite-y-no-se-adopta-nada-que-llegue-de-fuera.es.md) |
| Cliente Kafka y mensajería | `Confluent.Kafka` tras un puerto; paquetes `Unimar.Shells.Net.Messaging*` | [ADR-0254](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0254-el-cliente-kafka-de-dotnet-es-confluent-kafka-tras-un-puerto.es.md), D-004 |

**Fase de evolución declarada:** Monolito Modular. **Justificación:** hay un solo repositorio, un solo host y un solo tren de release; separar el despliegue añadiría un runtime distribuido sin un dolor medido hoy. **Qué detonaría la siguiente fase** (propuesta, por validar): un segundo adaptador con carga o ciclo de release incompatibles con el primero, medidos; mientras tanto, el aislamiento entre adaptadores es lógico (corte automático por tercero, pruebas de arquitectura) y no físico.

---

## 6. Vista de Bloques Constructivos (C4 Nivel 2 — Contenedores)

### 6.1 Contenedores y despliegue lógico

```mermaid
flowchart TB
    subgraph EXT["Fuera de XMS"]
        KFK["Kafka<br/>topics de SIL, de XMS y dlq"]
        LGW["LOGAWARE TMS<br/>LO-01, CLI-01, ORT-06"]
        OBS["Observabilidad<br/>OTLP"]
        SEC["Almacén de secretos<br/>propuesta"]
    end
    subgraph XMSAPP["Host xms-api, .NET 10"]
        CONS["Consumidor ordenado<br/>grupo xms-lgw-ort-06, inbox"]
        ADP["Adaptador LGW-ORT-06<br/>tubería y sesión"]
        RELAY["Relay del outbox<br/>servicio hospedado"]
        HLT["Salud y readiness"]
    end
    subgraph DATA["SQL Server, un servidor por entorno"]
        CORR[("xms_correlation")]
        MSG[("xms_messaging")]
        HOM[("xms_homologation")]
        CFG[("xms_config")]
    end
    MIG["Migrator<br/>proceso explícito de migraciones"]
    SIM["Simulador de LOGAWARE<br/>solo pruebas y dev-infra"]

    KFK -->|"EV-06 sil.solicitud.evento"| CONS
    CONS --> ADP
    ADP -->|"HTTPS"| LGW
    ADP --> CORR
    ADP --> HOM
    ADP --> CFG
    CONS --> MSG
    ADP --> MSG
    RELAY --> MSG
    RELAY -->|"xms.entrega-orden-transporte.evento"| KFK
    CONS -.->|"orden agotada a dlq.xms-lgw-ort-06"| KFK
    ADP -->|"referencia al secreto"| SEC
    XMSAPP -->|"OTLP"| OBS
    MIG --> DATA
    SIM -.->|"sustituye a LOGAWARE"| ADP
```

| Contenedor | Responsabilidad | Notas |
| :--- | :--- | :--- |
| `xms-api` (host) | Un solo proceso: consumidor, adaptador, relay y salud ([D-003](../../DECISIONS.md#decisiones-locales)). Sin API de negocio: solo `GET /health` y `GET /health/ready`, disponibilidad real separada de la vida (base y Kafka; propuesta CP-03, [D-038](../../DECISIONS.md#decisiones-locales)) | El relay corre como servicio hospedado; separarlo en otro proceso no cambia el diseño (propuesta) |
| Consumidor ordenado | Lee el topic de SIL con el grupo `xms-lgw-ort-06`, aplica inbox, pausa y reanuda la partición **sin dejar de llamar a `poll`**, confirma el offset **después** de la transacción | Reutiliza `AddOrderedConsumer` de unilog (PLAN-XMS-001) |
| Adaptador `LGW-ORT-06` | La tubería de cinco pasos y la sesión con LOGAWARE | Tres proyectos (§6.2); solo ORT-06 tiene lógica propia |
| Relay del outbox | Publica el acuse y el rechazo con productor idempotente y `acks=all` | Paquete `Messaging.Outbox.EfCore.SqlServer` 0.1.1 (en incubación, RB-05) |
| Almacén (SQL Server) | Cuatro esquemas por contexto (§6.4) | Sin FK cruzadas |
| `Migrator` | Migraciones explícitas, no al arrancar el host | Patrón de `Unimar.Mdm.Migrator` en unilog |
| Simulador de LOGAWARE | LO-01 con vencimiento, ORT-06 con éxito, rechazo, 401, 5xx, tiempo agotado y respuesta tardía; datos del PDF v3 | **Solo pruebas y `dev-infra`**: nunca se despliega a un entorno de operación ([D-005](../../DECISIONS.md#decisiones-locales)) |

### 6.2 Componentes por capa

```mermaid
flowchart TB
    subgraph PRES["Unimar.Xms.Presentation, raíz de composición"]
        HOST["Host y bootstrapping por bloques"]
        HC["Salud y readiness"]
        CW["Consumidor hospedado"]
    end
    subgraph INFRA["Unimar.Xms.Infrastructure"]
        KC["KafkaConsumerAdapter<br/>Confluent.Kafka tras puerto"]
        INB["InboxStore y VersionStore"]
        OBX["OutboxPublisher y relay"]
        REPO["Repositorios EF Core<br/>correlación, homologación, configuración"]
        TEL["Observabilidad y sanitizador de PII"]
    end
    subgraph APP["Unimar.Xms.Application"]
        UC["ProcessOrderMessage<br/>caso de uso"]
        subgraph PIPE["Tubería del adaptador"]
            VG["VersionGuard"]
            VAL["Validate"]
            HOMO["Homologate"]
            TRA["Translate"]
            CAL["Call"]
            RES["Resolve"]
        end
        PORTS["Puertos<br/>IOrderTranslator, IEquivalenceCatalog, ILocationDirectory,<br/>IProviderSession, IProviderGateway, IErrorClassifier,<br/>IResultPublisher, ICorrelationStore"]
    end
    subgraph DOM["Unimar.Xms.Domain"]
        VO["AdapterCode, ErpCodigo, TransactionId, OrderVersion"]
        MOD["OrderMessage, CorrelationEntry, ProcessingOutcome"]
    end
    subgraph COM["Unimar.Xms.Adapters.Common"]
        SM["Validación común<br/>(la sesión es la shell Sessions, D-047)"]
        RHC["Cliente HTTP resiliente"]
        BCL["Clasificador de errores base"]
        GH["Homologador genérico"]
    end
    subgraph LGWP["Unimar.Xms.Adapters.Lgw"]
        LO["LogawareAuthenticator + SessionTokenProvider (shell Sessions, una por adaptador, D-049)<br/>LGW-LO-01"]
        CLI["CustomerChecker<br/>LGW-CLI-01"]
        LEC["LogawareErrorClassifier"]
    end
    subgraph ORT["Unimar.Xms.Adapters.Lgw.Ort06"]
        T6["Ort06Translator"]
        SP["Especificaciones de validación<br/>R-05, R-06, R-09, R-14"]
        CT["Contrato ORT-06<br/>DTO de solicitud y respuesta"]
        H6["Ort06Handler<br/>registro del código LGW-ORT-06"]
    end

    HOST -->|"compone"| INFRA
    HOST -->|"compone"| ORT
    CW --> UC
    INFRA -->|"implementa puertos de"| APP
    APP -->|"depende de"| DOM
    COM -->|"depende de"| APP
    LGWP -->|"depende de"| COM
    ORT -->|"depende de"| LGWP
    UC --> VG --> VAL --> HOMO --> TRA --> CAL --> RES
    PIPE -.->|"habla por"| PORTS
```

Las flechas van de quien depende hacia de quien se depende: **solo hacia adentro**. `Presentation` es la raíz de composición y por eso conoce a `Infrastructure` y a los adaptadores; ninguna capa interna los conoce. Una prueba de arquitectura lo hace cumplir y falla si el dominio referencia infraestructura o si un adaptador no tiene su código registrado ([PLAN-XMS-001](./plan-implementacion-xms-001.es.md), incremento 0).

**La tubería** (cada paso es una pieza componible tras su puerto, con salida `Result` y un destino de error propio):

```mermaid
flowchart LR
    IN(["Mensaje de SIL"]) --> VG["Guarda de versión"]
    VG -->|"obsoleto o repetido"| DESC(["Descartar con registro"])
    VG -->|"vigente"| VAL["Validar"]
    VAL -->|"incumple"| REJ(["Rechazo de negocio a SIL"])
    VAL --> HOMO["Homologar"]
    HOMO -->|"sin equivalencia"| REJ
    HOMO --> TRA["Traducir a ORT-06"]
    TRA --> CAL["Llamar"]
    CAL -->|"aceptada con número"| ACK(["Acuse a SIL"])
    CAL -->|"rechazo de LOGAWARE"| REJ
    CAL -->|"falla técnica"| TEC(["Reintento, corte y cola de errores"])
```

| Componente (proyecto) | Contenido | Quién lo reutiliza |
| :--- | :--- | :--- |
| `Unimar.Xms.Domain` | Objetos de valor (`AdapterCode`, `ErpCodigo`, `TransactionId`, `OrderVersion`) y modelos de la correlación y del resultado; sin EF ni Kafka | Todo XMS |
| `Unimar.Xms.Application` | Caso de uso `ProcessOrderMessage`, puertos y comportamientos de la tubería (guarda de versión, resolución del resultado) | Todo XMS |
| `Unimar.Xms.Infrastructure` | Consumidor Kafka, inbox y almacén de versión, outbox y relay, repositorios, observabilidad | Todo XMS |
| `Unimar.Xms.Presentation` | Host, bootstrapping por bloques, salud, consumidor hospedado; raíz de composición | Todo XMS |
| `Unimar.Xms.Adapters.Common` | Gestor de sesión genérico, cliente HTTP resiliente, clasificador de errores base, homologador genérico | Todos los adaptadores |
| `Unimar.Xms.Adapters.Lgw` | Lo común a todo LOGAWARE: sesión LO-01, comprobación del cliente CLI-01, clasificador propio | `LGW-ORT-06` hoy; `LGW-ORT-03` y `LGW-ORT-07` mañana |
| `Unimar.Xms.Adapters.Lgw.Ort06` | Solo lo propio de ORT-06: traductor, especificaciones de validación, contrato y registro del código | Nadie más |

**Puertos** (pequeños, por rol; los nombres son los del código, _enmienda v0.2.3_): los siete de la tubería (`IOrderValidator`, `IOrderHomologator`, `IProviderPrecheck`, `IOrderTranslator`, `IProviderSession`, `IProviderGateway`, `IErrorClassifier`), `IResultPublisher` (acuse y rechazo por outbox), `ICorrelationStore`, `IEquivalenceCatalog` y `ILocationDirectory` (equivalencias de XMS y lugares de MDM, D-011) e `ICircuitBreaker`; el inbox es el del bloque de mensajería, sustituido por el de XMS (D-027). Ninguno expone tipos de Kafka, EF, HTTP ni Polly ([ISP y DIP](#63-diseño-de-componentes-y-patrones)).

### 6.3 Diseño de componentes y patrones

Criterio de abstracción (skill `diseno-de-codigo`, criterio, no norma): una pieza se escribe en el adaptador y solo sube a un nivel más general cuando la necesita un segundo adaptador; la interfaz con una sola implementación se admite en **fronteras de E/S, de módulo y entre equipos**, y en ninguna otra parte. Los umbrales de [ADR-0056](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0056-convenciones-nombre-diseno-empresarial.es.md) D4 rigen como `bloquea`.

| Patrón | Dónde | Por qué (el problema real que resuelve) | Principio |
| :--- | :--- | :--- | :--- |
| **Anti-Corruption Layer y Translator** | `Adapters.Lgw.Ort06` | El formato de ORT-06 (nombres de maestros, fechas en hora local de Lima, 95 campos) no puede salir del adaptador ni contaminar a SIL ([D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales), [ADR-0097](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0097-integracion-entre-sistemas-suite-eventos-xms.es.md)) | SRP, DIP |
| **Pipeline / Chain of Responsibility** | Tubería de cinco pasos | Pasos ordenados, componibles y probables solos; un paso que falla corta la cadena con su destino de error | SRP, OCP |
| **Specification** | Validación previa (R-05, R-06, R-09, R-14) | Reglas pequeñas (dato obligatorio, fechas coherentes, peso y volumen > 0, RUC válido) que se combinan, se prueban una a una y se reutilizan | SRP, OCP |
| **Strategy** | Alta o reenvío frente a anulación (`IActionTranslation`); clasificación de errores (`IErrorClassifier`) | Variar la regla sin tocar al llamante; el clasificador cambia cuando LogAware entregue el catálogo de errores (B-08) | OCP, LSP |
| **Decorator** (el registro de cada paso es `LoggerAspect` de `Unimar.Shells.Net.Aop` por proxy; la etapa y las métricas son `[StageAspect]` y `AopMetrics` de la shell, [D-044](../../DECISIONS.md#decisiones-locales); el span con el adaptador y el circuit breaker siguen como comportamientos propios `IPipelineBehavior`) | Registro, medición y circuit breaker alrededor de cada paso | Las preocupaciones transversales quedan fuera de la lógica. **El decorador enriquece y no registra el error**: el único registro lo emite el borde (el consumidor), una sola vez (ADR-0096 §2.5; CA-XMS-024). El reintento **no** es de la tubería: es el reintento en sitio del bloque de mensajería (D-008) | SRP |
| **Ciclo de vida común del adaptador** | `AdapterRuntime` y `OrderProcessor` (leer, ejecutar la tubería, resolver) | Lo común una vez, y lo propio de cada adaptador en su módulo, por composición de puertos. **No hay clase base ni Template Method**: la regla de tres no se ha cumplido | SRP |
| **Factory y registro por `AdapterCode`** | Arranque | Resolver el adaptador por su código sin `switch` por sistema; el host exige el registro y una prueba lo verifica ([D-006](../../DECISIONS.md#decisiones-locales)) | OCP |
| **Circuit Breaker** (shell `Unimar.Shells.Net.Resilience`, `IKeyedCircuitBreaker`, D-045) | La llamada HTTP de `IProviderGateway` (en LGW, el transporte protege cada llamada real) y, en el eco, los pasos que llaman al tercero | Una caída de LOGAWARE no tumba a otros adaptadores. **No hay bulkhead** (el limitador de llamadas controla la tasa, no la concurrencia, D-033) **ni reintento propio de la tubería** (el reintento es del bloque de mensajería, D-008). La clave es el código del adaptador y la librería de fondo es Polly, la de la fila del [stack autorizado de .NET](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/stack-tecnologico-autorizado-dotnet.es.md), con la decisión de [ADR-0216](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0216-la-resiliencia-dotnet-se-decide-por-primera-vez.es.md) (`Aceptado`). **El estado del circuito vive en memoria** (una réplica activa por adaptador): es la regla de ADR-0216 D3 y la contradicción con ADR-0011 punto 1 la lleva G-443 de `unimar_arch` ([D-045](../../DECISIONS.md#decisiones-locales); antes, divergencia declarada en [ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md), [D-010](../../DECISIONS.md#decisiones-locales)) | DIP |
| **Outbox** | Salida del acuse y del rechazo | Guardar el resultado y publicarlo no puede divergir: se escribe en la misma transacción que el efecto ([ADR-0033](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0033-patron-transactional-outbox.es.md)) | — |
| **Inbox / Idempotent Receiver** | Entrada de EV-06 | El bus entrega al menos una vez: la marca de procesado se confirma en la misma transacción que el efecto, con clave `(consumidor, id del evento)` | — |
| **Value Object** (`sealed class` que hereda de `ValueObject<TValue>` de `Unimar.Shells.Net.Ddd`, ADR-0247 §2.4.1; [D-041](../../DECISIONS.md#decisiones-locales)) | `AdapterCode`, `OrderId`, `ErpCodigo`, `TransactionId`, `OrderVersion` | Validez desde la construcción (longitud ≤ 20 del `erpCodigo`, formato del código), con `Create` que devuelve `Result` | SRP |
| **Repository** | Correlación, versión, homologación, configuración | Persistencia detrás de un puerto; las equivalencias son de XMS y los datos de lugar se proyectan desde MDM, tras `IEquivalenceCatalog` e `ILocationDirectory` (D-011) | DIP |
| **Single-flight** (propuesta) | `SessionTokenProvider` (shell `Sessions`, D-047; una sesión por adaptador registrada en el contenedor con el código como nombre, D-049) | Un solo inicio de sesión a la vez aunque lleguen varias órdenes con el token por renovar (CA-XMS-012) | — |

**SOLID, aplicado y no recitado.**

- **SRP:** traducir, validar, homologar, autenticar, llamar, clasificar y publicar son piezas separadas; cada una cambia por un solo actor (el contrato de ORT-06, la regla de homologación, la política de sesión).
- **OCP (acotado):** un adaptador nuevo se añade con un proyecto, **una fila en el catálogo** (`AdapterCatalog`, en `Application`), **una línea en el host** (`AdaptersBootstrapper`) y **una `ProjectReference`** en `Presentation`; no cambia la tubería ni los otros adaptadores, pero sí toca esas tres líneas del núcleo y del host (la regla «fila antes que proyecto» es deliberada).
- **LSP:** todo adaptador cumple el mismo contrato de puertos; el núcleo no pregunta qué adaptador es, y los dobles de prueba (el adaptador de eco, el simulador) cumplen el mismo contrato que el real.
- **ISP:** puertos por rol del cliente, no una interfaz gorda `IAdapter`.
- **DIP:** `Application` posee sus puertos y habla su idioma; Kafka, EF, HTTP y Polly viven en `Infrastructure` y en los adaptadores.

### 6.4 Modelo de datos conceptual

Cuatro esquemas por contexto en SQL Server, sin claves foráneas entre ellos ([ADR-0031](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0031-esquema-por-contexto-catalogo-eventos-dominio.es.md); por contexto significa que cada esquema tiene su dueño y sus migraciones). Los nombres de esquema y de columna son **propuesta**: este es el modelo conceptual, no el físico, y lo que el paquete de outbox ([ADR-0254](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0254-el-cliente-kafka-de-dotnet-es-confluent-kafka-tras-un-puerto.es.md)) fija en sus tablas manda sobre este dibujo. Las líneas continuas son relaciones **dentro** de un esquema; las punteadas son referencias lógicas **sin clave foránea**.

```mermaid
erDiagram
    ORDER_STATE ||--o{ CORRELATION_ENTRY : "registra"
    HOMOLOGATION_ENTRY ||--o| LOCATION_DETAIL : "detalla"
    INBOX_EVENT ||..o{ CORRELATION_ENTRY : "origina sin FK"
    CORRELATION_ENTRY ||..o{ OUTBOX_EVENT : "publica sin FK"
    ADAPTER_SETTING }o..o{ ORDER_STATE : "configura por codigo sin FK"
    HOMOLOGATION_ENTRY }o..o{ ORDER_STATE : "traduce por codigo sin FK"

    ORDER_STATE {
        string adapter_code PK
        string erp_codigo PK
        string ort_number
        int last_version_resolved
        string last_outcome
        datetime created_at
        datetime updated_at
    }
    CORRELATION_ENTRY {
        bigint id PK
        string adapter_code
        string erp_codigo
        string transaction_id
        string action
        int order_version
        string outcome
        string ort_number
        datetime occurred_at
    }
    INBOX_EVENT {
        string consumer PK
        string event_id PK
        string partition_key
        datetime received_at
        string result
    }
    OUTBOX_EVENT {
        bigint id PK
        bigint sequence
        string topic
        string record_key
        string ce_type
        string state
        datetime created_at
        datetime published_at
    }
    HOMOLOGATION_ENTRY {
        bigint id PK
        string adapter_code
        string catalog
        string source_value
        string target_name
        string target_erp_code
        bool active
    }
    LOCATION_DETAIL {
        bigint entry_id PK
        string address
        string ubigeo
        decimal latitude
        decimal longitude
    }
    ADAPTER_SETTING {
        string adapter_code PK
        string setting_key PK
        string setting_value
        string secret_ref
    }
```

| Esquema (propuesta) | Tablas | Qué guarda | Requisito |
| :--- | :--- | :--- | :--- |
| `xms_correlation` | `order_state`, `correlation_entry` | **Una fila por orden y adaptador** con la última versión resuelta (aceptada **o** rechazada) y el número de ORT; **una fila por acción** con su `transactionId`, versión, resultado y hora. El `transactionId` es por acción, no por orden (RN-XMS-03), y por eso son dos tablas | RF-XMS-002, 014; RN-XMS-13 |
| `xms_messaging` | `inbox_event`, `outbox_event` | Inbox con clave `(consumidor, id del evento)` y outbox con secuencia, clave, `ce_type` y estado; la forma de ambos la fija el paquete de mensajería | RF-XMS-001, 009, 010; RNF-XMS-02 |
| `xms_homologation` | `homologation_entry`, `location_detail` | Equivalencia SIL → LOGAWARE por catálogo (ubicación, tipo de servicio, tipo y categoría de carga, unidad, centro de costo). La ubicación lleva además dirección, UBIGEO, latitud y longitud exactos (R-07). **Dueño repartido ([D-011](../../DECISIONS.md#decisiones-locales), TN-XMS-01 resuelto)**: las equivalencias SIL → LOGAWARE son de XMS; los datos de lugar (dirección, UBIGEO, coordenadas) son de MDM y XMS los **proyecta** de lo que MDM publique, sin copiarlos a mano; todo detrás de `IEquivalenceCatalog` e `ILocationDirectory` | RF-XMS-004; RN-XMS-07 |
| `xms_config` | `adapter_setting` | Opciones por adaptador y por entorno (una BD por entorno, sin columna de entorno). Los secretos viajan como **referencia** (`secret_ref`), nunca como valor | RNF-XMS-07 |

- **No hay tabla de sesión.** El token de LOGAWARE vive solo en memoria del proceso: persistirlo ampliaría la superficie de un secreto sin ganar nada, porque reiniciar solo cuesta un inicio de sesión. Si la pregunta 3 del token (¿un inicio de sesión invalida el anterior?) resulta afirmativa y se despliega más de una réplica, la sesión pasa a un almacén compartido o el consumo se concentra en una réplica; decisión pendiente (P-04). Mientras tanto, el consumo ya está concentrado en una réplica por adaptador por un candado de líder ([D-036](../../DECISIONS.md#decisiones-locales)): P-04 sigue abierto y por eso solo un líder consume.
- **No hay tabla de cola de errores.** La cola es el topic `dlq.<grupo>` ([ADR-0249 D10](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md)); la cabecera de cada mensaje lleva el error, el grupo, los intentos y la traza.
- **La caché de CLI-01** (R-09, diaria) vive en memoria del proceso (propuesta); si el volumen exigiera persistirla, se añade una tabla sin tocar el resto.
- **Por qué la versión guarda también el rechazo.** Si la versión 2 fue rechazada y luego llega tarde la versión 1, la 1 debe descartarse igual: el guardián compara contra la **última versión resuelta**, no solo contra la última aceptada.
- **Retención.** Ni el outbox ni el inbox ni la correlación declaran retención hoy (RB-09). Es deuda, no omisión: ver §12.
- **Datos de prueba.** Las semillas cubren todos los casos (todas las homologaciones, con equivalencia y sin ella, cada resultado y la DLQ), coherentes y realistas, y son parte del terminado de cada paso del plan.

### 6.5 Contratos a nivel de diseño

> **Nota (2026-12-01):** la integración con SIL se cortó a sus contratos reales ([D-055](../../DECISIONS.md#decisiones-locales) a [D-058](../../DECISIONS.md#decisiones-locales)): la entrada es `ServiceOrderSent` en `sil.job.event`, la salida el acuse de ADR-0304 en `xms.tms-order.event` ([AsyncAPI](./asyncapi-acuse-tms-xms-001.yaml)) y la anulación es síncrona ([OpenAPI](./openapi-anulacion-tms-xms-001.yaml)). Las menciones a `sil.solicitud.evento` y `xms.entrega-orden-transporte.evento` de este documento quedan como historia del diseño.


Esta sección fija **qué lleva** cada contrato y **qué falta por validar**. Los contratos formales (AsyncAPI de los mensajes y la especificación campo a campo hacia ORT-06) son entregables pendientes (§6.5.4). [ADR-0212](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0212-el-contrato-de-integracion-vive-en-el-repositorio-de-su-emisor.es.md) (`Borrador`, no vincula) recomienda que el contrato viva en el repositorio del emisor: el de entrada, en el de SIL; el de salida, en este.

#### 6.5.1 Evento de entrada: EV-06 de SIL

SIL lo define; XMS es **consumidor**. Todo lo que sigue sale de lo que SIL ya fijó o de lo que el PRD exige que SIL entregue (SP-XMS-01) y **no inventa campos**: el contenido físico de la orden depende del modelo de datos de SIL, que sigue «por identificar» (B-04), y de [PRD-SIL-002](https://github.com/unimar-peru/unimar-scm/blob/develop/docs/01-concepcion/prd-sil-002.es.md).

| Elemento | Qué lleva | Fuente | Estado |
| :--- | :--- | :--- | :--- |
| Topic y tipo | **Propuesta a SIL:** `sil.solicitud.evento` (tipo `evento`, orden por clave; el agregado raíz de SIL es la Solicitud, [ADR-0249 D4](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md)). XMS lo lee con el grupo `xms-lgw-ort-06` (uno por adaptador) | [ADR-SIL-001 D5](https://github.com/unimar-peru/unimar-scm/blob/develop/reference/architecture/adrs/SIL-001-integracion-sil-tms-logaware.es.md) (`Borrador`) | Hoy SIL no declara ningún topic `sil.*`; **lo fija SIL** como emisor; por validar |
| Clave del registro | Identificador de la orden (id de la solicitud de SIL); nunca nula; una orden por solicitud, sin N.° de contenedor | [D-045](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales); ADR-0249 D4 | Decidido por SIL; debe coincidir con el `erpCodigo` o derivarse de él (TN-XMS-02, SP-XMS-02) |
| Identificador del evento | `ce_id` único por evento, base del inbox | ADR-SIL-001 D4 (`Borrador`); ADR-0249 D6 | Por validar con SIL |
| Versión de la orden | Entero o marca **comparable** entre mensajes de la misma orden; si falta, RF-XMS-002 no puede cumplirse | PRD-SIL-002 RF-ORT-010; SP-XMS-01; B-09 | **Por validar**: dónde viaja (cabecera o cuerpo) y de qué tipo |
| `transactionId` | Acompaña la acción; el del mensaje de SIL se **adopta**, nunca se regenera, y solo se acuña si falta (ADR-0096 §2.1 regla 5); por HTTP XMS **acuña** el suyo y el de fuera queda como `parentTransactionId` (ADR-0284 D2, D-040) | RN-XMS-14; PRD-SIL-002 RF-ORT-013 | Por validar el soporte: cabecera `traceparent`/`baggage` con `unimar.transaction.id` (propuesta) |
| `erpCodigo` | N.° de solicitud, máximo 20 caracteres, con o sin prefijo de sociedad | RN-XMS-03; R-01; SP-XMS-02 | **Formato por decidir** (TN-XMS-02) |
| Acción | Alta, cambio o anulación. ORT-06 distingue solo la anulación (evento «C», F-027); alta y reenvío son la misma llamada con el mismo `erpCodigo` | R-02; F-027 | **Por validar cómo marca SIL la anulación**: ADR-SIL-001 D2 habla de una versión «retirada» (`Borrador`) |
| `ce_type` | Patrón `<sistema>.<agregado>.<hecho>` del estándar. **Propuesta a SIL:** `sil.solicitud.orden-transporte-emitida` (alta y reenvío versionado) y `sil.solicitud.orden-transporte-anulada`; son nombres de ejemplo que SIL fija | ADR-0249 D6 (`Aceptado`) | Valores por fijar por SIL; XMS filtra por `ce_type` exacto e ignora y confirma el resto, de modo que otros hechos futuros de la Solicitud no lo rompen |
| Contenido de la orden | **Categorías** que el adaptador necesita, no nombres de campo: cliente (RUC), tipo de servicio, ubicaciones (depósito temporal, lugar de llenado, puerto con su institución portuaria), tipo y categoría de carga, unidad y cantidad, booking y expediente como referencia, fechas y ventanas, peso y volumen | Reglas R-03 a R-09 y R-14; PRD-XMS-001 RF-XMS-003 a 005 | **Campos físicos por validar** con PRD-SIL-002 y B-04; «Campo SIL» está por identificar en todo el Excel |
| Envío en UTC | SIL emite el instante; el adaptador lo convierte a hora local de Lima (propuesta) | TN-XMS-06; R-06; B-18 | Sin confirmar con LogAware |

**Lo que XMS exige de este contrato** para poder cumplir sus requisitos: clave igual al identificador de la orden, `ce_id` único, versión comparable, `erpCodigo` estable, `transactionId` y una marca inequívoca de anulación. Si SIL no entrega alguna, el requisito asociado no es verificable (RF-XMS-002, RF-XMS-006, RF-XMS-015).

#### 6.5.2 Eventos de salida de XMS: acuse y rechazo

Son **hechos ya ocurridos** que XMS publica y SIL consume; la verdad de la orden sigue en SIL. El topic y los tipos están **decididos** ([D-009](../../DECISIONS.md#decisiones-locales)); falta el registro del agregado en el catálogo de eventos de la suite ([ADR-0249 D15](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md)): sin esa fila la plataforma no aplica el topic ni su ACL.

| Elemento | Acuse | Rechazo |
| :--- | :--- | :--- |
| Qué dice | LOGAWARE aceptó la orden | La orden no se envió o LOGAWARE la rechazó |
| Lleva | `erpCodigo`, número de ORT (10 caracteres según el PDF v3; B-15 por confirmar), versión resuelta, `transactionId`, hora | `erpCodigo`, versión resuelta, `transactionId`, hora, **origen** (`xms-validation`, `xms-homologation` o `provider`, valores cerrados) y **lista de errores** (`errors[]`: `code`, `field` opcional y `message`), conservando `reasonCode` y `reason`; **propuesta a SIL** ([D-031](../../DECISIONS.md#decisiones-locales), cuerpo en el [contrato](./contrato-lgw-ort06-xms-001.es.md)) |
| Sin número de ORT | Se publica igual **y se alerta** (RN-XMS-12, CA-XMS-016) | — |
| Topic | `xms.entrega-orden-transporte.evento` | Ídem |
| Clave del registro | Identificador de la orden (la misma que la de entrada); nunca nula | Ídem |
| Sobre | CloudEvents **binario**: `ce_id`, `ce_source`, `ce_type`, `ce_time`; clave del registro igual a la del agregado; Trace Context y `unimar.transaction.id` en cabeceras; `unimar.adapter.code` (propuesta de §10.3) en el mensaje; **sin credencial ni PII** | Ídem |
| `ce_type` | `xms.entrega-orden-transporte.aceptada` | `xms.entrega-orden-transporte.rechazada` |

**Topic y agregado (decidido, D-009).** [ADR-0249 D4](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) fija que el segundo segmento del topic es **el agregado raíz** cuyo identificador es la clave. `lgw-ort-06` no es un agregado, así que el adaptador no va en el topic.

| Elemento | Decisión |
| :--- | :--- |
| Topic | `xms.entrega-orden-transporte.evento`: tipo `evento` (borrado por tiempo, retención ≥ 7 días); es la respuesta de XMS a SIL, hechos ya ocurridos, y no hay copia maestra que justifique un topic `estado` |
| Adaptador | Atributo `unimar.adapter.code` (`LGW-ORT-06`) en el mensaje: un solo topic sirve a todo TMS futuro y SIL se suscribe una vez |
| Consumidor de SIL | Grupo `sil-resultado-entrega-orden` (`<sistema>-<propósito>`, con orden por clave) |
| Dueño | XMS; solo el dueño escribe en sus topics (D4, D12). XMS **nunca** escribe en `sil.*` |
| Descartado | `xms.lgw-ort-06.evento` (el segundo segmento no es un agregado, contradice D4 y multiplica topics por adaptador); `sil.*` escrito por XMS (rompe «solo el dueño escribe») |

El nombre del agregado «entrega-orden-transporte» no tiene ADR: se registra con sus dos hechos en el catálogo de eventos (D15). Si un TMS futuro consumiera la misma orden, el ruteo por adaptador se resolvería con un atributo o un `ce_type` de SIL; queda abierto. El atributo `unimar.adapter.code` depende de la propuesta a `unimar_arch` de §10.3.

#### 6.5.3 Reintento en sitio, DLQ y ADR-0249 D10 (decidido)

El PRD pide «espera creciente». El texto aceptado de ADR-0249 D10 distingue:

| Consumidor | Reintento según D10 | Consecuencia para XMS |
| :--- | :--- | :--- |
| **Con orden por clave** | **En sitio**, con espera creciente y techo; la partición se pausa; reenviar a un topic de reintento rompería el orden de esa clave. Agotado el techo, a `dlq.<grupo>` con alerta inmediata; la partición sigue | XMS consume con clave = id de la orden: **aplica esta fila** |
| Sin orden | Escalonado por topics `reintento.<grupo>.1m`, `.10m`, `.1h` | No aplica a este consumidor |

**Decisión ([D-008](../../DECISIONS.md#decisiones-locales), P-02 cerrado):** reintento en sitio, sin topics `reintento.*`. Un topic de reintento dejaría que la versión 3 de una orden adelantara a la 2, y LOGAWARE sobrescribe por `erpCodigo`; la guarda de versión lo evitaría, pero D10 lo prohíbe igual y no hay dolor medido que justifique una excepción. Reglas de diseño:

- **Techo:** el piso del estándar (ADR-0249 D10 y ADR-0036 reglas 3 y 4) es tres reintentos con espera creciente y a la DLQ al cuarto fallo, con alerta con DLQ > 0. XMS lo cumple y lo acota además **por tiempo por orden**, por debajo de `max.poll.interval.ms`, para que el cliente Kafka no dé al consumidor por muerto. Valor propuesto: del orden de 5 minutos, **por medir** contra el simulador.
- **Mecánica obligatoria:** se **pausa la partición y se sigue llamando a `poll`**. Una espera bloqueante sin `poll` provoca rebalance y duplicados.
- **El circuit breaker se acopla al consumo:** con el circuito abierto se pausan **todas** las particiones y se reanuda en semiabierto, sin gastar presupuesto de reintento.
- **Un fallo de infraestructura no cuenta contra el techo de la orden** (circuito abierto, 5xx o tiempo agotado generalizado): si contara, una caída de media hora vaciaría el backlog en la DLQ. Solo cuenta el fallo propio de la orden (tiempo agotado o 5xx solo con su carga).
- **El rechazo de negocio no se reintenta:** el clasificador lo publica a SIL y confirma el offset. Solo la falla técnica llega a la DLQ.
- **Tras la DLQ la partición sigue.** Es seguro porque el inbox con guarda de versión descarta una versión 2 reprocesada después de una 3.
- **La DLQ** es `dlq.xms-lgw-ort-06` (30 días, por grupo de consumo); su mensaje lleva error, grupo, intentos y traza. El reproceso (redrive) es seguro **solo porque** el adaptador es idempotente; se hace con la herramienta de operación `scripts/ops/reprocesar-dlq.sh` y lo hace operación de TI ([D-032](../../DECISIONS.md#decisiones-locales)); el umbral de alerta y la guardia siguen por decidir (RR-XMS-07; P-06).
- **Particiones (propuesta a SIL, que fija el topic):** 6, fijadas al crear. Reducen el radio de una orden atascada; el volumen **no está medido**.

**Riesgo residual (RB-04):** una orden envenenada demora a las de su misma partición hasta agotar su techo. Es el coste conocido del orden por clave. Mitigación: alerta por lag y por edad del mensaje más antiguo. Con LOGAWARE caído, pausar no pierde nada: el topic de SIL es la cola (retención ≥ 7 días).

#### 6.5.4 Contrato hacia ORT-06 (reglas de mapeo) y entregables pendientes

El contrato completo (95 campos, tipos, longitudes, obligatoriedad, origen en SIL y valor por defecto) **no se reproduce aquí**: es un documento de diseño propio, pendiente. Este Blueprint resume las 16 reglas del Excel que gobiernan el traductor y los puertos:

| Regla | Qué impone al diseño | Componente |
| :--- | :--- | :--- |
| R-01 Identidad | `erpCodigo` = N.° de solicitud, máximo 20 caracteres, nunca se reutiliza; reenviar actualiza, un código nuevo crea | `ErpCodigo`, `Ort06Translator` |
| R-02 Acción | Alta o cambio antes de planificar: reenvío completo con el mismo código; anulación: la orden íntegra con el evento «C»; si la orden ya está planificada, LOGAWARE rechaza y **no se reintenta** (la «tarea para el Coordinador» del Excel contradice D-019: TN-XMS-04) | `Strategy` de acción, `IErrorClassifier` |
| R-03 Tramos | SIL no define planes: XMS arma **siempre** dos tramos (tramo 1: depósito temporal → lugar de llenado; tramo 2: lugar de llenado → puerto de embarque con su institución portuaria). La plantilla la elige `Unimar.Shells.Net.Factory` por el modelo homologado de la orden (tipo de operación y clase de carga) y el traductor exige exactamente una: cero es un rechazo previo `ort06.operation.unsupported`, más de una es una falla de configuración. Hoy: `EXPO` con contenedores → `ExportFclTemplate` (D-052, propuesta) | `RouteTemplateSelector`, `Ort06RouteRules`, `IRouteTemplate` |
| R-04 Líneas de carga | **Actualizada (D-069):** los contenedores a mover manifestados en la OTR, una línea por tipo y clase de contenedor en cada tramo: «Contenedor {ISO} Vacio» en el tramo 1 y «Contenedor {ISO} Lleno» en el tramo 2. `cargas[]` es la suma por nombre de `planes[].cargas[]`, porque LOGAWARE rechaza la orden si no cuadra ([contrato](./contrato-lgw-ort06-xms-001.es.md), discrepancia 20) | `CargoLines` |
| R-05 Peso y volumen | Mayores que cero; peso estimado del lleno y volumen por tipo de contenedor si falta el declarado, y peso del vacío por tipo, con marca «Peso estimado» (dónde se aplica, TN-XMS-05) | Especificación, valor por defecto |
| R-06 Fechas | Hora local de Lima sin zona, dos formatos según el campo (B-18); coherencia retiro < llenado < ingreso a puerto ≤ cut-off; tolerancia de ventana configurable (60 minutos por defecto, propuesta) | Especificación, conversión de huso |
| R-07 Ubicaciones | Equivalencia obligatoria; siempre el mismo nombre y la misma dirección exactos, con UBIGEO, latitud y longitud | `ILocationDirectory`, `location_detail` |
| R-08 Catálogos | Tipo de servicio, unidad y centro de costo por tabla; sin equivalencia no se envía (la única defensa contra duplicados, B-17). Categoría y tipo de carga viajan con el código y el nombre de SIL, y su equivalencia es opcional ([D-073](../../DECISIONS.md#decisiones-locales); [contrato](./contrato-lgw-ort06-xms-001.es.md), sección 2) | `IEquivalenceCatalog` |
| R-09 Cliente | RUC de 11 dígitos con dígito verificador y existencia en LOGAWARE (CLI-01, caché diaria) | `CustomerChecker` |
| R-10 Datos adicionales | Viajan siempre `dato01` a `dato17`, registrados en el TMS; el dato que falta, vacío. `dato01` (aduana, por puerto de embarque) y `dato02` (régimen, por tipo de operación) salen de códigos fijos en la configuración; sin código, rechazo previo. `dato18` y `dato19` quedan apagados, **propuesta** (B-01) ([contrato](./contrato-lgw-ort06-xms-001.es.md), sección 2) | `AdditionalDataMapper`, `Ort06Specifications`, `Ort06Options` |
| R-11 Normalización | Recorte de espacios, mayúsculas donde corresponde, sin caracteres de control, longitudes máximas por confirmar | `Ort06Translator` |
| R-12 Adjuntos | ORT-07 después del OK de ORT-06 | **Fuera de alcance** (PRD posterior) |
| R-13 Sede | El centro de costo hace de sede; CeBe y sociedad sin campo destino | Homologación; por validar (B-05) |
| R-14 Validación previa | Campos obligatorios, homologaciones, fechas, peso y volumen **antes** de llamar; un error no consume la API | Tubería: `Validate` |
| R-15 Trazabilidad | Tabla de correlación alimentada con la respuesta de ORT-06; la conciliación por ORT-03 es del retorno | `xms_correlation` |
| R-16 Obligatorios nuevos | `ftlltl`, `valor`, categoría, prioridad, `puntoaPunto`, `entregaTotalUnViaje`: quién pone los valores por defecto, por decidir (TN-XMS-05) | Por decidir |

**Entregables pendientes (no se redactan aquí):**

1. **Contrato de ORT-06 campo a campo** (95 campos; Excel, hoja 4): bloqueado por el Swagger y «Datos adicionales» de LogAware (B-01, B-02).
2. **Contrato AsyncAPI del evento de entrada** (EV-06, del emisor SIL) y **del resultado** (acuse y rechazo, de XMS), con su `ce_type` y su esquema.
3. **Historia funcional [`FS-XMS-001`](./historia-funcional-xms-001.es.md)**: sigue como plantilla del alta («Bórrame y redactá»).
4. **Catálogo de errores de ORT-06** y clasificador (B-08), cuando LogAware lo entregue.
5. **Runbook de operación** y de la cola de errores (RR-XMS-07), en el paso 2e del plan.

---

## 7. Vista en Ejecución (flujos clave)

Las cinco secuencias usan los mismos participantes: SIL publica por outbox y relay propios; el consumidor de XMS lleva el inbox; la tubería es el adaptador. **Todo reintento repite la llamada con el mismo `erpCodigo`**, de modo que ORT-06 actualiza y no crea.

### 7.1 Camino feliz

Cubre RF-XMS-001, 003, 004, 005, 007, 008, 009, 014 y 015 (CA-XMS-001, 008, 015, 021 a 023).

```mermaid
sequenceDiagram
    autonumber
    participant SIL as SIL
    participant KFK as Kafka
    participant CON as Consumidor de XMS
    participant PIP as Tubería LGW-ORT-06
    participant LGW as LOGAWARE
    participant DB as SQL Server
    participant RLY as Relay del outbox

    SIL->>KFK: EV-06 con clave = id de la orden, versión n y transactionId
    KFK->>CON: entrega al menos una vez
    CON->>DB: primera transacción corta: reserva la versión «en curso» (guarda de versión)
    DB-->>CON: versión mayor reservada y confirmada
    CON->>PIP: procesar el mensaje
    PIP->>PIP: validar datos locales y homologar con tablas
    PIP->>LGW: CLI-01 comprobar RUC, con token vigente o LO-01 antes
    LGW-->>PIP: el cliente existe
    PIP->>PIP: traducir a la solicitud ORT-06 con erpCodigo
    PIP->>LGW: ORT-06 con erpCodigo y token
    LGW-->>PIP: aceptada con número de ORT
    PIP->>DB: segunda transacción corta con inbox, correlación del resultado y outbox del acuse
    DB-->>CON: confirmado
    CON->>KFK: confirma el offset
    RLY->>KFK: publica el acuse con la misma clave y el mismo transactionId
    KFK->>SIL: acuse con número de ORT
```

La llamada HTTP queda **fuera** de toda transacción (no hay entrada y salida remota dentro de una transacción de base de datos): la orden se reserva «en curso» en una transacción corta, se llama sin transacción ni conexión de base y el resultado se registra en otra ([D-027](../../DECISIONS.md#decisiones-locales)). El inbox se marca en esta segunda transacción, no en la primera: así, si el proceso cae entre la reserva y el registro, el bus reentrega, la reentrega ve la misma versión «en curso» y la retoma, repite la llamada con el mismo `erpCodigo` y LOGAWARE actualiza igual: la idempotencia de ORT-06 por `erpCodigo` cubre la ventana que ninguna transacción local puede cubrir.

### 7.2 Token vencido: re-autenticación sin que nadie lo note

Cubre RF-XMS-007 (CA-XMS-011 a 013). El token dura 20 minutos y no hay refresh (F-001). Dos mecanismos conviven: **renovación anticipada** (alrededor de 15 minutos, propuesta) y **recuperación reactiva** ante un error de autenticación.

```mermaid
sequenceDiagram
    autonumber
    participant PIP as Tubería LGW-ORT-06
    participant SES as Gestor de sesión
    participant LGW as LOGAWARE

    PIP->>SES: pedir token vigente
    SES-->>PIP: token en memoria, ya vencido en el servidor
    PIP->>LGW: ORT-06 con erpCodigo y token
    LGW-->>PIP: error de autenticación
    PIP->>SES: token inválido, renovar
    SES->>SES: un solo inicio de sesión a la vez, el resto espera
    SES->>LGW: LO-01 con credenciales de sistema
    LGW-->>SES: token nuevo
    SES-->>PIP: token nuevo
    PIP->>LGW: ORT-06 repetida una sola vez con el mismo erpCodigo
    alt LOGAWARE acepta
        LGW-->>PIP: aceptada con número de ORT
    else el error persiste
        LGW-->>PIP: error de autenticación otra vez
        Note over PIP: se trata como falla técnica y sigue el flujo de 7.4
    end
```

**Lo que este diseño no sabe y no inventa** (las cuatro preguntas abiertas a LogAware, de las que depende todo el gestor): (1) qué responde LOGAWARE con un token vencido (código y mensaje): sin esto, el clasificador no puede distinguir «sesión vencida» de otro 401 con certeza; (2) dónde expira el token (si LO-01 devuelve la hora, la renovación anticipada usa ese dato y no una cifra fija); (3) si un nuevo inicio de sesión invalida el token anterior: si es así, **dos réplicas se invalidarían entre sí** (P-04); (4) el límite de llamadas de LO-01. La estrategia dual no depende de la respuesta; sus parámetros viven en configuración.

### 7.3 Rechazo de negocio

Cubre RF-XMS-003, 004 y 010 (CA-XMS-004 a 006, 017). Hay dos orígenes del rechazo y un mismo destino: no se reintenta y vuelve a SIL con sus motivos.

```mermaid
sequenceDiagram
    autonumber
    participant CON as Consumidor de XMS
    participant PIP as Tubería LGW-ORT-06
    participant LGW as LOGAWARE
    participant DB as SQL Server
    participant KFK as Kafka

    CON->>PIP: procesar el mensaje
    alt incumple una especificación o falta una equivalencia
        PIP->>PIP: no se llama a LOGAWARE, el rechazo dice qué dato o equivalencia falta
    else pasa la validación
        PIP->>LGW: ORT-06 con erpCodigo
        LGW-->>PIP: rechazo con motivo de regla, por ejemplo orden ya planificada
        PIP->>PIP: el clasificador lo reconoce como rechazo de negocio
    end
    PIP->>DB: segunda transacción corta con inbox, correlación del resultado y outbox del rechazo
    DB-->>CON: confirmado
    CON->>KFK: confirma el offset
    Note over CON,KFK: el relay publica el rechazo con origen y errores, el mismo transactionId
```

La frontera entre rechazo de negocio y falla técnica depende del catálogo de errores, que no existe (B-08, RR-XMS-06). **Regla de diseño por defecto (propuesta):** solo se trata como rechazo de negocio lo que LOGAWARE responde con un motivo de regla; **ante la duda, falla técnica**, porque reintentar un rechazo cuesta un número de intentos acotado y termina en la DLQ, mientras que descartar una caída pierde la orden.

### 7.4 Falla técnica: reintento, corte automático y DLQ

Cubre RF-XMS-011, 012 y 013 (CA-XMS-018 a 020). Aplica D10 para consumo con orden ([D-008](../../DECISIONS.md#decisiones-locales)): reintento **en sitio**, partición en pausa y `poll` activo; solo cuenta contra el techo el fallo propio de la orden.

```mermaid
sequenceDiagram
    autonumber
    participant CON as Consumidor de XMS
    participant PIP as Tubería LGW-ORT-06
    participant CB as Corte automático
    participant LGW as LOGAWARE
    participant KFK as Kafka

    CON->>PIP: procesar el mensaje
    PIP->>CB: llamar a ORT-06
    CB->>LGW: ORT-06 con erpCodigo
    LGW--xCB: tiempo agotado o error 5xx
    CB-->>PIP: falla técnica
    PIP->>CON: pausar la partición y seguir llamando a poll
    PIP->>PIP: reintento en sitio con espera creciente y jitter
    alt LOGAWARE responde en un reintento
        PIP->>LGW: ORT-06 con el mismo erpCodigo
        LGW-->>PIP: aceptada o rechazo de negocio, sigue 7.1 o 7.3
    else la falla de infraestructura se sostiene
        CB->>CB: el circuito se abre en memoria
        CB-->>CON: pausar todas las particiones, los intentos de la orden no cuentan
        Note over CON,KFK: los mensajes esperan en el topic de SIL sin perderse
        CB->>LGW: sonda con el circuito semiabierto
        LGW-->>CB: responde
        CB-->>CON: reanudar las particiones
    else se agota el techo de reintentos propios de la orden
        PIP->>KFK: copia a dlq.xms-lgw-ort-06 con error, grupo, intentos y traza
        PIP-->>CON: alerta inmediata a soporte, la partición sigue
    end
```

Nada se confirma como entregado ni se descarta. Un mensaje en la DLQ conserva su identificador y su `transactionId`, y el rechazo de negocio nunca llega a ella; reprocesarlo es seguro por la idempotencia del adaptador. La alerta es de **operación técnica** (soporte y TI) y no una tarea de negocio (RN-XMS-15, D-019).

### 7.5 Mensaje obsoleto y mensaje repetido

Cubre RF-XMS-001, 002 y 008 (CA-XMS-002, 003). Son dos casos distintos con dos controles distintos.

```mermaid
sequenceDiagram
    autonumber
    participant KFK as Kafka
    participant CON as Consumidor de XMS
    participant DB as SQL Server
    participant LGW as LOGAWARE

    Note over DB: la última versión resuelta de la orden es 2
    KFK->>CON: versión 1, evento distinto, llega tarde
    CON->>DB: inbox no lo conoce, pero la versión 1 es menor que 2
    DB-->>CON: obsoleto
    CON->>CON: descartar con una línea de registro y confirmar el offset
    Note over CON,LGW: no hay llamada a LOGAWARE y la orden conserva los datos de la versión 2
    KFK->>CON: versión 2, mismo evento entregado otra vez
    CON->>DB: inbox ya tiene este evento
    DB-->>CON: repetido
    CON->>CON: confirmar el offset sin efecto
```

Los dos controles son independientes: el **inbox** responde «¿ya procesé este evento?» (clave `(consumidor, id del evento)`) y la **guarda de versión** responde «¿es más viejo que lo ya resuelto?». Un mensaje de la misma versión ya procesada pero con otro identificador de evento tampoco vuelve a llamar a LOGAWARE (propuesta, RN-XMS-04). Un descarte por obsolescencia no publica resultado hacia SIL: SIL ya tiene una versión posterior, y el descarte queda en el registro con etapa y causa.

---

## 8. Vista de Despliegue

La topología de la fase actual es la del [diagrama de contenedores (§6.1)](#61-contenedores-y-despliegue-lógico): **un proceso `xms-api`, una instancia lógica de SQL Server por entorno y el bus Kafka de la suite**, con el relay como servicio hospedado y el `Migrator` como proceso explícito. La infraestructura real de la suite (zonas, máquinas virtuales, Kafka con Strimzi) la describe [`INF-SUITE-001`](https://github.com/unimar-peru/unimar-scm/blob/develop/docs/02-diseno/infraestructura-despliegue-suite-001.es.md) y no se repite aquí.

- **Entornos:** un clúster Kafka por entorno con los **mismos nombres de topic**, sin prefijo de entorno ([ADR-0249 D12](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md), [ADR-0243](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0243-entornos-de-la-suite-y-promocion-de-despliegues.es.md)); una base por entorno. Hoy todo está en desarrollo: no hay producción aún.
- **Topics como código:** el topic de XMS (`xms.entrega-orden-transporte.evento`) y los `dlq.<grupo>` se declaran en manifiestos del repositorio, sin autocreación, y se revisan en PR; los ACL son de mínimo privilegio: XMS lee el topic de SIL, escribe solo los suyos y usa solo su grupo (ADR-0249 D4, D12).
- **Instancias:** una réplica del host **consume** por adaptador en esta fase: un candado de líder en SQL Server ([D-036](../../DECISIONS.md#decisiones-locales)) lo impone, y una segunda réplica es respaldo en espera, no capacidad. Consumir en más de una depende de la pregunta 3 del token (P-04) y de la condición de salida de [ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md) (el estado del corte automático en memoria).
- **Local:** `dev-infra` de unilog (Kafka, OTel Collector, Tempo, Loki, Prometheus, Grafana) más SQL Server como contenedor aparte; el simulador de LOGAWARE corre aquí y en las pruebas, no en operación.
- **Salud:** `GET /health` y `GET /health/ready`, un `readiness` separado que comprueba la base y, si está configurado, Kafka (propuesta; [D-038](../../DECISIONS.md#decisiones-locales); patrón [CP-03](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/canonical-patterns/dotnet/cp-03-health-checks-readiness.es.md)); la salud de LOGAWARE **no** se acopla a la del host, para que una caída del tercero no reinicie el adaptador.

---

## 9. Conceptos Transversales

| Concepto | Decisión del producto | ADR / Estándar |
| :--- | :--- | :--- |
| Seguridad / AuthZ | XMS no tiene usuarios: es de sistema a sistema. Lo que se autentica son principales de servicio: mTLS hacia Kafka y ACL por topic y grupo; credencial de sistema hacia LOGAWARE (LO-01). UMS no interviene | [ADR-0249 D12](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md); [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| Secretos | **Por referencia**: la configuración guarda `secret_ref`, nunca el valor; el token solo en memoria, sin persistirlo; nada de credenciales en código, registros, trazas, mensajes de rechazo ni DLQ. El almacén de secretos no está elegido (P-07) | S-43; RNF-XMS-07 (propuesta) |
| Dato personal | La orden trae contactos, correos y teléfonos y un RUC que puede ser de persona natural: no llegan al log, a la traza ni a la métrica. Los eventos minimizan datos personales en lugar de cifrarlos por campo; el sanitizador se reutiliza de unilog | S-34; [ADR-0065](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0065-pipeline-serilog-seguro-pii-dotnet.es.md); ADR-0249 D12 |
| Observabilidad | **Contrato:** `transactionId` adoptado del mensaje de SIL y acuñado por XMS por HTTP (en `unimar.transaction.id`), `traceId` y `spanId` del Trace Context, `unimar.stage` con la etapa de la tubería y `service.name` = `xms-acl`. **Una sola línea de error** por fallo, con etapa y causa probable, emitida por el borde (el consumidor), nunca por log-and-throw. **Propuesta (no estándar):** `unimar.adapter.code`, `unimar.adapter.family` y `unimar.adapter.system` en cada registro, traza, métrica y fila de correlación, para filtrar por `LGW-ORT-06`, `LGW-ORT` o `LGW`; hoy ADR-0096 §2.1 no los incluye | [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md), [ADR-0284](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0284-el-transaction-id-lo-acuna-el-primer-servidor-de-la-suite-y-no-se-adopta-nada-que-llegue-de-fuera.es.md); [D-006](../../DECISIONS.md#decisiones-locales) |
| Trazabilidad hacia LOGAWARE | LOGAWARE **no recibe** el `transactionId`; el enlace con su orden es `erpCodigo` y número de ORT (CA-XMS-025). Llevar el último identificador en «Datos adicionales» es propuesta por confirmar con LogAware (B-01) | RN-XMS-14 |
| Resiliencia | Reintento en sitio con espera creciente y jitter, corte automático por tercero, aislamiento de recursos y cola de errores `dlq.<grupo>` con alerta si > 0; toda llamada saliente con tiempo límite. Estado del circuito **en memoria** tras un puerto (una réplica activa por adaptador, impuesta por el candado de líder, D-036), **divergencia declarada de ADR-0011** ([ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md), D-010). Los valores (intentos, esperas, apertura y cierre del circuito) son **propuesta de Fase 2**, sin fuente | [ADR-0011](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0011-patrones-resiliencia-tolerancia-fallos.es.md) (divergencia), ADR-0036, ADR-0249 D10 |
| Manejo de datos | Esquema por contexto, migraciones por `Migrator` explícito, sin FK cruzadas; la verdad de la orden vive en SIL y XMS guarda solo correlación y estado de entrega | [ADR-0031](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0031-esquema-por-contexto-catalogo-eventos-dominio.es.md) |
| Configuración | Opciones por adaptador bajo `Xms:Adapters:LGW-ORT-06:*` y lo común a todo LOGAWARE bajo `Xms:Adapters:LGW:*` (propuesta); validadas al arrancar, por entorno, sin interfaz (el módulo con interfaz es visión objetivo) | [CAT-XMS-001](./catalogo-adaptadores-xms.es.md) |
| Auditoría | La correlación por acción y el outbox forman el rastro de negocio de cada orden. Una **pista de auditoría append-only** ([ADR-0016](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0016-pista-auditoria-inmutable-negocio.es.md)) no se decide aquí: ¿la correlación debe ser inmutable?, por decidir (P-08) | ADR-0016 |
| Pruebas de arquitectura | Fallan si una capa depende en sentido contrario, si el dominio referencia infraestructura o si un adaptador no tiene su código registrado y convenciones de proyecto, configuración y topics | PLAN-XMS-001; ADR-0056 |
| Declaración de señales y análisis estático | [`DECISIONS.md`](../../DECISIONS.md) declara hoy `no-emite` para las cuatro señales (S-36) y `no-presente` para `dotnet` (S-37): al existir código de XMS, ambas filas deben cambiar en el mismo incremento (RB-11) | ADR-0197, ADR-0210 |

---

## 10. Decisiones Arquitectónicas (registro consolidado)

### 10.1 Decisiones locales de XMS

| Decisión | Resumen | Estado | Aplicabilidad |
| :--- | :--- | :--- | :--- |
| [D-001](../../DECISIONS.md#decisiones-locales) | Alta de `unimar-xms`: satélite `producto`, sigla XMS, .NET 10 bajo `src/` | Vigente | Marco del repositorio |
| [D-003](../../DECISIONS.md#decisiones-locales) | .NET 10 LTS y una sola app `xms-api` con cada adaptador como proyecto; capas con dependencia solo hacia adentro | Vigente | §3, §6.1, §6.2 |
| [D-004](../../DECISIONS.md#decisiones-locales) | Paquetes `Unimar.Shells.Net.*` con las mismas versiones que unilog | Vigente | §3, §6.3 |
| [D-005](../../DECISIONS.md#decisiones-locales) | Simulador propio basado en el PDF v3 y contraste con el sandbox; sin sandbox, «100 % contra simulador, cierre condicional» | Vigente | §6.1, §11 |
| [D-006](../../DECISIONS.md#decisiones-locales) | Codificación de adaptadores `SIS-FAM-NN`; `unimar.adapter.*` es propuesta a `unimar_arch` | Vigente (la extensión del vocabulario es propuesta) | §6.2, §9 |
| [D-008](../../DECISIONS.md#decisiones-locales) | Reintento en sitio (ADR-0249 D10), techo de 3 reintentos más tope de tiempo, DLQ por grupo, sin topics `reintento.*` | Vigente | §6.5.3, §7.4 |
| [D-009](../../DECISIONS.md#decisiones-locales) | Topics por agregado de integración con el adaptador como atributo; entrada propuesta a SIL | Vigente (la entrada es propuesta a SIL) | §6.5.1, §6.5.2 |
| [D-010](../../DECISIONS.md#decisiones-locales) | Circuit breaker en memoria como divergencia de ADR-0011, con [ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md) | Vigente; el ADR local está `Aceptado` desde su fusión en `main` (S-27) | §6.3, §9, T-01 |
| [D-011](../../DECISIONS.md#decisiones-locales) | Homologaciones repartidas; validar y homologar es traducción de frontera (ADR-0097 D3 sin enmienda) | Vigente | §6.4, P-01, P-09 |
| [D-039](../../DECISIONS.md#decisiones-locales) | Enmienda de XMS-001 a v0.2.0, citas retiradas y corrección documental; en lo que respecta a los Value Objects, superada por D-041 | Vigente salvo en lo de los VO | §6.3 |
| [D-043](../../DECISIONS.md#decisiones-locales) | XMS adopta `Unimar.Shells.Net.Aop` 1.0.2 para el registro de cada paso (`LoggerAspect`, sin argumentos); retira D-024 en lo de «sin Aop»; medición, marca de etapa y breaker quedan como desviación temporal | Vigente | §6.3 |
| [D-044](../../DECISIONS.md#decisiones-locales) | XMS sube la familia Aop a 1.1.0: sink `SerilogLogger` de la shell con el `Serilog.ILogger` del host, `[StageAspect]` por paso y métricas `AopMetrics`; retira `XmsAopLogger` y la parte temporal de D-043; `TelemetryBehavior` queda en el span con `unimar.adapter.*` (G-013) | Vigente | §6.3 |
| [D-041](../../DECISIONS.md#decisiones-locales) | Value Objects heredan de `Unimar.Shells.Net.Ddd` (ADR-0247 §2.4.1, ADR-0171 §2.1); `Domain` con un solo paquete; punto abierto sobre FluentValidation y PactNet | Vigente | §6.3 |

### 10.2 Decisiones del estándar que el diseño aplica (`Aceptado`)

Estados leídos en el plugin `unimar-core` 1.116.0 el 2026-11-17 (ADR-0176: confirmar en `main` al aprobar).

| ADR | Decisión | Estado | Aplicabilidad en este producto |
| :--- | :--- | :--- | :--- |
| [ADR-0018](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0018-piramide-pruebas-gates-calidad.es.md) | Pirámide de pruebas y gates de calidad | Aceptado | Cobertura y una prueba por CA |
| [ADR-0031](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0031-esquema-por-contexto-catalogo-eventos-dominio.es.md) | Esquema por contexto | Aceptado | Cuatro esquemas `xms_*`, sin FK cruzadas |
| [ADR-0243](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0243-entornos-de-la-suite-y-promocion-de-despliegues.es.md) | Entornos y promoción | Aceptado | Una base y un clúster por entorno |
| [ADR-0033](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0033-patron-transactional-outbox.es.md) | Transactional Outbox | Aceptado | Salida del acuse y del rechazo |
| [ADR-0036](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0036-estrategia-entrega-bus-mensajes-fifo-dlq.es.md) | Entrega con reintentos y DLQ | Aceptado | Piso de reintentos y alerta con DLQ > 0 |
| [ADR-0041](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0041-arquitectura-backend-canonica-dotnet.es.md) | Arquitectura backend .NET | Aceptado | Capas y runtime |
| [ADR-0047](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0047-patrones-arquitectonicos-monolito-soa-microservicios.es.md) | Monolito, SOA o microservicios | Aceptado | Monolito modular de un host |
| [ADR-0051](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0051-estrategia-motor-base-datos-empresarial.es.md) | Estrategia de motores de base de datos | Aceptado | SQL Server |
| [ADR-0056](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0056-convenciones-nombre-diseno-empresarial.es.md) | Convenciones y umbrales de Clean Code | Aceptado | D3 y D4 como `bloquea` |
| [ADR-0065](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0065-pipeline-serilog-seguro-pii-dotnet.es.md) | Logging seguro de PII | Aceptado | Sanitizador, S-34 |
| [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) | Contrato de trazabilidad funcional | Aceptado | `transactionId`, una línea de error |
| [ADR-0097](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0097-integracion-entre-sistemas-suite-eventos-xms.es.md) | Integración entre sistemas por eventos y XMS | Aceptado | Ruta única, ACL, garantías de entrega |
| [ADR-0171](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0171-familia-shells-net-base-comun-del-backend-dotnet.es.md) | Familia `Unimar.Shells.Net.*` | Aceptado | Base del backend |
| [ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) | Plataforma de eventos Kafka | Aceptado (v1.1.0) | Topics, sobre, clave, outbox, D10, ACL |
| [ADR-0254](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0254-el-cliente-kafka-de-dotnet-es-confluent-kafka-tras-un-puerto.es.md) | `Confluent.Kafka` tras un puerto | Aceptado | Consumidor y relay |
| [ADR-0284](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0284-el-transaction-id-lo-acuna-el-primer-servidor-de-la-suite-y-no-se-adopta-nada-que-llegue-de-fuera.es.md) | Quién acuña el `transactionId` | Aceptado | Adopción dentro de la suite (Kafka); por HTTP XMS acuña (D-040) |
| [ADR-0011](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0011-patrones-resiliencia-tolerancia-fallos.es.md) | Patrones de resiliencia | Aceptado | Corte, reintento y aislamiento. **XMS diverge** en el punto 1 (estado en Redis compartido): ADR-XMS-001, ver T-01 |
| [ADR-0016](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0016-pista-auditoria-inmutable-negocio.es.md) | Pista de auditoría inmutable | Aceptado | Solo como punto abierto P-08 |

### 10.3 Decisiones en borrador (no vinculan) y candidatos a ADR

Un ADR vincula solo si su estado es `Aceptado` (SD-03). Estos no, y el diseño no se apoya en ellos como norma.

| Tema | Estado | Qué hace el diseño | Dónde se decide |
| :--- | :--- | :--- | :--- |
| [ADR-0095](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0095-trazabilidad-transaccional-extremo-a-extremo.es.md) trazabilidad transaccional | `Borrador` | Lo que solo sale de él es propuesta | `unimar_arch` |
| [ADR-0133](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0133-bus-de-eventos-de-la-suite-y-encargo-de-xms.es.md) encargo de XMS | `Borrador` | ADR-0097 lo cita para acotar su D3; **no se usa como norma**: la lectura de D3 se apoya solo en ADR `Aceptado` (P-09 cerrado). Conviene acelerar su aceptación | `unimar_arch` |
| [ADR-0172](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0172-flujo-de-errores-dotnet-result-con-error-estructurado.es.md) `Result` con error estructurado | `Borrador` | Se usa como propuesta de forma de error | `unimar_arch` |
| [ADR-0216](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0216-la-resiliencia-dotnet-se-decide-por-primera-vez.es.md) resiliencia .NET (Polly) | `Borrador` | Polly se usa por la fila del stack autorizado, no por este ADR | `unimar_arch` |
| [ADR-0212](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0212-el-contrato-de-integracion-vive-en-el-repositorio-de-su-emisor.es.md) contrato en el repo del emisor | `Borrador` | Recomendación de organización, no norma | `unimar_arch` |
| ADR-SIL-001, 004 y 006 | `Borrador` | Describen lo que SIL emite (EV-06); XMS lo trata como contrato por validar | `unimar-scm` |
| **Candidato:** `unimar.adapter.code`, `.family`, `.system` en el vocabulario de ADR-0096 §2.1 | Propuesta | Convención local marcada propuesta | Enmienda o ADR nuevo en `unimar_arch`, no desde aquí |
| **Candidato:** registro del agregado `entrega-orden-transporte` y sus dos hechos | Decidido el topic (D-009); falta el registro | Topic `xms.entrega-orden-transporte.evento` (§6.5.2) | Catálogo de eventos, ADR-0249 D15 |
| **Candidato:** política de sesión con LOGAWARE | Propuesta | §7.2; depende de las cuatro preguntas | ADR local en `unimar_arch` si se vuelve norma |
| **Candidato:** aceptar ADR-0216 y enmendar ADR-0011 para el stack .NET | Propuesta | Elimina la divergencia de D-010 si se acepta | `unimar_arch` |

### 10.4 Puntos abiertos

| # | Punto | Qué falta | Quién decide |
| :--- | :--- | :--- | :--- |
| **P-01** | **Dueño de las homologaciones** (TN-XMS-01): **cerrado, [D-011](../../DECISIONS.md#decisiones-locales)** | Las equivalencias SIL → LOGAWARE son de XMS (conocimiento del modelo del tercero); los datos de lugar (UBIGEO, coordenadas, dirección) son de MDM y XMS los proyecta. Queda por confirmar con MDM el mecanismo y el nombre del topic o de la API que publica los lugares (la guía de mensajería de unilog cita `mdm.geografia.estado` como nombre ilustrativo y reparte los maestros entre topic y API interna) y el mantenedor de equivalencias operado por el negocio, sin despliegue | Propietario (decidido); MDM (mecanismo) |
| **P-02** | **Reintento en sitio frente a topics** (ADR-0249 D10): **cerrado, [D-008](../../DECISIONS.md#decisiones-locales)** | Plan y catálogo corregidos en la v0.2.0. Quedan por medir el tope de tiempo por orden (propuesta: del orden de 5 minutos, bajo `max.poll.interval.ms`) y el número de particiones (propuesta: 6, las fija SIL) | Arquitectura |
| **P-03** | **Nombre del topic de eventos de XMS**: **cerrado, [D-009](../../DECISIONS.md#decisiones-locales)** | `xms.entrega-orden-transporte.evento`, con `ce_type` `.aceptada` y `.rechazada`. Falta su fila en el catálogo de eventos (ADR-0249 D15) y que SIL fije su topic y sus `ce_type` de entrada | Architecture Board (registro); SIL (entrada) |
| **P-04** | **Política de sesión** | Las cuatro preguntas del token; con respuesta afirmativa a la 3, qué pasa con más de una réplica | LogAware, luego arquitectura |
| **P-05** | **Clasificación de errores** | Catálogo de errores de ORT-06 (B-08); hasta entonces, «ante la duda, falla técnica» | LogAware |
| **P-06** | **Cola de errores: dueño y reproceso** | Quién atiende `dlq.<grupo>`, con qué procedimiento y qué alerta (RR-XMS-07) | Propietario |
| **P-07** | **Almacén de secretos** | Producto y modo de resolver `secret_ref`; no hay ADR | Seguridad y Architecture Board |
| **P-08** | **Inmutabilidad de la correlación** | Si debe ser pista de auditoría append-only | Propietario |
| **P-09** | **Validar y homologar frente a «XMS sin reglas de negocio»**: **cerrado, [D-011](../../DECISIONS.md#decisiones-locales)** | Sin enmienda de ADR-0097 D3. Validar contra el contrato formal de ORT-06 (campos, longitudes, catálogos de LOGAWARE), traducir códigos y homologar es **traducción de frontera** del ACL (ADR-0097 D5 y D8.6 con ADR-0047 §8, `Aceptado`: el modelo de un tercero se alcanza por un ACL, y traducirlo es su función); decidir si la solicitud es válida de negocio o si la orden procede es de SIL. La regla de tubería sin lógica es del bus, no del ACL. **Riesgo residual:** D3 lista «transformaciones de modelo» entre lo que XMS no contiene; se lee como las de negocio entre sistemas de la suite, y una enmienda aclaratoria en sitio sería opcional. No se apoya en ADR-0133 (`Borrador`). La línea entre «validar contrato» y «regla de negocio» es de criterio: la lista cerrada de validaciones del adaptador se revisa en cada incremento | Arquitectura (revisión por incremento) |
| **P-10** | **Cómo marca SIL la anulación y el formato del `erpCodigo`** | Contrato de entrada de §6.5.1 | Equipo UNILOG SIL |

**Divergencia T-01 (resiliencia), decidida en [D-010](../../DECISIONS.md#decisiones-locales).** [ADR-0011](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0011-patrones-resiliencia-tolerancia-fallos.es.md) (`Aceptado`) dice en su punto 1 que el estado del circuito **DEBE** guardarse en el clúster Redis compartido, y nombra Opossum, una librería de Node. XMS mantiene el estado **en memoria** con Polly tras un puerto durante el incremento 1: con una réplica, el breaker local y el distribuido se comportan igual, y Redis sin segundo nodo sería un componente más que operar sin dolor presente. **No es cumplimiento de ADR-0011** (sería falso, SD-05): es una divergencia, formalizada en [ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md) (`Aceptado` desde su fusión en `main`, S-27) con `Overrides: ADR-0011 (punto 1)` y su `Divergence Justification`. **Condición de salida:** más de una réplica activa por adaptador, o un segundo adaptador del mismo proveedor (LOGAWARE) en el proceso; al cumplirse se pasa a estado compartido o se revisa el ADR. Riesgo residual al escalar: cada réplica abre su propio circuito y pausa sus particiones; se pierde eficiencia, no consistencia. ADR-0216 (resiliencia .NET, `Borrador`) no obliga ni se usa como respaldo.

---

## 11. Requisitos de Calidad y Escenarios

| ID | Escenario de calidad | Estímulo | Respuesta esperada | Métrica | RNF |
| :--- | :--- | :--- | :--- | :--- | :--- |
| Q-01 | Reentrega del bus | El mismo EV-06 llega dos veces | Una sola orden en LOGAWARE; la segunda entrega no tiene efecto | 0 duplicados (O1); CA-XMS-002 y 014 | RNF-XMS-02 |
| Q-02 | Mensaje desordenado | La versión 1 llega después de la 2 | Se descarta con registro; la orden conserva la 2 | 0 retrocesos (O4); CA-XMS-003 | RNF-XMS-03 |
| Q-03 | Sesión vencida | El token expiró en el servidor | Una re-autenticación y una repetición con el mismo `erpCodigo`; nadie lo nota | 0 órdenes perdidas o rechazadas por sesión (O5, por validar); CA-XMS-011 a 013 | RNF-XMS-03 |
| Q-04 | Rechazo de negocio | Falta una equivalencia o LOGAWARE rechaza por regla | No se reintenta; SIL recibe el rechazo con el motivo | 0 llamadas con maestro sin homologar (O3); CA-XMS-006 y 017 | RNF-XMS-03, 06 |
| Q-05 | Caída de LOGAWARE | ORT-06 devuelve 5xx o agota el tiempo | Reintento, corte, pausa, DLQ con alerta; ningún mensaje se descarta | 0 mensajes en la DLQ sin alerta (O6); CA-XMS-018 a 020 | RNF-XMS-02, 05 |
| Q-06 | Aislamiento | El circuito de LOGAWARE se abre | Ningún otro adaptador ni SIL se ven afectados | 0 pausas que afecten a otros adaptadores (O7, por validar) | RNF-XMS-05 |
| Q-07 | Soporte sigue una orden | Se parte de un `transactionId`, un `erpCodigo` o un número de ORT | Se reconstruye la vida: lectura, validación, llamada, acuse o rechazo | 0 órdenes irreconstruibles (O8, por validar); CA-XMS-022 y 023 | RNF-XMS-04 |
| Q-08 | Fallo en cualquier etapa | Una excepción en un paso | Una sola línea de error con etapa y causa probable, sin PII ni credenciales | 1 línea por fallo; CA-XMS-024 | RNF-XMS-04, 07 |
| Q-09 | Almacén no disponible | SQL Server no responde | El adaptador no procesa; el mensaje espera sin confirmarse | 0 mensajes confirmados sin efecto | RNF-XMS-02 |
| Q-10 | Contrato con LOGAWARE | Cambia o falta el Swagger | El simulador del PDF v3 sostiene las pruebas; el contraste con el sandbox queda como compuerta | Cierre «100 % contra simulador» o «condicional» (D-005) | — |

**Cómo el diseño cumple cada RNF.**

| RNF-XMS | Cómo lo cumple el diseño |
| :--- | :--- |
| 01 Ruta única | No existe puerto ni configuración que permita a SIL llamar a LOGAWARE; la entrada es el consumidor y la salida, el outbox (§3 restricción 1) |
| 02 Ninguna orden se pierde | Inbox, offset confirmado **después** de la transacción, outbox, DLQ y la idempotencia por `erpCodigo` (§7.1, §7.4) |
| 03 Resiliencia | Los seis enunciados del PRD tienen un componente: sesión (§7.2), `erpCodigo` (idempotencia), guarda de versión (§7.5), clasificador (§7.3), reintento, corte y DLQ (§7.4). Los umbrales son propuesta |
| 04 Trazabilidad | `transactionId` adoptado del mensaje de SIL (por HTTP, acuñado), tabla de correlación por acción, una línea de error por fallo (§6.4, §9) |
| 05 Aislamiento | Corte automático por tercero y bulkhead tras un puerto; pruebas de arquitectura que impiden que un adaptador conozca a otro; matiz de la divergencia de ADR-0011 (T-01, ADR-XMS-001) al escalar |
| 06 Sin llamadas en vano | La validación y la homologación van antes de llamar; la caché diaria de CLI-01 evita consultas repetidas |
| 07 Credenciales a resguardo | Secretos por referencia, token solo en memoria, sanitizador de PII y reglas de S-43 (§9) |
| 08 Idioma | Avisos, rechazos y documentación en español; identificadores de código en inglés ([D-003](../../DECISIONS.md#decisiones-locales) y convención de nombres) |

---

## 12. Riesgos y Deuda Técnica

| # | Riesgo / Deuda | Impacto | Probabilidad | Mitigación / Plan |
| :--- | :--- | :--- | :--- | :--- |
| RB-01 | Sin Swagger ni catálogo de errores, el clasificador se equivoca entre rechazo y falla técnica (B-02, B-08; RR-XMS-06) | Alto | Alta | «Ante la duda, falla técnica»; punto de ajuste explícito; simulador del PDF v3; reserva de re-trabajo en 2e |
| RB-02 | El gestor de sesión se apoya en cuatro preguntas sin respuesta; con una réplica que invalide a otra, el token se pelea (RR-XMS-02) | Alto | Media | Estrategia dual sin depender de la respuesta; parámetros por configuración; una réplica consume hasta saberlo (candado de líder, D-036) |
| RB-03 | SIL no entrega versión comparable, `ce_id`, `erpCodigo` estable o marca de anulación (SP-XMS-01) | Alto | Media | Contrato de entrada explícito y con pruebas de contrato; coordinar con PRD-SIL-002 |
| RB-04 | El reintento en sitio pausa la partición y una orden envenenada demora a las de su misma partición hasta agotar su techo (D-008) | Medio | Media | Techo con tope de tiempo bajo `max.poll.interval.ms`; alerta por lag y por edad del mensaje más antiguo; medir particiones y volumen; el circuito abierto pausa sin gastar intentos |
| RB-05 | Paquetes de mensajería y outbox en 0.1.0 (incubación) y un pendiente abierto del outbox de MDM en unilog | Alto | Media | Pruebas de integración del relay desde el incremento 1; alinear con el equipo de `unimar-shells` |
| RB-06 | Equivalencias sin cargar y tablas vacías: toda orden se rechaza por «sin equivalencia» (D-011) | Medio | Alta | Tablas tras un puerto, semillas completas, mantenedor operado por el negocio antes de 2a |
| RB-07 | Se construye sobre un Excel borrador con «Campo SIL» por identificar (B-04; RR-XMS-10) | Medio | Alta | Contrato de entrada explícito; modelo de datos de SIL |
| RB-08 | **Deuda:** estado del circuito en memoria frente a ADR-0011 (D-010, ADR-XMS-001, `Aceptado`) | Medio | Baja con una réplica activa | Una réplica activa por adaptador (candado de líder, D-036); condición de salida declarada (más de una réplica activa por adaptador, o un segundo adaptador del mismo proveedor); candidato a gap sin numerar |
| RB-09 | **Deuda:** el outbox, el inbox y la correlación no declaran retención ni tope | Medio | Alta | Declararlos en el incremento 1; es el mismo pendiente que SIL tiene abierto en su registro de gaps |
| RB-10 | **Deuda:** retención y protección de las señales de observabilidad sin declarar | Medio | Alta | Declarar en [`DECISIONS.md`](../../DECISIONS.md) (S-36) cuando existan señales; hoy `no-emite` |
| RB-11 | **Deuda:** el análisis estático `dotnet` figura `no-presente` y cambia al existir código (S-37) | Medio | Alta | Fila `dotnet` con invocación cableada en el incremento 0 |
| RB-12 | Cerrado en la v0.2.0: plan y catálogo corregidos frente a D10 y D4 (D-008, D-009) | — | — | Sin acción; sigue pendiente la fila del agregado en el catálogo de eventos (RB-15) |
| RB-13 | **Deuda:** PRD-XMS-001 enlaza PRD-SIL-002 a una rama que ya está en `develop` de `unimar-scm` | Bajo | Alta | Actualizar los enlaces del PRD y de los documentos que lo citan |
| RB-14 | La cola de errores se llena y nadie la atiende (RR-XMS-07; P-06) | Alto | Media | Definir dueño, alerta y procedimiento en el runbook de 2e |
| RB-15 | **Deuda:** el agregado `entrega-orden-transporte` no tiene fila en el catálogo de eventos (ADR-0249 D15) y SIL aún no declara su topic de entrada, su clave, su versión comparable ni su marca de anulación (SP-XMS-01) | Alto | Media | Registrar el agregado; acordar con el equipo UNILOG SIL el contrato de entrada propuesto en §6.5.1 |

> Todo hallazgo de esta tabla debe registrarse en [`GAPS.md`](../../GAPS.md) con dimensión, criticidad y complejidad (SD-07). **Este Blueprint no los numera**: el propietario decide gap por gap y los identificadores se piden libres justo antes de escribirlos.

---

## 13. Glosario

| Término | Definición |
| :--- | :--- |
| **ACL (capa anticorrupción)** | Capa de XMS que traduce entre la suite y un tercero y es la única vía hacia él (D-087) |
| **Adaptador** | La pieza del ACL dedicada a un tercero; aquí, `LGW-ORT-06` |
| **`AdapterCode`** | Código `<SIS>-<FAM>-<NN>` del adaptador; no lleva dirección ni modo ([CAT-XMS-001](./catalogo-adaptadores-xms.es.md)) |
| **Acuse / rechazo** | Resultado síncrono de ORT-06 que XMS publica hacia SIL: aceptación con número de ORT, o motivos del rechazo |
| **Corte automático (circuit breaker)** | Pausa las llamadas a un tercero que falla y las retoma cuando responde |
| **DLQ / cola de errores** | Topic `dlq.<grupo>` donde queda, con su error y su traza, lo que no se pudo entregar tras reintentar |
| **`erpCodigo`** | Clave estable de la orden en ORT-06: el N.° de solicitud; reenviar la actualiza; **no** es el `transactionId` |
| **EV-06** | Evento de SIL con la orden de transporte, versionada; en `EXPO`, una por solicitud y sin N.° de contenedor (D-045) |
| **Guarda de versión** | Control que descarta el mensaje de una orden cuya versión es menor que la última resuelta |
| **Homologar** | Traducir un valor de SIL a su equivalente en LOGAWARE con una tabla; sin equivalencia no se envía, salvo la excepción de RN-XMS-07 |
| **Inbox / outbox** | Tabla de eventos ya recibidos (idempotencia) y tabla de eventos por publicar (atomicidad) |
| **LO-01 / CLI-01** | Llamadas de LOGAWARE para iniciar sesión y para comprobar el cliente por RUC; son llamadas internas del adaptador |
| **ORT-06** | API de LOGAWARE para crear, actualizar o anular una orden de transporte |
| **Planificada** | Orden que LOGAWARE ya asignó a un viaje; desde ahí rechaza cambios y anulación por API (SP-XMS-04) |
| **Reintento en sitio** | El consumidor repite el procesamiento del mismo mensaje con espera creciente sin reenviarlo a otro topic; la partición queda en pausa |
| **`transactionId`** | Identificador de una acción, por todos los sistemas; no es la clave de la orden; LOGAWARE no lo recibe |
| **Tubería** | Los cinco pasos del adaptador: validar, homologar, traducir, llamar y resolver el resultado |

---

## 14. Trazabilidad

- **PRD padre:** [`PRD-XMS-001`](../01-concepcion/prd-xms-001.es.md) v0.1.3 y sus 15 historias (US-XMS-001 a US-XMS-015).
- **Historia Funcional derivada:** [`FS-XMS-001`](./historia-funcional-xms-001.es.md), **pendiente** (plantilla del alta).
- **Documentos de diseño relacionados:** [`PLAN-XMS-001`](./plan-implementacion-xms-001.es.md) y [`CAT-XMS-001`](./catalogo-adaptadores-xms.es.md).
- **ADR referenciados:** ADR-0011, 0016, 0018, 0031, 0033, 0036, 0041, 0047, 0051, 0056, 0065, 0096, 0097, 0171, 0243, 0249, 0254 y 0284 (`Aceptado`); ADR-0095, 0133, 0172, 0212 y 0216 (`Borrador`, no vinculan); ADR-SIL-001, 004 y 006 (`Borrador`); ADR-XMS-001 (local, `Aceptado` desde su fusión en `main`).
- **Blueprint corporativo de referencia:** [Arquitectura de Referencia](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/blueprints/blueprint-referencia.es.md).
- **Modelo de estilo y profundidad:** [`BP-SIL-001`](https://github.com/unimar-peru/unimar-scm/blob/develop/docs/02-diseno/blueprint-sil-001.es.md).

### 14.1 RF-XMS → componente

«Base» es el incremento 1 del [plan](./plan-implementacion-xms-001.es.md); «paso» es 2a a 2e.

| RF-XMS | CA-XMS | Componente principal | Sección | Incremento / paso |
| :--- | :--- | :--- | :--- | :--- |
| 001 Consumir los eventos de SIL | 001, 002 | Consumidor ordenado (`Infrastructure`), `InboxStore` | §6.1, §7.1, §7.5 | I1 |
| 002 Descartar versión menor | 003 | `VersionGuard`, `order_state` | §6.4, §7.5 | I1 |
| 003 Validar antes de llamar | 004, 005 | `Validate`, especificaciones (`Ort06`), `CustomerChecker` (`Lgw`) | §6.2, §7.3 | 2a |
| 004 Homologar ubicaciones y catálogos | 006, 007 | `Homologate`, `IEquivalenceCatalog`, `ILocationDirectory`, `xms_homologation` | §6.2, §6.4 | 2a |
| 005 Traducir alta y reenvío | 008, 009 | `Translate`, `Ort06Translator` | §6.5.4 | 2b |
| 006 Traducir la anulación | 010 | `Ort06Translator` (evento «C»), `Strategy` de acción | §6.5.4 | 2b |
| 007 Autenticarse con LO-01 | 011, 012, 013 | `SessionTokenProvider` (shell `Sessions`), `LogawareAuthenticator` | §7.2 | 2c |
| 008 Llamar sin duplicar | 002, 014, 025 | `Call`, `ErpCodigo`, `IProviderGateway` | §7.1 | 2c |
| 009 Publicar el acuse | 015, 016 | `Resolve`, `IResultPublisher`, outbox | §6.5.2, §7.1 | 2d (base en I1) |
| 010 Publicar el rechazo | 017 | `Resolve`, `IErrorClassifier`, outbox | §6.5.2, §7.3 | 2d (base en I1) |
| 011 Reintentar con espera creciente | 013, 018 | Reintento en sitio del bloque de mensajería (D-008) tras `IProviderGateway` | §6.5.3, §7.4 | 2d (base en I1) |
| 012 Corte automático | 019 | Corte automático por tercero (Polly) | §7.4 | 2d (base en I1) |
| 013 Cola de errores con alerta | 020 | `dlq.<grupo>`, alerta | §6.5.3, §7.4 | 2d (base en I1) |
| 014 Correlacionar cada orden | 021, 022 | `correlation_entry`, `ICorrelationStore` | §6.4 | 2d (tabla en I1) |
| 015 Seguir de extremo a extremo | 022, 023, 024, 025 | `TransactionId`, decoradores AOP, sanitizador de PII | §9 | 2d (adopción desde I0 e I1) |

Los 15 RF-XMS tienen componente; los 25 CA-XMS tienen paso asignado en el plan. **Cobertura del Excel:** R-12 (ORT-07) y la conciliación de R-15 por ORT-03 quedan fuera de alcance por RN-XMS-02.

### 14.2 Escalones de la cadena de artefactos

[`PRD-XMS-001`](../01-concepcion/prd-xms-001.es.md) → este Blueprint (`BP-XMS-001`) → `FS-XMS-001` (pendiente) → historias técnicas (por crear) → reporte de pruebas y notas de lanzamiento (Fases 3 a 5). El Blueprint sellará su versión en la puerta «Baseline de Diseño Aprobado» (ADR-0141).

---

## 15. Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Primer borrador sobre la plantilla del alta: resumen ejecutivo, contexto y alcance, vistas de contexto, contenedores y componentes, patrones, modelo de datos conceptual, contratos de entrada y salida con reglas R-01 a R-16, cinco secuencias, transversales, calidad, riesgos, puntos abiertos P-01 a P-10 y trazabilidad de los 15 RF-XMS |
| 0.2.0 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Decisiones del propietario D-008 a D-011: cierra P-01, P-02, P-03 y P-09; reintento en sitio sin topics de reintento (§6.5.3, §7.4); topic de salida `xms.entrega-orden-transporte.evento` y entrada propuesta a SIL (§6.5.1, §6.5.2); T-01 pasa a divergencia declarada de ADR-0011 con ADR-XMS-001; homologaciones repartidas entre XMS y MDM; diagramas de §6.1 y §7.4 actualizados; RB-04, 06, 08, 12 y nuevo RB-15 |
| 0.2.1 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Candado de líder por adaptador (D-036): las notas de «una sola réplica» (token de sesión, instancias, resiliencia, RB-02 y RB-08) precisan que consume una réplica por adaptador, impuesto por el código, y que una segunda réplica es respaldo en espera; P-04 sigue abierto |
| 0.2.2 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | `GET /health/ready` deja de ser propuesta de stub: comprueba la base y Kafka, sin LOGAWARE ni estado del líder (D-038) |
| 0.2.3 | 2026-11-19 | aarroyo, con el agente `unimar-architect` | §6.3 y los puertos describen lo que el código tiene (D-039, auditoría de arquitectura A-05): sin Aop, sin bulkhead, sin Template Method, reintento del bloque de mensajería, nombres reales de los puertos, VO como `record` propios (ADR-XMS-002) y OCP acotado (fila de catálogo, línea en el host y `ProjectReference`); ADR-XMS-001 y ADR-XMS-002 `Aceptado`; ADR-0216 deja de citarse como respaldo |
| 0.2.4 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Borde HTTP y `transactionId` (D-040): XMS acuña el `transactionId` por HTTP y adopta solo el de los mensajes de SIL; fila del borde HTTP en §4.4; trazabilidad y observabilidad precisadas |
| 0.2.5 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Se revierte la divergencia de Value Objects (D-041): los cinco VO heredan de `Unimar.Shells.Net.Ddd` (ADR-0247 §2.4.1, ADR-0171 §2.1) y `Domain` tiene un solo paquete; se retira el ADR local de VO |
| 0.2.6 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | XMS adopta `Unimar.Shells.Net.Aop` (D-043): el registro de cada paso pasa a `LoggerAspect` por proxy; medición, marca de etapa y circuit breaker siguen como comportamientos propios, declarados como desviación temporal; retira D-024 |
| 0.2.7 | 2026-11-20 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Aop 1.1.0 (D-044): el registro usa el `SerilogLogger` de la shell, la etapa y las métricas pasan a `[StageAspect]` y `AopMetrics`; `TelemetryBehavior` conserva solo el span con el adaptador (G-013) |
| 0.2.8 | 2026-11-23 | aarroyo, con el agente `unimar-dev-backend-dotnet` | R-03 y R-04 con los dos tramos de siempre y la carga sin «Lleno»/«Vacío»; la plantilla de tramos se elige con `Unimar.Shells.Net.Factory` (D-052, propuesta; G-022 a G-028) |
| 0.2.9 | 2026-12-22 | Redacción técnica, con el agente `unimar-tech-writer` | R-04 y R-05: contenedor vacío en el tramo 1, lleno en el tramo 2, `cargas[]` como suma de los tramos y peso del vacío por tipo (D-069, D-070) |
| 0.2.10 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | R-10: solo viajan la aduana por puerto de embarque y el régimen por tipo de operación, fijos en la configuración; las demás posiciones quedan apagadas (D-072) |
| 0.2.11 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | R-08 y glosario: categoría y tipo de carga viajan con el código y el nombre de SIL; su equivalencia es opcional (D-073) |
| 0.2.12 | 2026-12-28 | Redacción técnica, con el agente `unimar-tech-writer` | Límite de llamadas de LOGAWARE: 60 por hora, con cupo en XMS (D-078) |
| 0.2.13 | 2026-12-29 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | R-10: viajan siempre `dato01` a `dato17`, vacíos si no hay dato. R-02: la anulación lleva la orden íntegra |

> **No es opcional (S-13).** Un artefacto sin historial no puede decir cuándo cambió ni quién lo cambió.

---

<p align="center">
  <img src="https://img.shields.io/badge/Licencia-MIT-0f3e67?style=flat-square" alt="Licencia MIT">
  <img src="https://img.shields.io/badge/Mantenedor-Architecture_Board-042139?style=flat-square" alt="Mantenedor">
</p>

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

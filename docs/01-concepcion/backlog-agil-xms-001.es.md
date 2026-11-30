# Backlog: PRD-XMS-001 — Adaptador de XMS hacia LOGAWARE TMS por ORT-06

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.2-042139?style=flat-square" alt="Versión">
  <img src="https://img.shields.io/badge/Plantilla-plantilla--backlog--agil-003c6b?style=flat-square" alt="Plantilla">
</p>

> **Artefacto:** Backlog Ágil
> **Fase:** 1 — Concepción y Descubrimiento
> **Alcance:** local
> **Estado:** Borrador
> **Plantilla canónica:** `plantilla-backlog-agil` (Hub de Plantillas del estándar, S-01) · plugin `unimar-core` 1.116.0
> **Generado por el alta:** 2026-11-17 · [ADR-0149](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0149-scaffolding-artefactos-alta-satelite.es.md)
> **PRD Padre:** [`PRD-XMS-001`](./prd-xms-001.es.md) v0.1.1 · 15 historias: [US-XMS-001](./historia-usuario-xms-001.es.md) a [US-XMS-015](./historia-usuario-xms-015.es.md)
> **Backlog hermano:** [Backlog de PRD-SIL-002](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/backlog-agil-sil-002.es.md) (13 historias, US-SIL-132 a 144), en `unimar-scm`, rama `feature/prd-sil-002-ort06` **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse.
>
> **Alcance de este artefacto ([ADR-0134](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0134-fase-1-define-el-backlog-el-tablero-posee-el-tiempo.es.md), S-24).** Define el backlog y su orden de construcción. No fija fechas ni capacidad: el tiempo lo posee el tablero SDLC.

---

## Tabla de Navegación

| Sección | Contenido |
| :--- | :--- |
| [1. Información General](#1-información-general) | Iniciativa, equipos y estado |
| [2. Visión General del Producto](#2-visión-general-del-producto) | Qué entrega el incremento y su condición de entrada |
| [3. Definición del Incremento](#3-definición-del-incremento) | Qué entra, qué no y cómo se valida |
| [4. Propuesta de Sprints](#4-propuesta-de-sprints) | Sprints propuestos y puntos de integración |
| [5. Backlog Priorizado por Sprint](#5-backlog-priorizado-por-sprint) | Escalas y orden de construcción |
| [6. Secuencia y Dependencias](#6-secuencia-y-dependencias) | Grafo de precedencia y camino crítico |
| [7. Métricas de Preparación](#7-métricas-de-preparación-del-backlog) | Preparación del backlog |
| [8. Historial de Cambios](#8-historial-de-cambios) | Versiones |

---

## 1. Información General

- **Iniciativa:** `PRD-XMS-001` — Adaptador de XMS hacia LOGAWARE TMS por ORT-06.
- **Adaptador:** `LGW-ORT-06` (grupo `LGW-ORT`, sistema `LGW`), según el [catálogo de adaptadores](../02-diseno/catalogo-adaptadores-xms.es.md). En la tabla de sprints de la sección 4, todo lo de LOGAWARE es `LGW-ORT-06`; `LGW-LO-01` (autenticación) y `LGW-CLI-01` (comprobación del cliente) son llamadas internas del adaptador, no adaptadores aparte.
- **Product Owner:** Producto XMS — aarroyo.
- **Estado del backlog:** Borrador. Las 15 historias tienen criterios Dado/Cuando/Entonces y talla propuesta por la analista, por confirmar con el equipo; ninguna está `Lista`.
- **Equipos:**
  - **Equipo XMS** — construye el adaptador de LOGAWARE: las 15 historias.
  - **Equipo UNILOG SIL** — construye la mitad de SIL de la misma integración (US-SIL-132 a 144, backlog hermano); es contraparte de integración, no dueño de estas historias.
  - **LOGAWARE** — proveedor externo: entrega el Swagger de ORT-06, confirma «Datos adicionales» y responde las cuatro preguntas del token (bloqueos externos B-01 y B-02 del PRD).
- **Iniciativa en el tablero SDLC:** `PRD-XMS-001`, **por registrar** (el satélite aún no tiene índice de iniciativas, S-25).

> El estado de **ejecución** no se declara aquí: lo declara el tablero.

---

## 2. Visión General del Producto

- **Incremento:** el adaptador de XMS lee la orden de una solicitud `EXPO` del bus, descarta lo obsoleto, la valida y homologa, la traduce, se autentica, llama a ORT-06 sin duplicar y devuelve a SIL el acuse o el rechazo, con reintentos, corte automático, cola de errores, correlación y rastro de extremo a extremo.
- **Condición de entrada con LOGAWARE:** el Swagger de ORT-06 (B-02), la confirmación de «Datos adicionales» (B-01) y las **cuatro preguntas del token** (respuesta con token vencido, vencimiento en LO-01, invalidación por nuevo inicio de sesión y límite de llamadas). Sin ellas las historias se construyen contra un contrato por confirmar y la política de sesión (US-XMS-007) sigue siendo propuesta.
- **Condición de entrada con SIL:** el contenido y la versión de la orden, y el registro del acuse y del rechazo, son de PRD-SIL-002 (US-SIL-132 a 144).
- **Fuera del incremento:** los demás sistemas externos (SAP, SUNAT, VUCE/SENASA, GPS, navieras), adjuntos (ORT-07), retorno (ORT-03 y eventos de viaje), webhooks de entrada, los otros tipos de operación y la carga suelta y rodante de `EXPO`.

---

## 3. Definición del Incremento

### 3.1 ¿Qué incluye?

Las 15 historias [US-XMS-001](./historia-usuario-xms-001.es.md) a [015](./historia-usuario-xms-015.es.md), una por requisito RF-XMS-001 a 015. Todas son Must salvo [US-XMS-012](./historia-usuario-xms-012.es.md) (corte automático), que es Should.

### 3.2 ¿Qué NO incluye (y por qué)?

| Fuera | Por qué |
| :--- | :--- |
| Otros sistemas externos | Cada uno tendrá su PRD posterior (PRD-XMS-001 §5.2) |
| Adjuntos (ORT-07) y retorno (ORT-03, eventos de viaje) | Decisión del propietario: solo la ida |
| `IMPO`, `BL-DIRECTO`, `TRANSPORTE`, `DISTRIBUCION` | Primera entrega acotada a `EXPO` |
| Carga suelta y rodante de `EXPO` | Las reglas R-03 y R-04 del Excel solo cubren contenedor completo (SP-XMS-08) |
| Mecánica de diseño (contratos, umbrales, catálogo de errores, mecanismo de trazabilidad) | Va a `docs/02-diseno` |

### 3.3 Criterios de Validación

- Una orden `EXPO` válida llega a LOGAWARE una sola vez y SIL recibe el acuse con su número de ORT (CA-XMS-014, CA-XMS-015).
- Lo que no cumple no llega a LOGAWARE y SIL recibe el rechazo con el motivo (CA-XMS-004 a CA-XMS-006).
- Un mensaje obsoleto no revierte los datos de la orden (CA-XMS-003).
- Una sesión vencida no se nota (CA-XMS-011) y lo no entregado queda en la cola de errores con alerta (CA-XMS-020).

---

## 4. Propuesta de Sprints

Sprints **propuestos**, sin fechas (S-24). El tablero fija el tiempo.

| Sprint | Objetivo | Historias |
| :--- | :--- | :--- |
| XMS-ORT-1 | El adaptador lee, descarta lo obsoleto, valida y homologa | 001, 002, 003, 004 |
| XMS-ORT-2 | El adaptador se autentica, llama sin duplicar y traduce alta, cambio y anulación | 007, 005, 008, 006 |
| XMS-ORT-3 | El resultado vuelve a SIL, con correlación y rastro de extremo a extremo | 009, 010, 014, 015 |
| XMS-ORT-4 | Resiliencia: reintentos, corte automático y cola de errores | 011, 012, 013 |

**Puntos de integración con SIL.** XMS-ORT-1 consume lo que SIL publica en US-SIL-132, 133 y 134; US-XMS-003 es la defensa del adaptador y convive con la validación de SIL en US-SIL-137; US-XMS-009 y US-XMS-010 devuelven lo que SIL registra en US-SIL-138 y 139; US-XMS-002 es la contraparte de US-SIL-141; US-XMS-015 es la mitad de XMS de US-SIL-144. Los datos que ORT-06 exige y SIL no tiene (US-SIL-142 y 143) condicionan US-XMS-004 y US-XMS-005 (TN-XMS-05).

**Puntos de integración con LOGAWARE.** El Swagger de ORT-06 (B-02) y «Datos adicionales» (B-01) antes de cerrar la talla de US-XMS-005, 006 y 015; las cuatro preguntas del token antes de construir US-XMS-007; el catálogo de errores (B-08) antes de US-XMS-010 y 011; el número de ORT en la respuesta (B-15) antes de US-XMS-009 y 014.

---

## 5. Backlog Priorizado por Sprint

### 5.1 Escalas de talla y de prioridad

**Talla funcional.** Escalas S, M, L y XL: mide cuánto hace la historia, no cuánto cuesta. El esfuerzo lo estima el equipo en su Sprint Planning. Las tallas de este backlog son propuesta de la analista.

**Prioridad de construcción.** 1 = camino crítico (sin ella no sale ninguna orden); 2 = Must fuera del camino crítico; 3 = Should.

### 5.2 Equipo XMS

#### Sprint XMS-ORT-1: Leer, descartar, validar y homologar

| Orden | ID | Tipo | Título | Talla | Prioridad | Estado | Depende de |
| ---: | --- | --- | --- | --- | --- | --- | --- |
| 1 | [US-XMS-001](./historia-usuario-xms-001.es.md) | Funcional | Consumir los eventos de la orden de SIL desde Kafka | M | 1 | Borrador | US-SIL-132, 133 (contenido de la orden) |
| 2 | [US-XMS-002](./historia-usuario-xms-002.es.md) | Funcional | Descartar los mensajes de versión menor | S | 2 | Borrador | 001; versión de SIL (US-SIL-141) |
| 3 | [US-XMS-003](./historia-usuario-xms-003.es.md) | Funcional | Validar la orden antes de llamar a LOGAWARE | M | 1 | Borrador | 001; Swagger de ORT-06 (B-02) |
| 4 | [US-XMS-004](./historia-usuario-xms-004.es.md) | Funcional | Homologar ubicaciones y catálogos | L | 1 | Borrador | 001; dueño de las homologaciones decidido (D-011) |

**Criterio de salida del sprint:** una orden se lee una sola vez y solo sigue adelante si está al día, completa y homologada; lo demás vuelve a SIL con su motivo.

#### Sprint XMS-ORT-2: Autenticar, traducir y llamar sin duplicar

| Orden | ID | Tipo | Título | Talla | Prioridad | Estado | Depende de |
| ---: | --- | --- | --- | --- | --- | --- | --- |
| 5 | [US-XMS-007](./historia-usuario-xms-007.es.md) | Funcional | Autenticarse con LO-01 y mantener la sesión vigente | L | 1 | Borrador | Las cuatro preguntas del token a LogAware |
| 6 | [US-XMS-005](./historia-usuario-xms-005.es.md) | Funcional | Traducir el alta y el reenvío completo a ORT-06 | M | 1 | Borrador | 003, 004; formato del `erpCodigo` (TN-XMS-02) |
| 7 | [US-XMS-008](./historia-usuario-xms-008.es.md) | Funcional | Llamar a ORT-06 sin duplicar la orden | M | 1 | Borrador | 005, 007 |
| 8 | [US-XMS-006](./historia-usuario-xms-006.es.md) | Funcional | Traducir la anulación a ORT-06 | S | 2 | Borrador | 005, 007, 008; campo del motivo (B-12) |

**Criterio de salida del sprint:** una orden válida se envía a ORT-06 con sesión vigente, sin duplicarse, y un cambio o una anulación actualiza la misma orden.

#### Sprint XMS-ORT-3: Resultado, correlación y rastro

| Orden | ID | Tipo | Título | Talla | Prioridad | Estado | Depende de |
| ---: | --- | --- | --- | --- | --- | --- | --- |
| 9 | [US-XMS-009](./historia-usuario-xms-009.es.md) | Funcional | Publicar el acuse de LOGAWARE hacia SIL | S | 1 | Borrador | 008; número de ORT en la respuesta (B-15); US-SIL-138 |
| 10 | [US-XMS-010](./historia-usuario-xms-010.es.md) | Funcional | Publicar el rechazo hacia SIL sin reintentarlo | S | 2 | Borrador | 008; catálogo de errores (B-08); US-SIL-139 |
| 11 | [US-XMS-014](./historia-usuario-xms-014.es.md) | Funcional | Correlacionar cada orden con su número de ORT | S | 2 | Borrador | 009 |
| 12 | [US-XMS-015](./historia-usuario-xms-015.es.md) | Funcional | Seguir cada operación de extremo a extremo | M | 2 | Borrador | 001, 009, 010; mecanismo de propagación en la Fase 2 (ADR-0096 §2.8); US-SIL-144 |

**Criterio de salida del sprint:** SIL recibe siempre acuse o rechazo y cada orden se reconstruye desde su identificador de transacción, `erpCodigo` o número de ORT.

#### Sprint XMS-ORT-4: Resiliencia

| Orden | ID | Tipo | Título | Talla | Prioridad | Estado | Depende de |
| ---: | --- | --- | --- | --- | --- | --- | --- |
| 13 | [US-XMS-011](./historia-usuario-xms-011.es.md) | Funcional | Reintentar las fallas técnicas con espera creciente | M | 2 | Borrador | 008, 010; catálogo de errores (B-08) |
| 14 | [US-XMS-013](./historia-usuario-xms-013.es.md) | Funcional | Dejar lo no entregado en una cola de errores con alerta | M | 2 | Borrador | 011; dueño y procedimiento de la cola (RR-XMS-07) |
| 15 | [US-XMS-012](./historia-usuario-xms-012.es.md) | Funcional | Pausar las llamadas con un corte automático (circuit breaker) | M | 3 | Borrador | 011; umbrales de la Fase 2 |

**Criterio de salida del sprint:** una caída de LOGAWARE no pierde ni duplica órdenes: se reintenta, se pausa y lo no entregado queda en la cola de errores con alerta.

---

## 6. Secuencia y Dependencias

Grafo de precedencia, sin eje temporal; el gantt con fechas es del tablero SDLC.

```mermaid
flowchart LR
    S1["XMS-ORT-1 · Leer, descartar, validar y homologar"] --> S2["XMS-ORT-2 · Autenticar, traducir y llamar"]
    S2 --> S3["XMS-ORT-3 · Resultado, correlación y rastro"]
    S2 --> S4["XMS-ORT-4 · Resiliencia"]
    SIL["Orden de SIL (US-SIL-132 a 144)"] ==> S1
    SW["Swagger de ORT-06 y Datos adicionales (B-01, B-02)"] -.-> S1
    TK["Cuatro preguntas del token a LogAware"] ==> S2
    ER["Catálogo de errores (B-08)"] -.-> S3
```

**Camino crítico:** 001 → 003, 004 → 005 → 007 → 008 → 009. Sin US-XMS-007 (sesión) ninguna llamada a ORT-06 es posible, y sin US-XMS-009 SIL no recibe el acuse. US-XMS-015 y la resiliencia (011 a 013) no están en el camino crítico, pero sin ellas no hay garantía de que ninguna falla se pierda (RNF-XMS-02). La integración extremo a extremo con SIL solo puede probarse cuando las dos mitades de la ida existan.

---

## 7. Métricas de Preparación del Backlog

| Métrica | Valor actual | Meta | Fórmula |
| --- | --- | --- | --- |
| Historias listas para planificar | 0/15 | 14/14 de las Must | Historias en estado `Lista` / Total |
| Cobertura de criterios de aceptación | 100 % (15/15) | 100 % | Historias con criterios escritos / Total |
| Historias con talla funcional | 100 % (15/15) | 100 % | Historias con talla / Total |
| Historias XL por partir | 0 | 0 antes de Sprint Planning | Historias con talla XL |
| Historias con esfuerzo estimado por su equipo | 0/15 | 15/15 | Historias estimadas en Sprint Planning / Total |
| Trazabilidad a PRD | 15/15 | 15/15 | Historias con `PRD Origen` / Total |

---

## 8. Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Primera redacción: orden de construcción de US-XMS-001 a 015 en cuatro sprints propuestos, sin fechas |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Sección 1: indica el adaptador por su código `LGW-ORT-06` y que `LGW-LO-01` y `LGW-CLI-01` son llamadas internas; sin cambios de historias, tallas ni sprints |
| 0.1.2 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | US-XMS-004: el dueño de las homologaciones ya está decidido (TN-XMS-01, D-011); sin cambios de orden ni de tallas |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

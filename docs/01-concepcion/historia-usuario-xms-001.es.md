# Historia de Usuario US-XMS-001 — Consumir los eventos de la orden de SIL desde Kafka

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-001`
> **PRD Origen:** `PRD-XMS-001`
> **Adaptador:** `LGW-ORT-06`
> **Fase:** 1 — Concepción y Descubrimiento
> **Alcance:** local
> **Estado:** Borrador
> **Plantilla canónica:** `plantilla-historia-usuario` (Hub de Plantillas del estándar, S-01)
> **Generado por el alta:** 2026-11-17 · [ADR-0149](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0149-scaffolding-artefactos-alta-satelite.es.md)

---

## Tabla de navegación

| Sección | Qué contiene |
|---|---|
| [1. Descripción Funcional](#1-descripción-funcional) | La historia en lenguaje de negocio |
| [2. Actores y Stakeholders](#2-actores-y-stakeholders) | Actor principal, secundarios y diagrama de interacción |
| [3. Criterios de Aceptación (BDD/Gherkin)](#3-criterios-de-aceptación-bddgherkin) | Lo verificable |
| [4. Especificación Funcional y de Negocio](#4-especificación-funcional-y-de-negocio) | Prioridad, alcance, requisitos, reglas y requisitos técnicos aislados |
| [5. Definición de Preparación (DoR)](#5-definición-de-preparación-dor) | Condiciones para iniciar Sprint Planning |
| [6. Historial de Cambios](#6-historial-de-cambios) | Versión, fecha, autor |

## Historia: `US-XMS-001` — Consumir los eventos de la orden de SIL desde Kafka

**Identificador:** `US-XMS-001`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-001
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Equipo de XMS (SUPUESTO, SP-XMS-09)
**Quiero** que el adaptador tome cada evento de la orden de servicio de SIL desde el bus Kafka con su propio grupo de consumo, y que un evento recibido dos veces produzca una sola orden
**Para** que SIL nunca llame directo a LOGAWARE y ninguna reentrega del bus duplique una orden.

### 2. Actores y Stakeholders

#### 2.1 Actor Principal

| Campo | Descripción |
|---|---|
| **Nombre** | Equipo de XMS (SUPUESTO, SP-XMS-09) |
| **Tipo** | Usuario Interno |
| **Descripción** | Opera el adaptador de LOGAWARE y es dueño de su traducción, sesión, resiliencia, correlación y rastro. |
| **Canal de interacción** | Operación técnica del adaptador; no tiene pantalla de negocio |

#### 2.2 Actores Secundarios

| Actor | Rol en esta historia | Necesidad |
|---|---|---|
| SIL (sistema) | Publica la orden en el bus y registra la respuesta | Enviar la orden una sola vez y sin llamar a nadie más |
| Kafka (bus de la suite) | Entrega el evento al menos una vez | Que el consumidor tolere la reentrega |
| LOGAWARE TMS (tercero) | No participa en la lectura | No recibir llamadas que no pasen por el adaptador |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    participant SIL as SIL
    participant KFK as Kafka (bus)
    participant XMS as Adaptador de XMS
    SIL->>KFK: Publica el evento de la orden
    KFK->>XMS: Entrega el evento al grupo de consumo de XMS
    XMS->>XMS: Procesa una sola vez, aunque llegue repetido
    Note over SIL,XMS: SIL no llama a LOGAWARE de forma directa
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-132](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-132.es.md), [US-SIL-133](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-133.es.md), [US-SIL-144](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-144.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Verifica que el evento se leyó del bus | Tras la publicación de SIL | El evento figura como procesado por XMS y no hay llamada directa de SIL |
| 2 | Verifica una reentrega del bus | Cuando Kafka entrega dos veces el mismo evento | Existe una sola orden en LOGAWARE |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-001:**

- **Dado que** un evento de orden publicado por SIL
- **Cuando** XMS lo procesa
- **Entonces** lo lee del bus y no existe llamada directa de SIL a LOGAWARE

**Escenario 2 — CA-XMS-002:**

- **Dado que** el mismo evento entregado dos veces por el bus
- **Cuando** XMS lo procesa
- **Entonces** se procesa una sola vez y existe una sola orden en LOGAWARE

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que SIL y LOGAWARE queden desacoplados y que una reentrega del bus no cree dos órdenes.

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** D-087 y ADR-0097 fijan que todo tercero se alcanza solo por el ACL de XMS; el bus entrega al menos una vez, por lo que el consumo debe tolerar repeticiones (PRD-XMS-001 §3).
- **Incluye:** RF-XMS-001, solo para el tipo de operación `EXPO` en contenedores FCL.
- **No incluye:** La mecánica del consumo (topics, grupos, contratos de mensaje) y la decisión de versión (US-XMS-002), que van a `docs/02-diseno`.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-001 | Consumir los eventos de la orden de servicio de SIL desde Kafka | XMS toma cada evento del bus con su propio grupo de consumo; SIL nunca llama directo; un evento recibido dos veces produce una sola orden. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-01 | XMS es la única vía hacia LOGAWARE: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06; SIL nunca llama directo y toda respuesta vuelve por el mismo camino | D-087; ADR-0097; ADR-0249 |
| RN-XMS-04 | Idempotencia: procesar el mismo mensaje más de una vez produce el mismo resultado que procesarlo una vez; un mensaje de la misma versión ya procesada no vuelve a llamar a LOGAWARE (propuesta) | ADR-0033; guía de mensajería de la suite |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Evento repetido | El bus entrega el mismo evento más de una vez | Se procesa una sola vez y no se crea una segunda orden |
| Sin orden de consumo disponible | El bus no entrega eventos | No se llama a LOGAWARE; nada que reportar a SIL |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** La versión comparable, el `erpCodigo` y el identificador de transacción llegan en cada evento (SP-XMS-01). Las personas de uso son SUPUESTO (SP-XMS-09).
- **Dependencias:** PRD-SIL-002 (contenido de la orden); decisión de Fase 2 sobre topics y grupos de consumo.

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** M (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** El detalle de la entrega «al menos una vez» y de la idempotencia efectiva depende de la Fase 2.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: consumo de eventos de SIL | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: evento de orden de servicio `EXPO` | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Ruta única: SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RNF-XMS-01, D-087).
- Entrega al menos una vez: el consumidor es idempotente (RNF-XMS-02, ADR-0033).
- Contratos de mensaje, topics y grupos de consumo: dependencia hacia `docs/02-diseno`.
- **Volumen, disponibilidad y tiempo de respuesta:** no medido; la fuente no los declara.
- **Diseño:** campos del mensaje, contratos y umbrales van a `docs/02-diseno`.

### 5. Definición de Preparación (DoR)

Antes de llevar la historia a Sprint Planning, confirma:

- [x] El título, identificador, actor, necesidad y valor de negocio son claros.
- [ ] La prioridad está acordada y el alcance incluye explícitamente lo que queda fuera.
- [x] Los requisitos funcionales y las reglas de negocio son comprensibles; las reglas inexistentes declaran **No aplica**.
- [x] Cada criterio de aceptación describe un resultado observable y verificable.
- [x] Los flujos alternativos y de excepción están descritos o declaran **No aplica**.
- [x] Los supuestos y las dependencias de negocio están identificados o declaran **No aplica**.
- [x] El equipo puede proponer una talla relativa y señalar incertidumbres relevantes.
- [ ] No quedan preguntas de negocio que impidan estimar o aceptar la historia (PRD-XMS-001 sigue en Borrador, con decisiones abiertas en §8.2 y §8.3).

### 6. Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-001, CA-XMS-001, CA-XMS-002) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

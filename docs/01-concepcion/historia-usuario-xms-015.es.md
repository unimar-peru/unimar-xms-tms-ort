# Historia de Usuario US-XMS-015 — Seguir cada operación de extremo a extremo

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-015`
> **PRD Origen:** `PRD-XMS-001`
> **Adaptador:** `LGW-ORT-06`
> **Fase:** 1 — Concepción y Descubrimiento
> **Alcance:** local
> **Estado:** Borrador
> **Plantilla canónica:** `plantilla-historia-usuario` (Hub de Plantillas del estándar, S-01)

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

## Historia: `US-XMS-015` — Seguir cada operación de extremo a extremo

**Identificador:** `US-XMS-015`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-015
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Soporte y operaciones de TI (SUPUESTO, SP-XMS-09)
**Quiero** seguir cada operación desde SIL hasta el acuse o el rechazo con un mismo identificador de transacción, y que un fallo deje una sola línea de error con etapa y causa probable
**Para** reconstruir qué le pasó a una orden sin revisar los registros de cada sistema por separado.

### 2. Actores y Stakeholders

#### 2.1 Actor Principal

| Campo | Descripción |
|---|---|
| **Nombre** | Soporte y operaciones de TI (SUPUESTO, SP-XMS-09) |
| **Tipo** | Usuario Interno |
| **Descripción** | Averigua qué pasó con una orden y atiende lo que quedó sin entregar. |
| **Canal de interacción** | Herramientas de operación técnica de XMS; el detalle es de la Fase 2 |

#### 2.2 Actores Secundarios

| Actor | Rol en esta historia | Necesidad |
|---|---|---|
| SIL (sistema) | Origina la operación con su identificador | Adoptarlo si existe, crearlo solo si falta |
| LOGAWARE TMS (tercero) | No recibe el identificador | Enlazarse por `erpCodigo` y número de ORT |
| Planificador de SIL (SUPUESTO) | Pregunta qué pasó con una orden | Una respuesta sin esperar a TI |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    actor T as Soporte y operaciones de TI
    participant SIL as SIL
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    SIL->>XMS: Orden con identificador de transacción
    XMS->>XMS: Adopta el identificador, no lo regenera
    XMS->>LGW: Llama a ORT-06 con erpCodigo
    Note over XMS,LGW: LOGAWARE no recibe el identificador
    XMS-->>SIL: Acuse o rechazo con el mismo identificador
    T->>XMS: Busca por identificador, erpCodigo o número de ORT
    XMS-->>T: Vida de la orden y línea de error si falló
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-144](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-144.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Busca una orden | Cuando duda de su estado | Ve su vida en XMS: lectura, validación, llamada, acuse o rechazo |
| 2 | Lee un fallo | Cuando una etapa falla | Una sola línea con etapa y causa probable |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-022:**

- **Dado que** un identificador de transacción, un `erpCodigo` o un número de ORT
- **Cuando** se consulta
- **Entonces** se reconstruye la vida de la orden en XMS: lectura, validación, llamada, acuse o rechazo

**Escenario 2 — CA-XMS-023:**

- **Dado que** un mensaje de SIL con identificador de transacción
- **Cuando** XMS lo procesa
- **Entonces** el adaptador lo adopta, no lo regenera y lo devuelve con el acuse o el rechazo

**Escenario 3 — CA-XMS-024:**

- **Dado que** un fallo en cualquier etapa
- **Cuando** se registra
- **Entonces** queda una sola línea de error con la etapa y la causa probable

**Escenario 4 — CA-XMS-025:**

- **Dado que** una llamada a LOGAWARE
- **Cuando** XMS la envía
- **Entonces** el enlace con su orden es el `erpCodigo` y el número de ORT, no el identificador de transacción

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que toda orden se pueda seguir de extremo a extremo (objetivo O8).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** Una orden cruza SIL, el bus, XMS y LOGAWARE; sin un identificador común reconstruir su historia exige cotejar registros por separado (ADR-0096).
- **Incluye:** RF-XMS-015, solo para `EXPO` en contenedores FCL; la mitad de XMS del seguimiento.
- **No incluye:** El mecanismo de propagación del identificador, el formato del registro y su almacenamiento, que van a `docs/02-diseno` (ADR-0096 §2.8).

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-015 | Seguir cada operación de extremo a extremo | El identificador se adopta, nunca se regenera y acompaña la orden hasta el acuse o rechazo; con él, el `erpCodigo` o el número de ORT se reconstruye la vida de la orden; un fallo deja una línea de error con etapa y causa probable. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-14 | Toda operación se puede seguir de extremo a extremo: el identificador de transacción se adopta si existe, solo se crea si falta y nunca se regenera; LOGAWARE no lo recibe; un fallo deja una línea de error con etapa y causa probable | ADR-0096 (`Aceptado`); ADR-0095 (`Borrador`, solo propuesta) |
| RN-XMS-03 | El `erpCodigo` es la clave estable de la orden y no es el identificador de transacción: reenviar la misma clave actualiza, una clave nueva crea otra | Excel R-01, M-01; PRD-SIL-002 RN-ORT-04 y RN-ORT-15 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Mensaje sin identificador | SIL no lo trajo | Se crea en la primera etapa que lo recibe y desde ahí viaja sin cambiar |
| LOGAWARE no devuelve el identificador | El tercero no participa | El enlace con LOGAWARE es el `erpCodigo` y el número de ORT |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** Llevar el último identificador en «Datos adicionales» es propuesta por confirmar con LogAware (B-01).
- **Dependencias:** US-SIL-144 (la mitad de SIL); «Datos adicionales» (B-01); mecanismo de propagación en la Fase 2 (ADR-0096 §2.8; Shell.Aop, contexto y cabeceras son opciones de Fase 2).

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** M (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** El mecanismo de propagación es de la Fase 2 y puede cambiar la talla.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: trazabilidad | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: rastro de la operación | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Lo obligatorio es la garantía, no la técnica (ADR-0096 §2.8; ADR-0095 es `Borrador`, solo propuesta).
- Credenciales y token fuera del rastro (RNF-XMS-07, propuesta).
- Mecanismo, formato y almacenamiento del rastro: dependencia hacia `docs/02-diseno`.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-015, CA-XMS-022, CA-XMS-023, CA-XMS-024, CA-XMS-025) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

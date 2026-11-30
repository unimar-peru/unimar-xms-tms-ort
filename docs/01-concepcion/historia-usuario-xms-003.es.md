# Historia de Usuario US-XMS-003 — Validar la orden antes de llamar a LOGAWARE

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-003`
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

## Historia: `US-XMS-003` — Validar la orden antes de llamar a LOGAWARE

**Identificador:** `US-XMS-003`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-003
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Planificador de SIL (SUPUESTO, SP-XMS-09)
**Quiero** que el adaptador no llame a LOGAWARE si falta un dato obligatorio, las fechas son incoherentes, el peso o volumen no es mayor que cero, o el RUC no es válido o no existe en LOGAWARE, y que el motivo vuelva a SIL como rechazo
**Para** no gastar llamadas en vano y enterarme de inmediato de qué corregir.

### 2. Actores y Stakeholders

#### 2.1 Actor Principal

| Campo | Descripción |
|---|---|
| **Nombre** | Planificador de SIL (SUPUESTO, SP-XMS-09) |
| **Tipo** | Usuario Interno |
| **Descripción** | Confirma, corrige o anula solicitudes `EXPO` y necesita saber si la orden llegó a LOGAWARE o por qué no. |
| **Canal de interacción** | Pantallas de planificación de SIL (aviso, observación o estado de la solicitud) |

#### 2.2 Actores Secundarios

| Actor | Rol en esta historia | Necesidad |
|---|---|---|
| SIL (sistema) | Publica la orden y registra el rechazo | Recibir el motivo del rechazo |
| Adaptador de XMS (sistema) | Valida antes de llamar | No llamar con datos inválidos |
| LOGAWARE TMS (tercero, CLI-01) | Confirma si el RUC existe | Consulta de cliente solo cuando corresponde |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    actor P as Planificador de SIL
    participant SIL as SIL
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    SIL->>XMS: Entrega la orden por el bus
    XMS->>LGW: Consulta el cliente por RUC (CLI-01)
    LGW-->>XMS: Existe o no existe
    XMS->>XMS: Valida datos obligatorios, fechas, peso y volumen
    XMS-->>SIL: Rechazo con el motivo, sin llamar a ORT-06
    SIL-->>P: Muestra el motivo para corregir
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-137](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-137.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Corrige lo que se indica | Tras recibir el rechazo | La orden corregida vuelve a validarse |
| 2 | Consulta el motivo | Después del rechazo | Ve qué dato falta, qué fecha es incoherente o qué RUC falla |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-004:**

- **Dado que** una orden con un dato obligatorio vacío, fechas incoherentes o peso o volumen no mayor que cero
- **Cuando** XMS la valida
- **Entonces** no sale ninguna llamada a LOGAWARE y SIL recibe un rechazo con el motivo

**Escenario 2 — CA-XMS-005:**

- **Dado que** un RUC con dígito verificador inválido o que no existe en LOGAWARE
- **Cuando** XMS la valida
- **Entonces** no sale ninguna llamada a ORT-06 y SIL recibe un rechazo que lo dice

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que lo que no cumple no llegue a LOGAWARE (objetivo O3) y no se gaste el límite de llamadas por API (RNF-XMS-06).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** La validación del adaptador es la única defensa contra duplicados y rechazos evitables (R-14, B-17, PRD-XMS-001 §3).
- **Incluye:** RF-XMS-003, solo para `EXPO` en contenedores FCL.
- **No incluye:** El alta del cliente en LOGAWARE (CLI-02), el contenido de la orden (PRD-SIL-002), la tabla de campos obligatorios y el formato de fechas, que van a `docs/02-diseno`.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-003 | Validar antes de llamar | El adaptador no llama a LOGAWARE ante datos obligatorios vacíos, fechas incoherentes, peso o volumen no mayor que cero, o RUC inválido o inexistente; el motivo vuelve a SIL como rechazo. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-06 | La validación previa bloquea el envío: dato obligatorio vacío, maestro sin homologar, fechas incoherentes, peso o volumen no mayor que cero o cliente no válido no llegan a LOGAWARE, y el error vuelve a SIL con el motivo | Excel R-14, R-06, R-05, R-08 |
| RN-XMS-08 | Cliente válido: el RUC tiene 11 dígitos con dígito verificador válido y existe en LOGAWARE (CLI-01); si no existe se rechaza, y el alta del cliente queda fuera del alcance | Excel R-09, M-05 |
| RN-XMS-15 | Sin tareas de negocio: el adaptador informa a SIL el resultado de cada orden y no crea tareas ni bandejas para el Coordinador; la cola de errores y su alerta son operación técnica | D-019 (ver TN-XMS-04) |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| RUC no existe en LOGAWARE | CLI-01 no encuentra al cliente | Rechazo con ese motivo; el alta del cliente queda fuera del alcance |
| Consulta de cliente no disponible | LOGAWARE no responde a CLI-01 | Se trata como falla técnica (US-XMS-011); no se rechaza por RUC |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** Reglas de fechas (retiro < llenado < ingreso a puerto ≤ cut-off) y de RUC según el Excel (R-05, R-09); personas de uso SUPUESTO.
- **Dependencias:** PRD-SIL-002 (contenido y datos por defecto, RF-ORT-011, TN-XMS-05); Swagger de ORT-06 (B-02); modelo de datos de SIL (B-04).

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** M (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** La lista exacta de datos obligatorios depende de la Fase 2.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: validación previa | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: orden validada y cliente | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Lo que no cumple se rechaza antes de llamar (RNF-XMS-06).
- Sin tareas de negocio: el rechazo vuelve como aviso (RN-XMS-15, D-019).
- Campos obligatorios, fechas y consulta CLI-01: dependencia hacia `docs/02-diseno`.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-003, CA-XMS-004, CA-XMS-005) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

# Historia de Usuario US-XMS-009 — Publicar el acuse de LOGAWARE hacia SIL

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-009`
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

## Historia: `US-XMS-009` — Publicar el acuse de LOGAWARE hacia SIL

**Identificador:** `US-XMS-009`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-009
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Planificador de SIL (SUPUESTO, SP-XMS-09)
**Quiero** que cuando LOGAWARE acepte la orden SIL reciba por Kafka el número de ORT con el `erpCodigo` y el identificador de transacción
**Para** saber que mi orden llegó y poder seguirla en LOGAWARE.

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
| SIL (sistema) | Registra el acuse con el número de ORT | Recibir el número de ORT enlazado a su orden |
| LOGAWARE TMS (tercero) | Acepta la orden y devuelve el número | Responder con número en cada alta y actualización |
| Soporte y operaciones de TI (SUPUESTO) | Atiende la alerta si falta el número | Saber de inmediato que la respuesta vino incompleta |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    actor P as Planificador de SIL
    participant SIL as SIL
    participant KFK as Kafka (bus)
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    XMS->>LGW: Llama a ORT-06
    LGW-->>XMS: Acepta con el número de ORT
    XMS-->>KFK: Publica el acuse con erpCodigo e identificador de transacción
    KFK-->>SIL: Entrega el acuse
    SIL-->>P: Muestra que la orden llegó
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-138](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-138.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Consulta la orden | Tras la aceptación | Ve el número de ORT y que la orden llegó |
| 2 | Soporte recibe una alerta | Si la aceptación no trae número | Se registra y se investiga |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-015:**

- **Dado que** una aceptación de LOGAWARE
- **Cuando** XMS la recibe
- **Entonces** SIL recibe por Kafka el número de ORT, el `erpCodigo` y el identificador de transacción

**Escenario 2 — CA-XMS-016:**

- **Dado que** una aceptación sin número de ORT
- **Cuando** XMS la recibe
- **Entonces** se registra y se alerta a soporte

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que SIL reciba siempre el resultado de una orden aceptada (objetivo O2).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** El número de ORT debe guardarse junto a la clave (R-15) y la respuesta no lo documenta de forma consistente (B-15, PRD-XMS-001 §3).
- **Incluye:** RF-XMS-009, solo para `EXPO` en contenedores FCL.
- **No incluye:** El contrato del mensaje de acuse y el registro del acuse en SIL (US-SIL-138), que van a `docs/02-diseno` y a PRD-SIL-002.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-009 | Publicar el acuse hacia SIL | Si LOGAWARE acepta, SIL recibe por Kafka el número de ORT con el `erpCodigo` y el identificador de transacción; si no trae número, se alerta. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-12 | El acuse se publica siempre: si LOGAWARE acepta, SIL recibe el número de ORT con el `erpCodigo`; si la respuesta no lo trae, se alerta | Excel R-15, B-15 |
| RN-XMS-14 | Toda operación se puede seguir de extremo a extremo: el identificador de transacción se adopta si existe, solo se crea si falta y nunca se regenera; LOGAWARE no lo recibe; un fallo deja una línea de error con etapa y causa probable | ADR-0096 (`Aceptado`); ADR-0095 (`Borrador`, solo propuesta) |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Aceptación sin número de ORT | La respuesta no trae el número | Se registra y se alerta a soporte (CA-XMS-016, B-15 por validar) |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** La respuesta de ORT-06 trae el número en cada alta y actualización (SP-XMS-03).
- **Dependencias:** Confirmación de LogAware sobre el número en la respuesta (B-15); PRD-SIL-002 (registro del acuse en SIL).

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** S (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** Depende de que B-15 se confirme.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: respuesta hacia SIL | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: acuse de la orden | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- La respuesta vuelve por el mismo camino, el bus (RNF-XMS-01).
- Contrato del mensaje de acuse: dependencia hacia `docs/02-diseno`.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-009, CA-XMS-015, CA-XMS-016) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

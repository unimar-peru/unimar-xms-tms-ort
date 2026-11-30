# Historia de Usuario US-XMS-014 — Correlacionar cada orden con su número de ORT

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-014`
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

## Historia: `US-XMS-014` — Correlacionar cada orden con su número de ORT

**Identificador:** `US-XMS-014`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-014
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Soporte y operaciones de TI (SUPUESTO, SP-XMS-09)
**Quiero** que cada orden aceptada deje una correspondencia entre identificador de transacción, `erpCodigo` y número de ORT, con fecha y hora
**Para** poder conciliar lo que SIL envió con lo que LOGAWARE tiene.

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
| Adaptador de XMS (sistema) | Guarda la correspondencia al recibir el acuse | Alimentarla con la respuesta de ORT-06 |
| SIL (sistema) | Registra el acuse con el número | Enlazar la orden con su número de ORT |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    actor T as Soporte y operaciones de TI
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    LGW-->>XMS: Acepta con el número de ORT
    XMS->>XMS: Guarda identificador de transacción, erpCodigo y número de ORT, con fecha y hora
    T->>XMS: Consulta por cualquiera de los tres
    XMS-->>T: Devuelve la correspondencia
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-138](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-138.es.md), [US-SIL-144](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-144.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Consulta la correspondencia | Cuando investiga una orden | Ve identificador, `erpCodigo`, número de ORT y fecha y hora |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-021:**

- **Dado que** una orden aceptada
- **Cuando** XMS la registra
- **Entonces** existe una correspondencia entre identificador de transacción, `erpCodigo` y número de ORT, con fecha y hora

**Escenario 2 — CA-XMS-022:**

- **Dado que** un identificador de transacción, un `erpCodigo` o un número de ORT
- **Cuando** se consulta
- **Entonces** se reconstruye la vida de la orden en XMS: lectura, validación, llamada, acuse o rechazo

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que toda orden aceptada se pueda conciliar con LOGAWARE.

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** El número de ORT debe guardarse junto a la clave de la orden (R-15, PRD-XMS-001 §3).
- **Incluye:** RF-XMS-014, solo para `EXPO` en contenedores FCL.
- **No incluye:** La conciliación periódica con ORT-03, que es del PRD posterior de retorno, y la correlación con el contenedor (TN-XMS-03).

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-014 | Correlacionar cada orden | Cada orden aceptada deja una correspondencia entre identificador de transacción, `erpCodigo` y número de ORT, con fecha y hora. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-13 | Cada orden se correlaciona: se guarda la correspondencia entre identificador de transacción, `erpCodigo` y número de ORT, con fecha y hora | Excel R-15 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Aceptación sin número de ORT | La respuesta no lo trae | La correspondencia queda incompleta y se alerta (US-XMS-009) |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** La respuesta de ORT-06 trae el número en cada alta y actualización (SP-XMS-03).
- **Dependencias:** US-XMS-009; confirmación de B-15.

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** S (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** Depende de que B-15 se confirme.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: correlación | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: correspondencia de la orden | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- La correlación es orden, `erpCodigo` y número de ORT, sin contenedor (TN-XMS-03).
- Tabla de correspondencia: dependencia hacia `docs/02-diseno`.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-014, CA-XMS-021, CA-XMS-022) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

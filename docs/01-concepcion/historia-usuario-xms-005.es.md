# Historia de Usuario US-XMS-005 — Traducir el alta y el reenvío completo a ORT-06

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-005`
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

## Historia: `US-XMS-005` — Traducir el alta y el reenvío completo a ORT-06

**Identificador:** `US-XMS-005`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-005
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Equipo de XMS (SUPUESTO, SP-XMS-09)
**Quiero** que una orden válida se convierta al formato de ORT-06 con el N.° de solicitud como `erpCodigo`, y que un cambio viaje completo con la misma clave
**Para** que LOGAWARE cree la orden una vez y la actualice sin crear otra.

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
| SIL (sistema) | Emite alta o cambio con su clave | Que el cambio actualice y no cree otra orden |
| LOGAWARE TMS (tercero) | Crea con una clave nueva y actualiza con la misma | Recibir la orden completa en cada envío |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    participant SIL as SIL
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    SIL->>XMS: Alta de la orden con el N.° de solicitud
    XMS->>LGW: Alta con erpCodigo, sin N° de contenedor
    SIL->>XMS: Cambio de la misma orden
    XMS->>LGW: Reenvío completo con el mismo erpCodigo
    LGW-->>XMS: Actualiza la orden, no crea otra
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-132](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-132.es.md), [US-SIL-133](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-133.es.md), [US-SIL-134](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-134.es.md), [US-SIL-142](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-142.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Verifica el alta | Tras una orden válida | LOGAWARE la recibe con `erpCodigo` y sin N° de contenedor |
| 2 | Verifica el cambio | Tras corregir en SIL | LOGAWARE actualiza la misma orden |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-008:**

- **Dado que** una orden válida de alta
- **Cuando** XMS la traduce y la envía
- **Entonces** LOGAWARE la recibe con el N.° de solicitud como `erpCodigo` y sin N° de contenedor

**Escenario 2 — CA-XMS-009:**

- **Dado que** una orden ya enviada y corregida en SIL
- **Cuando** XMS la reenvía
- **Entonces** la reenvía completa con el mismo `erpCodigo` y LOGAWARE la actualiza sin crear otra

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que la orden de LOGAWARE refleje siempre lo último de SIL sin duplicados (objetivo O1).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** D-045 fija una orden por solicitud sin N° de contenedor y R-01 fija el `erpCodigo` como clave de actualización (PRD-XMS-001 §3).
- **Incluye:** RF-XMS-005, solo para `EXPO` en contenedores FCL.
- **No incluye:** La anulación (US-XMS-006), los campos de ORT-06, el formato de fechas y el formato exacto del `erpCodigo`, que van a `docs/02-diseno` (SP-XMS-02, B-18).

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-005 | Traducir el alta y el reenvío completo a ORT-06 | Una orden válida se convierte al formato de ORT-06 con el `erpCodigo` de la solicitud; un cambio viaja completo con la misma clave y actualiza. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-03 | El `erpCodigo` es la clave estable de la orden y no es el identificador de transacción: reenviar la misma clave actualiza, una clave nueva crea otra | Excel R-01, M-01; PRD-SIL-002 RN-ORT-04 y RN-ORT-15 |
| RN-XMS-16 | XMS traduce y no inventa: no completa datos de negocio por su cuenta; la conversión de formato sí es suya (propuesta: SIL emite el instante y el adaptador lo pasa a hora local de Lima, B-18, sin confirmar) | Excel R-06, R-16, B-18; PRD-SIL-002 TN-ORT-08 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Orden ya planificada en LOGAWARE | LOGAWARE rechaza el cambio por API | Rechazo de negocio, no se reintenta (US-XMS-010) |
| Valores por defecto sin dueño | ORT-06 exige datos que SIL no tiene | Por decidir (TN-XMS-05); el adaptador no los inventa |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** Formato del `erpCodigo` por validar (SP-XMS-02); zona horaria America/Lima (SP-XMS-07).
- **Dependencias:** Swagger de ORT-06 (B-02); «Datos adicionales» (B-01); PRD-SIL-002 (valores por defecto).

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** M (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** El Swagger de ORT-06 sigue pendiente de LogAware (B-02).

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: traducción | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: orden de transporte ORT-06 | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- El `erpCodigo` no es el identificador de transacción (RN-XMS-03).
- Formato de fechas y campos de ORT-06: dependencia hacia `docs/02-diseno`.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-005, CA-XMS-008, CA-XMS-009) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

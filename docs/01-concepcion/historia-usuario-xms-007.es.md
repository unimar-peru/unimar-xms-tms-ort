# Historia de Usuario US-XMS-007 — Autenticarse con LO-01 y mantener la sesión vigente

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-007`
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

## Historia: `US-XMS-007` — Autenticarse con LO-01 y mantener la sesión vigente

**Identificador:** `US-XMS-007`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-007
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Equipo de XMS (SUPUESTO, SP-XMS-09)
**Quiero** que el adaptador se autentique con LO-01 y vuelva a autenticarse cuando la sesión venza, sin intervención de nadie
**Para** que ninguna orden se pierda ni se rechace porque el token de 20 minutos venció.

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
| Planificador de SIL (SUPUESTO) | No nota el corte de sesión | Recibir su acuse o rechazo sin enterarse del vencimiento |
| LOGAWARE TMS (tercero) | Entrega un token de 20 minutos sin renovación automática | Que no se hagan inicios de sesión de más |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    XMS->>LGW: Autentica con LO-01
    LGW-->>XMS: Entrega el token (dura 20 minutos)
    XMS->>LGW: Llama a ORT-06
    LGW-->>XMS: Indica que ya no hay sesión
    XMS->>LGW: Se autentica de nuevo, una sola vez
    XMS->>LGW: Repite la llamada con el mismo erpCodigo
    LGW-->>XMS: Responde la orden
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Envía una orden con la sesión vencida o por vencer | Cuando llega una orden | La orden se envía y nadie nota el corte |
| 2 | Envía varias órdenes a la vez con la sesión por renovar | En ráfaga | Se hace un solo inicio de sesión (propuesta) |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-011:**

- **Dado que** una sesión vencida o por vencer
- **Cuando** llega una orden
- **Entonces** XMS se autentica de nuevo, la orden se envía y ni SIL ni el planificador notan el corte

**Escenario 2 — CA-XMS-012:**

- **Dado que** varias órdenes que llegan a la vez con la sesión por renovar
- **Cuando** XMS las procesa
- **Entonces** se hace un solo inicio de sesión (propuesta)

**Escenario 3 — CA-XMS-013:**

- **Dado que** un error de autenticación al llamar
- **Cuando** XMS lo recibe
- **Entonces** XMS se autentica de nuevo una sola vez y repite la llamada con el mismo `erpCodigo`; si el error persiste, se trata como falla técnica

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que la sesión vencida no se note (objetivo O5).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** LOGAWARE no soporta renovación del token y cierra la sesión cada 20 minutos (F-001, PRD-XMS-001 §3).
- **Incluye:** RF-XMS-007, solo para LOGAWARE por ORT-06.
- **No incluye:** La política exacta (cuándo renovar, cuántos intentos), el almacenamiento seguro del token y la reutilización entre llamadas, que van a `docs/02-diseno`.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-007 | Autenticarse con LO-01 y mantener la sesión vigente | La sesión nunca vence a mitad de una orden sin recuperarse; XMS vuelve a autenticarse sin intervención y con un solo inicio de sesión a la vez (propuesta). |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-09 | La sesión se renueva volviendo a autenticarse: el token de LO-01 dura 20 minutos y no hay renovación automática. Propuesta, por validar con LogAware: hacerlo antes del vencimiento, repetir una sola vez ante error de autenticación y un solo inicio de sesión a la vez | Excel F-001; SP-XMS-05 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Autenticación que falla otra vez | El error persiste tras volver a autenticarse | Se trata como falla técnica (US-XMS-011) |
| Un nuevo inicio de sesión invalida el token anterior | Respuesta pendiente de LogAware (pregunta 3) | Por validar; justifica el inicio de sesión único |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** Renovar a ~15 minutos, un reintento de autenticación y un solo inicio de sesión a la vez son propuesta (SP-XMS-05, SP-XMS-10: valor propuesto, por confirmar con LogAware, D-033).
- **Dependencias:** Las cuatro preguntas del token a LogAware (§8.2 del PRD): respuesta con token vencido, vencimiento en LO-01, invalidación por nuevo inicio y límite de llamadas.

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** L (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** Sin las cuatro respuestas de LogAware la talla puede cambiar; todo lo de RN-XMS-09 es propuesta.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: sesión con LO-01 | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: sesión con LOGAWARE | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Credenciales y token fuera de registros, avisos y rechazos (RNF-XMS-07, propuesta, por validar con Seguridad).
- Mecanismo de renovación y límites: dependencia hacia `docs/02-diseno`.
- Las cuatro preguntas del token son condición de entrada con LogAware.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-007, CA-XMS-011, CA-XMS-012, CA-XMS-013) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

# Historia de Usuario US-XMS-002 — Descartar los mensajes de versión menor

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-002`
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

## Historia: `US-XMS-002` — Descartar los mensajes de versión menor

**Identificador:** `US-XMS-002`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-002
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Equipo de XMS (SUPUESTO, SP-XMS-09)
**Quiero** que el adaptador descarte, con registro, el mensaje de una orden cuya versión es menor que la ya procesada
**Para** que un mensaje tardío o desordenado no revierta datos nuevos en LOGAWARE.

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
| SIL (sistema) | Publica la orden en el bus y registra la respuesta | Que su versión más reciente prevalezca |
| Adaptador de XMS (sistema) | Compara versiones y descarta lo obsoleto | Registrar cada descarte |
| LOGAWARE TMS (tercero) | No recibe lo obsoleto | Conservar los datos de la versión más reciente |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    participant KFK as Kafka (bus)
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    KFK->>XMS: Entrega la versión 2 de la orden
    XMS->>LGW: Envía la versión 2
    KFK->>XMS: Entrega después la versión 1
    XMS->>XMS: Descarta la versión 1 y lo registra
    Note over XMS,LGW: LOGAWARE conserva los datos de la versión 2
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-141](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-141.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Verifica el descarte | Cuando llega un mensaje de versión menor | El mensaje queda registrado como descartado y no hay llamada a LOGAWARE |
| 2 | Verifica los datos de la orden | Tras el descarte | La orden conserva los datos de la versión 2 |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-003:**

- **Dado que** que la versión 2 de una orden ya se procesó y llega después la versión 1
- **Cuando** XMS procesa la versión 1
- **Entonces** la 1 se descarta con registro, no se llama a LOGAWARE y la orden conserva los datos de la 2

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que un mensaje viejo no pise uno nuevo (objetivo O4 del PRD).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** LOGAWARE sobrescribe la orden si se reenvía la misma clave; un reenvío tardío o desordenado revierte datos nuevos (B-09, PRD-XMS-001 §3).
- **Incluye:** RF-XMS-002, solo para `EXPO` en contenedores FCL.
- **No incluye:** La mecánica de versionado (cómo se compara y se guarda la versión), que va a `docs/02-diseno` (B-09).

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-002 | Descartar mensajes de versión menor | Un mensaje con versión menor a la ya procesada de la misma orden se descarta con registro y no llega a LOGAWARE. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-05 | Un mensaje de versión menor se descarta, con registro; lo más reciente de SIL manda sobre lo ya enviado. La versión la entrega SIL (propuesta) | Excel B-09; PRD-SIL-002 RN-ORT-07 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Misma versión ya procesada | Llega otra vez un mensaje de la versión ya procesada | No vuelve a llamar a LOGAWARE (propuesta, RN-XMS-04) |
| Mensaje sin versión comparable | SIL no entrega la versión | Por validar: depende de SP-XMS-01 |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** SIL entrega una versión comparable en cada mensaje (SP-XMS-01).
- **Dependencias:** PRD-SIL-002 (RF-ORT-010, versión de la orden); mecánica de versionado en la Fase 2 (B-09).

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** S (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** Si SIL no entrega una versión comparable, la historia no puede cumplirse.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: control de versión | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: versión procesada por orden | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Un descarte deja registro (RNF-XMS-04).
- La mecánica del versionado es dependencia hacia `docs/02-diseno` (B-09).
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-002, CA-XMS-003) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

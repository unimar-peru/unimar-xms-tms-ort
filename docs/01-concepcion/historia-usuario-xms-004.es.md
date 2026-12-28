# Historia de Usuario US-XMS-004 — Homologar ubicaciones y catálogos

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.3-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-004`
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

## Historia: `US-XMS-004` — Homologar ubicaciones y catálogos

**Identificador:** `US-XMS-004`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-004
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Planificador de SIL (SUPUESTO, SP-XMS-09)
**Quiero** que cada ubicación, tipo de servicio, unidad y centro de costo se traduzca con su equivalencia y que, si falta, el rechazo diga cuál (tipo y categoría de carga: excepción de RN-XMS-07)
**Para** que LOGAWARE no cree maestros duplicados por un nombre mal escrito.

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
| SIL (sistema) | Emite los valores de SIL y registra el rechazo | Saber qué equivalencia falta |
| Adaptador de XMS (sistema) | Traduce con la tabla de equivalencias | Enviar solo nombres homologados |
| Dueño de las equivalencias (XMS, D-011) y de los datos de lugar (MDM, que XMS proyecta) | Mantiene las equivalencias SIL → LOGAWARE y los datos de lugar, respectivamente | Una única fuente de verdad por tipo de dato |
| LOGAWARE TMS (tercero) | Recibe nombres y direcciones homologados | No crear maestros por un nombre distinto |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    participant SIL as SIL
    participant XMS as Adaptador de XMS
    participant EQ as Equivalencias (XMS y lugares de MDM)
    participant LGW as LOGAWARE TMS
    SIL->>XMS: Orden con valores de SIL
    XMS->>EQ: Busca la equivalencia de cada valor
    alt Todas tienen equivalencia
        XMS->>LGW: Envía con nombre y dirección homologados
    else Falta una equivalencia
        XMS-->>SIL: Rechazo que dice cuál falta
    end
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-134](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-134.es.md), [US-SIL-142](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-142.es.md), [US-SIL-143](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-143.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Recibe el rechazo de homologación | Cuando falta una equivalencia | Sabe cuál valor no tiene equivalencia |
| 2 | Verifica la coherencia de una ubicación | En cada envío | Nombre y dirección llegan iguales a LOGAWARE |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-006:**

- **Dado que** una ubicación, tipo de servicio, unidad o centro de costo sin equivalencia
- **Cuando** XMS intenta enviarla
- **Entonces** la orden no se envía y el rechazo dice cuál falta; ninguno de esos datos viaja sin homologar (tipo y categoría de carga: excepción de RN-XMS-07)

**Escenario 2 — CA-XMS-007:**

- **Dado que** una ubicación homologada
- **Cuando** XMS la envía
- **Entonces** su nombre y su dirección llegan a LOGAWARE exactamente iguales en cada envío

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que ningún nombre sin homologar llegue a LOGAWARE y no se dupliquen maestros (RR-XMS-05).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** LOGAWARE crea maestros por su cuenta si un nombre no coincide; esta validación es la única defensa (R-07, R-08, B-17, PRD-XMS-001 §3).
- **Incluye:** RF-XMS-004, solo para `EXPO` en contenedores FCL.
- **No incluye:** Las tablas de equivalencias y su validación contra LOGAWARE, que van a `docs/02-diseno` (B-03, B-10, B-17).

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-004 | Homologar ubicaciones y catálogos | Cada valor se traduce con su equivalencia; sin equivalencia no se envía y el rechazo dice cuál falta (tipo y categoría de carga: excepción de RN-XMS-07). |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-07 | Homologación estricta: ubicaciones, tipo de servicio, unidad y centro de costo se envían solo con su equivalencia; cada ubicación viaja siempre con el mismo nombre y la misma dirección. **Excepción, solo en `LGW-ORT-06`:** la categoría de carga (tipo de producto) y el tipo de carga (producto) viajan con el código y el nombre de SIL; su equivalencia es opcional y, si está vigente, manda | Excel R-07, R-08, B-17; [D-073](../../DECISIONS.md#decisiones-locales) |
| RN-XMS-06 | La validación previa bloquea el envío: dato obligatorio vacío, maestro sin homologar, fechas incoherentes, peso o volumen no mayor que cero o cliente no válido no llegan a LOGAWARE, y el error vuelve a SIL con el motivo | Excel R-14, R-06, R-05, R-08 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Sin equivalencia | Falta la equivalencia de un valor | No se envía; rechazo con el valor faltante |
| Varias equivalencias faltantes | Faltan dos o más | Por validar: el rechazo las lista todas o solo la primera |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** LOGAWARE crea esos maestros automáticamente y quizá no puede desactivarse (SP-XMS-06).
- **Dependencias:** Dueño de las equivalencias decidido (XMS; datos de lugar de MDM, D-011); equivalencias de ubicaciones (B-03) y tipos de servicio (B-10) en la Fase 2.

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** L (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** Sin decidir el dueño de las equivalencias, la talla puede crecer; la historia consume las equivalencias sin decidir quién las mantiene.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: homologación | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: tablas de equivalencias | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Homologación estricta, sin valores libres (RN-XMS-07).
- El dueño de las equivalencias quedó decidido por el propietario (D-011): las equivalencias son de XMS y los datos de lugar, de MDM.
- Tablas y validación contra LOGAWARE: dependencia hacia `docs/02-diseno`.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-004, CA-XMS-006, CA-XMS-007) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |
| 0.1.2 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Dueño de las homologaciones decidido (TN-XMS-01, D-011): se corrige lo que decía «por decidir»; sin cambios de requisitos ni criterios |
| 0.1.3 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | Descripción, CA-XMS-006, RF-XMS-004 y RN-XMS-07: en `LGW-ORT-06`, categoría y tipo de carga viajan con el código y el nombre de SIL y su equivalencia es opcional (D-073) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

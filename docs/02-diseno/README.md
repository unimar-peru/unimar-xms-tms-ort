# Fase 2 — Diseño y Arquitectura

> **Hub de fase.** Puerta de salida: **Baseline de Diseño Aprobado**.
> Los artefactos obligatorios de esta fase se pre-crean en borrador en el alta del
> satélite desde su plantilla canónica ([ADR-0149](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0149-scaffolding-artefactos-alta-satelite.es.md)); los opcionales quedan **sugeridos** aquí y se instancian a demanda.

## Artefactos obligatorios

- [Blueprint de Producto BP-XMS-001](./blueprint-xms-001.es.md) — diseño de solución del adaptador `LGW-ORT-06`: vistas de contexto, contenedores y componentes, tubería, modelo de datos, contratos, secuencias, transversales y trazabilidad RF-XMS → componente (v0.1.0, borrador redactado).
- [Historia Funcional FS-XMS-001](./historia-funcional-xms-001.es.md) — el comportamiento funcional de `LGW-ORT-06` de punta a punta: flujo principal de 12 pasos, 10 flujos de excepción con lo que ve el usuario, reglas, estados y 25 escenarios trazados a CA-XMS (v0.1.0, borrador redactado).

## Documentos de diseño

- [Plan de implementación de XMS](./plan-implementacion-xms-001.es.md) — base del broker y primer adaptador (`LGW-ORT-06`) en tres incrementos progresivos; reutiliza lo de unilog y fija los principios de diseño (SOLID, Clean Architecture, Clean Code, patrones y componentización); incluye el avance de los Incrementos 1 y 2 (v0.4.0, borrador).
- [Matriz RF → CA → prueba de XMS](./matriz-rf-ca-prueba-xms-001.es.md) — los 15 RF y los 25 CA de PRD-XMS-001 con las pruebas que los cubren (unitarias, de contrato, del adaptador completo y de extremo a extremo), las reglas de diseño y seguridad con su prueba y la compuerta pendiente del contraste con LogAware (v0.1.0, borrador).
- [Contrato de `LGW-ORT-06`](./contrato-lgw-ort06-xms-001.es.md) — lo que XMS exige del `data` de SIL (propuesta a SIL), cómo cada dato llega a ORT-06, las llamadas de apoyo LO-01 y CLI-01, la clasificación de las respuestas y las discrepancias del Excel con su resolución (v0.1.0, propuesta).
- [AsyncAPI del acuse `xms.tms-order.event`](./asyncapi-acuse-tms-xms-001.yaml) — el acuse de ADR-0304 que XMS publica hacia el emisor: `accepted`, `rejected`, `failed` y `cancelled`, clave `dispatchId` (1.0.0, D-057).
- [OpenAPI de la anulación en el TMS](./openapi-anulacion-tms-xms-001.yaml) — `POST /api/v1/tms/order-cancellations` con `Idempotency-Key`, 200/409/422/503 (1.0.0, D-058).
- [Catálogo de adaptadores de XMS](./catalogo-adaptadores-xms.es.md) — gramática del código `SIS`, `SIS-FAM`, `SIS-FAM-NN` para identificar adaptadores solos o agrupados, y su registro inicial (propuesta).

## Sugeridos (opcionales — no scaffoldeados)

- Mapa de Contextos Acotados — opcional; instáncialo a demanda si aplica.
- Especificación UX / wireframes — opcional; instáncialo a demanda si aplica.

## Estado de la fase

Puerta de salida **Baseline de Diseño Aprobado**: pendiente. El plan de implementación, el catálogo de adaptadores, la matriz y el contrato están en `Borrador`; el blueprint y la historia funcional están redactados en `Borrador`. El Incremento 2 está construido «100 % contra simulador, cierre condicional».

- **Agentes involucrados:** `unimar-architect` (plan, catálogo y blueprint) y `unimar-analyst` (historia funcional).
- **Entradas:** [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md), la [visión de producto](../01-concepcion/vision-producto-xms.es.md), las historias y el backlog de Fase 1.
- **Salidas hacia la Fase 3:** el orden de construcción por incrementos, la convención de código de adaptadores y las decisiones locales D-003 a D-006, D-008 a D-011 y D-017 a D-025 de [DECISIONS.md](../../DECISIONS.md).
- **Pendientes que condicionan la puerta:** ADR por proponer en `unimar_arch` (atributos de adaptador en ADR-0096; aceptar ADR-0216 y enmendar ADR-0011 para .NET), aceptación de ADR-XMS-001, topic y `ce_type` de entrada que fija SIL, y respuesta de LogAware a B-01, B-02 y a las preguntas del token.

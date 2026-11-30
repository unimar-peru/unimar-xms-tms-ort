# Fase 1 — Concepción y Descubrimiento

> **Hub de fase.** Puerta de salida: **Aprobación de Negocio**.
> Los artefactos obligatorios de esta fase se pre-crean en borrador en el alta del
> satélite desde su plantilla canónica ([ADR-0149](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0149-scaffolding-artefactos-alta-satelite.es.md)); los opcionales quedan **sugeridos** aquí y se instancian a demanda.

## Artefactos obligatorios

- [PRD](./prd-xms-001.es.md) — `prd-xms-001.es.md`: adaptador de XMS hacia LOGAWARE por ORT-06 (v0.1.0, borrador redactado; solo EXPO y solo la ida)
- [Historias de Usuario US-XMS-001 a 015](./historia-usuario-xms-001.es.md) — una por requisito del PRD, de [US-XMS-001](./historia-usuario-xms-001.es.md) a [US-XMS-015](./historia-usuario-xms-015.es.md) (borrador redactado)
- [Backlog Ágil](./backlog-agil-xms-001.es.md) — orden de construcción de las 15 historias en cuatro sprints propuestos, sin fechas (v0.1.0, borrador redactado)

## Documentos complementarios

- [Visión de Producto y Arquitectura de XMS](./vision-producto-xms.es.md) — qué es XMS como Integration Broker corporativo, su alcance, principios, capacidades, calidad y hoja de ruta por horizontes; solo el adaptador de LOGAWARE por ORT-06 está definido, lo demás es visión objetivo (v0.2.0, borrador).

## Vista conceptual

![Integración de SIL con LOGAWARE por ORT-06, de punta a punta](./anexos/integracion-sil-logaware-ort06.svg)

La orden baja de SIL por Kafka al adaptador de XMS, que la traduce y la envía a LOGAWARE; el resultado vuelve a SIL con el mismo `transactionId`. Los umbrales de reintento y pausa son propuesta.

![Visión conceptual de XMS como Integration Broker](./anexos/vision-conceptual-xms.svg)

XMS entre los sistemas externos y la suite SCM, con el programador de cron y lotes y el módulo de configuración por adaptador como visión objetivo. Lo definido es solo LOGAWARE por ORT-06.

## Sugeridos (opcionales — no scaffoldeados)

- Business Case ROI — opcional; instáncialo a demanda si aplica.

## Estado de la fase

Puerta de salida **Aprobación de Negocio**: pendiente. `PRD-XMS-001`, sus 15 historias y su backlog están redactados en `Borrador` y el PRD no tiene aprobadores designados.

- **Agentes involucrados:** `unimar-pm` (PRD), `unimar-analyst` (historias y backlog) y `unimar-architect` (visión de producto y arquitectura).
- **Entradas:** PRD-SIL-002 de unimar-unilog (rama `feature/prd-sil-002-ort06`, aún sin fusionar), la especificación `UNILOG_ORT06_Especificacion_Integracion v0.1` y las decisiones D-014, D-045 y D-087 de unimar-unilog.
- **Salidas hacia la Fase 2:** el contrato de ORT-06, las tablas de homologación y la política de sesión, reintentos y cola de errores.
- **Salida de diseño:** el [plan de implementación](../02-diseno/plan-implementacion-xms-001.es.md) y el [catálogo de adaptadores](../02-diseno/catalogo-adaptadores-xms.es.md) (código `LGW-ORT-06`) viven en la Fase 2.
- **Pendientes que condicionan la puerta:** respuesta de LogAware a B-01, B-02 y a las cuatro preguntas del token; aprobadores del PRD.

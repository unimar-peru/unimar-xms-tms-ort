# Catálogo de adaptadores de XMS (propuesta)

> **Artefacto:** Catálogo de adaptadores (documento de diseño)
> **Identificador:** `CAT-XMS-001`
> **Fase:** 2 — Diseño y Arquitectura
> **Alcance:** local
> **Estado:** Borrador (propuesta)
> **Versión:** 0.3.0
> **Plantilla canónica:** sin plantilla canónica
> **Deriva de:** [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md) y [plan de implementación](./plan-implementacion-xms-001.es.md)

---

## Resumen ejecutivo

Cada adaptador de XMS lleva un **código estable** con tres niveles: sistema (`SIS`), familia (`SIS-FAM`) y adaptador (`SIS-FAM-NN`). El código sigue los códigos de API del proveedor, no lleva dirección ni modo (son atributos) y de él nacen la configuración, el proyecto, el grupo de consumo y la DLQ, los atributos de traza (y el atributo del topic de salida), la correlación, las alertas y los documentos. El **registro** de este catálogo es la única fuente: ningún código existe fuera de él. Hoy registra `LGW-ORT-06` y dos llamadas internas del proveedor; `LGW-ORT-03` y `LGW-ORT-07` quedan reservados y fuera del alcance de PRD-XMS-001.

**Todo este documento es propuesta.** La adición de atributos de traza al vocabulario canónico es una **propuesta a `unimar_arch`** (ver más abajo), no un estándar.

## Gramática del código

| Nivel | Formato | Ejemplo | Para qué |
| :--- | :--- | :--- | :--- |
| Sistema (grupo mayor) | `<SIS>` | `LGW` = LOGAWARE | Agrupar todo lo de un tercero |
| Familia (grupo) | `<SIS>-<FAM>` | `LGW-ORT` (órdenes de transporte) | Agrupar adaptadores de una familia de API |
| Adaptador | `<SIS>-<FAM>-<NN>` | `LGW-ORT-06` | Identificar un adaptador solo |

- `SIS` y `FAM`: letras mayúsculas ASCII; `NN`: dos dígitos. El código completo es único en el registro.
- **El código no lleva dirección ni modo.** Entrada o salida y por evento, cron o lotes son **atributos** del adaptador: si pasa de evento a lotes, el código no cambia.
- `NN` sigue el número de la API del proveedor cuando existe (ORT-06 de LOGAWARE). Un adaptador de prueba usa su propio código (por ejemplo `ECO-TST-00`) y nunca se registra como adaptador de producción.
- **Llamada interna del proveedor:** una llamada del proveedor que un adaptador usa sin desplegarse sola (`LGW-LO-01`, `LGW-CLI-01`) lleva código con la misma gramática para trazarla, pero se registra como llamada y no como adaptador.

## Reglas de altas y de cambios

1. **Alta.** Un adaptador nuevo se añade con una fila en el registro **antes** de crear su proyecto; la fila nombra el PRD que lo define. La prueba de arquitectura del incremento 0 falla si un proyecto de adaptador no tiene fila.
2. **El código no se reutiliza ni se renumera.** Un adaptador retirado conserva su fila con estado `retirado` y su código no vuelve a asignarse.
3. **Cambio de atributo no es cambio de código.** Dirección, modo y estado se editan en la fila sin tocar el código.
4. **Estados:** `reservado` (código apartado, sin construir), `en diseño`, `en construcción`, `activo`, `retirado`.
5. **Un cambio en la gramática** (nuevo nivel, nuevo formato) requiere decisión local en `DECISIONS.md` y, si toca el vocabulario común, propuesta a `unimar_arch` (S-06).
6. Cada fila se cita desde el PRD, las historias y el backlog del adaptador por su código.

## Dónde se usa el código

| Uso | Convención propuesta | Estado |
| :--- | :--- | :--- |
| Configuración | `Xms:Adapters:LGW-ORT-06:*`; lo común al sistema en `Xms:Adapters:LGW:*` | Propuesta |
| Proyecto y espacio de nombres | `Unimar.Xms.Adapters.Lgw.Ort06` (nombres de .NET en inglés y PascalCase); lo común al sistema en `Unimar.Xms.Adapters.Lgw` y lo común a todo adaptador en `Unimar.Xms.Adapters.Common` | Construido ([D-018](../../DECISIONS.md#decisiones-locales)) |
| Topics, reintento y DLQ | Salida: el acuse de ADR-0304 en `xms.tms-order.event` **por agregado de integración**, sin el código del adaptador (el código vive en el atributo `unimar.adapter.code`; [D-057](../../DECISIONS.md#decisiones-locales)). Entrada: `ServiceOrderSent` de SIL en `sil.job.event`, filtrado por el sistema destino del adaptador (`LOGAWARE_TMS`, [D-055](../../DECISIONS.md#decisiones-locales)). Grupo de consumo `xms-lgw-ort-06` y DLQ `dlq.xms-lgw-ort-06`, **por adaptador** (cada adaptador procesa y falla por separado). Reintento **en sitio**, sin topics `reintento.*` ([D-008](../../DECISIONS.md#decisiones-locales); ADR-0249 D10). Formato base: [ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md), `Aceptado` | Decidido en D-008 y D-009; el agregado `entrega-orden-transporte` espera su fila en el catálogo de eventos (ADR-0249 D15) y los nombres de entrada, su fijación por SIL |
| Registros, trazas y métricas | Atributos `unimar.adapter.code`, `unimar.adapter.family` y `unimar.adapter.system` | **Propuesta a `unimar_arch`** (ver abajo) |
| Correlación | Columna `adapter_code` en la tabla de correlación; filtro por código exacto o por prefijo (`LGW-ORT`, `LGW`) | Propuesta |
| Alertas y cola de errores | Etiqueta de adaptador; alerta por adaptador o por grupo; la DLQ conserva el nombre por grupo de consumo | Propuesta |
| Monitor de Integraciones (visión) | Filtro por adaptador o por grupo con el mismo prefijo | Visión objetivo, sin construir |
| Documentos | PRD, historias y backlog citan el código del adaptador | Propuesta |

### Propuesta a `unimar_arch`: atributos del adaptador en el vocabulario de ADR-0096

[ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) §2.1 (`Aceptado`) fija el vocabulario canónico con prefijo `unimar.` y **hoy no incluye** `unimar.adapter.code`, `unimar.adapter.family` ni `unimar.adapter.system`. Mientras no exista un ADR aceptado que los añada, **no son estándar**: XMS los usa como convención local marcada «propuesta» y la adición se plantea en `unimar_arch` (enmienda de ADR-0096 o ADR nuevo). Esa decisión no se toma desde este repositorio.

## Registro de adaptadores

| Código | Sistema | Familia | API del proveedor | Dirección | Modo | Estado | PRD que lo define |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `LGW-ORT-06` | `LGW` (LOGAWARE) | `ORT` (órdenes de transporte) | ORT-06: crear, cambiar o anular la orden de transporte | Salida | Por evento | En construcción: construido y probado contra el simulador, **cierre condicional** hasta contrastarlo con el sandbox de LogAware ([matriz](./matriz-rf-ca-prueba-xms-001.es.md)) | [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md) |

### Llamadas internas del proveedor (no son adaptadores)

| Código | Sistema | Familia | API del proveedor | Dirección | Modo | Estado | PRD que lo define |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `LGW-LO-01` | `LGW` | `LO` (autenticación) | LO-01: inicio de sesión y token | Salida | Bajo demanda, dentro de `LGW-ORT-06` | Construida en `Unimar.Xms.Adapters.Lgw` (ruta y cuerpo por analogía, por confirmar con el Swagger) | [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md) |
| `LGW-CLI-01` | `LGW` | `CLI` (clientes) | CLI-01: comprobación del cliente por RUC | Salida | Bajo demanda, dentro de `LGW-ORT-06` | Construida en `Unimar.Xms.Adapters.Lgw` (ruta y respuesta por analogía, por confirmar con el Swagger) | [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md) |

### Reservados, no construidos

| Código | Sistema | Familia | API del proveedor | Dirección | Modo | Estado | PRD que lo define |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `LGW-ORT-03` | `LGW` | `ORT` | ORT-03 (por validar su alcance con LogAware) | Por definir | Por definir | Reservado: fuera de alcance de PRD-XMS-001 | Sin PRD |
| `LGW-ORT-07` | `LGW` | `ORT` | ORT-07 (por validar su alcance con LogAware) | Por definir | Por definir | Reservado: fuera de alcance de PRD-XMS-001 | Sin PRD |

> Los códigos reservados solo apartan el número para que nadie lo use; no implican compromiso de construcción ni de fecha.

## Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Borrador inicial: gramática, reglas, tabla de usos y registro con `LGW-ORT-06`, llamadas internas y reservados |
| 0.2.0 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Fila «Topics, reintento y DLQ» corregida (D-008, D-009): el topic de salida ya no lleva el código del adaptador, que vive en `unimar.adapter.code`; grupo y DLQ por adaptador; reintento en sitio sin topics `reintento.*` |
| 0.3.0 | 2026-11-17 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Incremento 2: `LGW-ORT-06` pasa a «en construcción» (construido y probado contra el simulador, cierre condicional); `LGW-LO-01` y `LGW-CLI-01` construidas como llamadas internas; proyectos `Adapters.Common` y `Adapters.Lgw` |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

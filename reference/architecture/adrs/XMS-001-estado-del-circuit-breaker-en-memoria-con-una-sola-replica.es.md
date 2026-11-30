---
adr: XMS-001
estado: Aceptado
supersede: []
deprecia_reglas: []
ambito_runtime: dotnet
---
# [ADR XMS-001](./XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md): El estado del circuit breaker de XMS vive en memoria mientras haya una sola réplica

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Aceptado-256c27?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.3.0-042139?style=flat-square" alt="Versión">
</p>

> Estado: Aceptado
> Fecha: 2026-11-17 (enmendado el 2026-11-20, v0.3.0)
> Owner: Arquitectura XMS (aarroyo)
> Overrides: [ADR-0011](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0011-patrones-resiliencia-tolerancia-fallos.es.md), punto 1 (Circuit Breaker Distribuido con estado en Redis)
> Fase relacionada: Diseño
> Artefactos relacionados: [Blueprint BP-XMS-001](../../../docs/02-diseno/blueprint-xms-001.es.md) (§6.3, §9, T-01) · [Plan PLAN-XMS-001](../../../docs/02-diseno/plan-implementacion-xms-001.es.md) (incremento 1) · [DECISIONS.md D-010](../../../DECISIONS.md#decisiones-locales) y [D-036](../../../DECISIONS.md#decisiones-locales)

---

## 1. Contexto

XMS llama a LOGAWARE por ORT-06, LO-01 y CLI-01. [ADR-0011](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0011-patrones-resiliencia-tolerancia-fallos.es.md) (`Aceptado`) exige proteger toda salida con un circuit breaker y, en su punto 1, dice que el estado del circuito (abierto, cerrado, semiabierto) **DEBE** almacenarse en el clúster Redis compartido y no en la memoria del proceso, para que un nodo que abre el circuito lo propague a sus pares. Ese punto nombra además Opossum, que es una librería de Node. La librería de resiliencia de .NET la fija la fila **Polly** del [stack tecnológico autorizado de .NET](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/stack-tecnologico-autorizado-dotnet.es.md), que remite a ADR-0011; el ADR que la decidiría para .NET, [ADR-0216](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0216-la-resiliencia-dotnet-se-decide-por-primera-vez.es.md), está en `Borrador` y **no vincula** (SD-03): este ADR no se apoya en él.

XMS arranca con **una sola réplica** del host `xms-api` ([D-003](../../../DECISIONS.md#decisiones-locales); [Blueprint §8](../../../docs/02-diseno/blueprint-xms-001.es.md#8-vista-de-despliegue)). Con una réplica no hay pares a quienes propagar el estado: el breaker local y el distribuido se comportan igual. Exigir Redis desde el incremento 1 añadiría un componente más que desplegar, asegurar y operar sin un dolor medido hoy. Cumplir la letra del punto 1 de ADR-0011 y no divergir no es posible sin ese componente, y declarar el breaker en memoria como «cumplimiento» sería falso (SD-05). Por eso se declara como **divergencia**.

> **Enmienda v0.2.0 ([D-036](../../../DECISIONS.md#decisiones-locales), _enmienda v0.2.0_):** «una sola réplica» se impone con un candado de líder en SQL Server (`sp_getapplock` de sesión, sin TTL): consume UNA réplica **por adaptador** y una segunda es respaldo en espera, así que el breaker, el limitador de llamadas ([D-033](../../../DECISIONS.md#decisiones-locales)) y el token de sesión de LO-01 viven en el proceso del líder. La condición de salida habla de más de una réplica **activa por adaptador** y sigue sin cumplirse. **Alcance: por adaptador, no por proveedor.** Hoy hay un solo adaptador de LOGAWARE; con un segundo (ORT-07, ORT-03) el breaker, el limitador, la sesión y el candado de líder deberían ser por proveedor, y la condición de salida 2 se cumple (ver abajo).
>
> **Nota v0.3.0 ([D-045](../../../DECISIONS.md#decisiones-locales)):** el breaker deja de ser código propio de XMS: es `IKeyedCircuitBreaker` de la shell `Unimar.Shells.Net.Resilience` 0.1.0, con la clave igual al código del adaptador ([ADR-0216](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0216-la-resiliencia-dotnet-se-decide-por-primera-vez.es.md), `Aceptado`). El estado sigue en memoria por la regla de ADR-0216 D3 (sin una declaración de visibilidad entre nodos, el breaker es en proceso) y la contradicción con el punto 1 de ADR-0011 la lleva G-443 de `unimar_arch`. D-010 queda superada como mecanismo propio; la condición de salida de este ADR sigue vigente. El estado de este ADR no se cambia aquí: retirarlo o revisarlo es decisión del propietario (S-27).

## 2. Factores de Decisión

- ADR-0011 es `Aceptado` y su punto 1 es literal: estado en Redis compartido.
- Hay una sola réplica de `xms-api`; el estado compartido no cambia el comportamiento observable.
- Redis sin segundo nodo es un componente operativo (alta disponibilidad, secretos, monitoreo) sin beneficio presente.
- Opossum no aplica al stack .NET; la librería es Polly, por el stack autorizado y no por un ADR de resiliencia .NET (ADR-0216 es `Borrador`).
- El breaker debe quedar **tras un puerto** para que cambiar el almacén del estado no toque al adaptador.
- Pausar el consumo con el circuito abierto es parte del diseño de reintento en sitio ([ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) D10, [D-008](../../../DECISIONS.md#decisiones-locales)).

## 3. Opciones Consideradas

| Opción | Resumen | Ventajas | Desventajas |
| :--- | :--- | :--- | :--- |
| A. Estado en Redis compartido desde el incremento 1 | Cumple la letra del punto 1 de ADR-0011 | Sin divergencia; listo para varias réplicas | Un componente más que operar sin dolor presente; con una réplica no cambia nada observable |
| **B. Estado en memoria (Polly) tras un puerto, divergencia declarada** | El estado del circuito vive en el proceso mientras haya una sola réplica | Sin componente nuevo; mismo comportamiento con una réplica; el puerto deja la salida abierta | Diverge de un ADR `Aceptado`: exige este ADR, su condición de salida y una deuda registrada |
| C. Sin circuit breaker | Solo reintento y tiempo límite | Menos piezas | Incumple ADR-0011 en su conjunto y no aísla a LOGAWARE; contradice el diseño de pausa del consumo |

## 4. Decisión

Se adopta la **opción B**. **Overrides: ADR-0011 (punto 1).** El estado del circuit breaker de XMS vive **en la memoria del proceso**, con `Polly.Core` **tras un puerto** (el dominio y la aplicación no conocen a Polly; desde la v0.3.0, el de la shell `Resilience`), durante el incremento 1 y mientras el host tenga **una sola réplica**.

- Lo demás de ADR-0011 se cumple: toda salida hacia LOGAWARE lleva breaker, reintento con espera creciente y la lógica de dominio permanece agnóstica a estos patrones (puntos 2 y 3). El punto 4 (circuit breaking del gateway) no aplica a XMS, que no expone API de negocio.
- El breaker se acopla al consumo: con el circuito abierto se pausan **todas** las particiones y se reanuda en semiabierto; un fallo de infraestructura no cuenta contra el techo de reintentos de la orden ([D-008](../../../DECISIONS.md#decisiones-locales)).
- **No se presenta como cumplimiento de ADR-0011.** Los documentos de XMS lo llaman divergencia declarada.

### Divergence Justification

1. **Con una réplica, el comportamiento es el mismo.** El motivo del punto 1 de ADR-0011 es propagar el estado entre nodos; sin segundo nodo no hay a quién propagarlo.
2. **Redis solo para esto sería coste sin dolor.** Un clúster Redis exige operación propia que hoy no existe en el plan de XMS, y no hay incidente ni medición que lo justifique.
3. **La letra del ADR no encaja con el stack.** Nombra a Opossum (Node); XMS usa Polly, la librería del stack autorizado de .NET. El ADR que decidiría la resiliencia para .NET (ADR-0216) sigue en `Borrador` y no se invoca.
4. **La divergencia es reversible.** El puerto permite pasar a un estado compartido sin tocar al adaptador.

### Condición de salida

Esta divergencia **caduca** y se reemplaza por estado compartido, o este ADR se revisa, en cuanto ocurra **cualquiera** de estas dos cosas:

1. El host `xms-api` se despliega con **más de una réplica activa por adaptador** _(enmienda v0.2.0: con el candado de líder de D-036, la segunda réplica es respaldo y no activa)_.
2. Dos o más adaptadores del **mismo proveedor** entran en el mismo proceso, por ejemplo un segundo adaptador de LOGAWARE (`LGW-ORT-07`, `LGW-ORT-03`) _(enmienda v0.2.0: cada adaptador hoy crea su propia conexión, y con ella su sesión, su limitador y su breaker por código de adaptador)_. Entonces la sesión LO-01, el limitador, el breaker y el candado de líder dejan de ser por adaptador y pasan a un **ámbito de proveedor**, porque el recurso protegido (LOGAWARE) es uno solo: con dos sesiones de las mismas credenciales pueden invalidarse entre sí, y el límite real de llamadas pasa a ser la suma de los límites.

La condición se comprueba antes de aprobar el cambio de réplicas o el segundo adaptador del mismo proveedor, y **ese diseño** (ámbito de proveedor, líder por sistema o por adaptador) **se decide en una enmienda de este ADR antes de escribir código** (ADR-0188), no en el código. Hasta entonces, la deuda queda como candidato a gap sin numerar (el propietario decide gap por gap, SD-07).

## 5. Consecuencias

### Positivas

- Sin Redis en el incremento 1: menos piezas que operar.
- El puerto del breaker deja el cambio de almacén como una sustitución local.
- La divergencia queda escrita, con su razón y su salida, en vez de asumida en silencio.

### Desventajas / Compensaciones

- **Diverge de un ADR `Aceptado`:** la divergencia queda respaldada por este ADR desde su aceptación (S-27: la fusión en `main` del PR que lo declara `Aceptado`); hasta esa fusión, el blueprint y el plan la declaran sin respaldo vigente.
- **Al escalar sin cambiar el almacén, cada réplica abriría su propio circuito** y pausaría sus particiones: se pierde eficiencia (llamadas fallidas redundantes), no consistencia. Con una réplica, ninguno de estos efectos ocurre.
- **Deuda declarada:** reemplazar el almacén o revisar el ADR al cumplirse la condición de salida.
- **Propuesta a `unimar_arch`, no obligatoria hoy:** aceptar ADR-0216 y enmendar ADR-0011 para el stack .NET eliminaría esta divergencia desde el núcleo. Mientras ADR-0216 sea `Borrador`, ningún documento de XMS lo cita como respaldo.

### Acciones de Seguimiento

| Acción | Responsable | Fecha Límite |
| :--- | :--- | :--- |
| Decidir si la deuda de esta divergencia se registra como gap en `GAPS.md` (dimensión, criticidad y complejidad) | Propietario | Por definir |
| Proponer en `unimar_arch` la aceptación de ADR-0216 y la enmienda de ADR-0011 para .NET | Arquitectura XMS | Por definir |
| Verificar la condición de salida antes de aprobar más de una réplica activa por adaptador o un segundo adaptador del mismo proveedor; en ese caso, enmendar este ADR con el diseño del ámbito de proveedor antes de escribir código | Arquitectura XMS | En cada cambio de réplicas o de adaptadores |

### Criterios para pasar a `Aceptado`

- El propietario del repositorio fusiona en `main` el PR que mueve el estado a `Aceptado` (S-27). _(enmienda v0.2.0: el diff de este PR lo declara; surte efecto con la fusión en `main`, ADR-0176.)_

### Verificación (SD-04, SD-05)

- La divergencia es comprobable: el breaker de la shell `Resilience` (antes `PollyCircuitBreaker`) guarda un circuito por código de adaptador en memoria del proceso, y el candado de líder por adaptador lo impone `LeaderElection`/`SqlServerLeaderLock` de la shell `Leadership` (D-046), con pruebas en `LeaderElectionTest` (Application), `LeaderGatedConsumersTest` (Infrastructure) y `CandadoDeLiderSqlServerTest` (SQL Server real).
- El puerto (`IKeyedCircuitBreaker` de la shell, antes `ICircuitBreaker`) no expone a Polly en su firma: las pruebas de arquitectura (`DependenciasDomainTest`, `CapasTest`) prohíben `Polly` en Domain y Application.

## 6. Cumplimiento y Trazabilidad

| Ítem | Link / Notas |
| :--- | :--- |
| PRD padre | [PRD-XMS-001](../../../docs/01-concepcion/prd-xms-001.es.md) (RF-XMS-012, RNF-XMS-05) |
| Historia Funcional | [FS-XMS-001](../../../docs/02-diseno/historia-funcional-xms-001.es.md) |
| Historia Técnica | Pendiente |
| Bounded context afectado | Adaptador `LGW-ORT-06` y su conexión con LOGAWARE (`IProviderGateway`, `IProviderSession`) |
| ADR que se sobreescribe | [ADR-0011](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0011-patrones-resiliencia-tolerancia-fallos.es.md), punto 1 (`Aceptado`) |
| ADRs relacionados | [ADR-0171](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0171-familia-shells-net-base-comun-del-backend-dotnet.es.md) (`Aceptado`, familia de paquetes) y [ADR-0188](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0188-la-retirada-de-un-adr-consta-con-su-razon.es.md) (`Aceptado`, enmienda en sitio); [ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) D10 (reintento en sitio, `Aceptado`); [ADR-0036](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0036-estrategia-entrega-bus-mensajes-fifo-dlq.es.md) (`Aceptado`); ADR-0216 (`Borrador`, no vincula) |
| Decisión local | [DECISIONS.md D-010](../../../DECISIONS.md#decisiones-locales), [D-036](../../../DECISIONS.md#decisiones-locales) y [D-039](../../../DECISIONS.md#decisiones-locales) |

## 7. Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Versión inicial en `Borrador`: el estado del circuit breaker vive en memoria con una réplica, como divergencia declarada del punto 1 de ADR-0011, con su justificación y su condición de salida |
| 0.1.1 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Nota de D-036: una sola réplica activa por adaptador, impuesta por un candado de líder; el estado y la condición de salida no cambian |
| 0.2.0 | 2026-11-19 | aarroyo, con el agente `unimar-architect` | Enmienda en sitio (ADR-0188), el detalle cambia y la decisión no: recoge D-036 (candado de líder por adaptador) y precisa la condición de salida ante un segundo adaptador del mismo proveedor (ámbito de proveedor, a diseñar en una enmienda antes de código); deja de apoyarse en ADR-0216 (`Borrador`); nombres de puertos reales. Pasa a `Aceptado` en el diff de este PR (S-27) |
| 0.3.0 | 2026-11-20 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Nota de D-045: el breaker pasa a la shell `Resilience` 0.1.0 (ADR-0216 `Aceptado`); el estado sigue en memoria por ADR-0216 D3 y la contradicción con ADR-0011 punto 1 la lleva G-443; la decisión y la condición de salida no cambian |

---

<p align="center">
  <img src="https://img.shields.io/badge/Licencia-MIT-0f3e67?style=flat-square" alt="Licencia MIT">
  <img src="https://img.shields.io/badge/Mantenedor-Architecture_Board-042139?style=flat-square" alt="Mantenedor">
</p>

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

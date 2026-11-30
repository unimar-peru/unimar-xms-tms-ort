# XMS — Visión de Producto y Arquitectura

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.2.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Documento de Visión de Producto y Arquitectura — artefacto complementario de Fase 1
> **Fase:** 1 — Concepción y Descubrimiento
> **Alcance:** local
> **Estado:** Borrador
> **Plantilla canónica:** sin plantilla canónica en el estándar; las secciones siguen la estructura que fijó el propietario (siete secciones) y, como modelo de encabezado, la visión de SIL
> **Fuente:** encargo del propietario (2026-11-17), [PRD-XMS-001](./prd-xms-001.es.md) y las decisiones D-014 y D-087 de `unimar-scm`
> **Documento hermano:** [PRD-XMS-001](./prd-xms-001.es.md)

Este documento fija la **visión** de XMS, el Integration Broker corporativo de UNIMAR. **Hoy el repositorio no tiene código y solo está definido el adaptador de LOGAWARE por ORT-06** (PRD-XMS-001). Todo lo demás es **visión objetivo** y se marca así: «Propuesta» o «Visión objetivo» significa que ni el propietario ni un ADR `Aceptado` lo han decidido, y no se presenta como entregado (SD-05). No declara fechas (S-24): el tiempo lo posee el tablero SDLC.

## 1. Resumen ejecutivo y propuesta de valor

**Qué es.** XMS es el punto único por el que la Suite SCM habla con el mundo exterior. Los módulos de la suite publican hechos de negocio en el bus Kafka; XMS los recoge, los traduce al idioma de cada tercero y devuelve la respuesta. Ningún módulo llama directo a un cliente, un proveedor o un TMS externo (D-087).

**Qué problema resuelve.** Sin broker, cada módulo aprende el protocolo, las credenciales, las reglas y las fallas de cada tercero. El caso real que ya tenemos lo muestra: LOGAWARE crea maestros por su cuenta si un nombre no coincide, sobrescribe la orden si se reenvía la misma clave y cierra la sesión cada 20 minutos (PRD-XMS-001, §2). Eso, repetido en cada módulo, es duplicación y riesgo.

**Valor frente a integraciones punto a punto.**

| Aspecto | Punto a punto (cada módulo con cada tercero) | Con XMS (propuesta de valor) |
| :--- | :--- | :--- |
| Cambio de un tercero | Toca todos los módulos que lo usan | Se cambia un adaptador |
| Credenciales y sesiones | Dispersas en cada módulo | Custodiadas en un solo lugar |
| Reglas de homologación | Repetidas y divergentes | Una sola, en el adaptador |
| Diagnóstico de un fallo | Hay que revisar N sistemas | Una pista de extremo a extremo por identificador |
| Fallas del tercero | Se propagan al módulo de negocio | Se contienen en el adaptador (reintento, corte, cola de errores) |
| Alta de un tercero nuevo | Un proyecto por módulo | Un adaptador nuevo, sin tocar los módulos |

**Estado.** El valor está **demostrado solo en el papel** para un caso (ORT-06). Las demás filas son la promesa que el broker debe cumplir cuando existan más adaptadores.

## 2. Alcance y posicionamiento

### 2.1 Dentro y fuera

| Dentro del alcance (visión) | Fuera del alcance |
| :--- | :--- |
| Adaptadores hacia sistemas externos de terceros, como anticorrupción (ACL) | Reglas de negocio de los módulos de la suite |
| Traducción entre contratos externos y modelos canónicos | Datos maestros y fuente de verdad de la orden (son de SIL) |
| Validación y homologación previas al envío | Autenticación y autorización de usuarios: es de UMS, plataforma compartida que **no pasa por XMS** |
| Enrutamiento, reintentos, corte automático y cola de errores | Pantallas de negocio de los módulos |
| Correlación de identificadores y trazabilidad de la integración | Integraciones con SAP, SUNAT, VUCE, GPS y navieras: sistemas externos futuros, cada uno con su propio PRD |
| Monitor de Integraciones (visión objetivo) | Las del propio ecosistema de la suite entre satélites que ya usan Kafka directo (ADR-0097) |

### 2.2 Responsabilidades

| Pieza | Responde por |
| :--- | :--- |
| **Módulos de la suite (core SCM y satélites)** | Reglas de negocio, estado de la orden, publicación de eventos con su identificador de transacción |
| **XMS (broker)** | Todo lo que ocurre entre el evento y el tercero: validar, homologar, traducir, autenticar, llamar, reintentar, devolver el resultado y dejar rastro |
| **Tercero (p. ej. LOGAWARE)** | Su propia lógica y su disponibilidad; XMS no corrige su comportamiento, lo contiene |

**Entrada de terceros.** Lo decidido en D-087: los webhooks de terceros entran por una **entrada de terceros** del borde de red, separada del gateway web y solo hacia XMS, y el ACL de XMS verifica la firma. El gateway web nunca recibe tráfico de terceros.

**Estado de lo decidido.** El bus Kafka de la suite y la integración por eventos sobre XMS son decisiones `Aceptado` ([ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md), [ADR-0097](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0097-integracion-entre-sistemas-suite-eventos-xms.es.md)). [ADR-0133](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0133-bus-de-eventos-de-la-suite-y-encargo-de-xms.es.md) está en `Borrador` y **no vincula**: lo que solo diga él es propuesta.

## 3. Principios arquitectónicos

| Principio | Qué significa en XMS | Respaldo |
| :--- | :--- | :--- |
| **Desacoplamiento** | El emisor no conoce al destino ni su protocolo; solo publica en el bus | D-087, ADR-0097 y ADR-0249 (`Aceptado`) |
| **Anticorrupción (ACL)** | El contrato del tercero no entra al modelo de la suite: el adaptador lo traduce en ambos sentidos | D-087 |
| **Idempotencia** | Un mensaje repetido, o reintentado, produce un solo efecto en el tercero | PRD-XMS-001 (RF-XMS-008) |
| **Asincronía por defecto** | La suite no espera al tercero: publica y recibe el resultado como otro evento; la sincronía queda dentro del adaptador | D-087 |
| **Gobierno centralizado** | Credenciales, homologaciones, reglas y alertas viven en un solo lugar y con un dueño | Propuesta |
| **Trazabilidad adoptada** | El identificador de transacción se adopta, nunca se regenera | ADR-0096 (`Aceptado`) |

**Sincronía frente a asincronía.** La regla es asíncrona hacia la suite. Una consulta que el negocio necesite en el momento (por ejemplo, validar que un cliente exista en el tercero) sigue siendo sincrónica **solo dentro del adaptador**. Si algún día un módulo necesita una respuesta síncrona de un tercero, es una excepción que requiere decisión propia, no una puerta abierta.

## 4. Capacidades funcionales

Cada capacidad lleva su estado: **Definida** (PRD-XMS-001), **Propuesta** o **Visión objetivo**.

### 4.1 Conectividad multiprotocolo y ciclo de vida de adaptadores

| Capacidad | Estado |
| :--- | :--- |
| Adaptador **outbound** REST hacia LOGAWARE por ORT-06, código `LGW-ORT-06` (solo `EXPO`, solo la ida) | **Definida** (PRD-XMS-001) |
| Adaptadores **outbound** SOAP, archivos planos y EDI | Visión objetivo |
| Adaptadores **inbound** (webhooks de terceros con firma verificada, archivos, Kafka externo) | Visión objetivo |
| Ciclo de vida de un adaptador: alta, configuración por entorno, versión del contrato, pruebas de contrato, retiro | Propuesta |
| Alta de un tercero nuevo sin tocar los módulos de la suite | Propuesta |
| **Ejecución programada por cron y por lotes** para los canales que no son por evento (extracciones, envíos y conciliaciones periódicas, archivos) | Visión objetivo |
| **Módulo de configuración por adaptador** (ver 4.5) | Propuesta |

**Codificación de adaptadores.** El código sigue el código de API del proveedor y se estructura en `<SIS>` (sistema, p. ej. `LGW` = LOGAWARE), `<SIS>-<FAM>` (familia, p. ej. `LGW-ORT`) y `<SIS>-<FAM>-<NN>` (adaptador, p. ej. `LGW-ORT-06`, el primero). No lleva dirección ni modo: son atributos. `LGW-LO-01` (autenticación) y `LGW-CLI-01` (comprobación del cliente) son llamadas del proveedor que usa el adaptador, no adaptadores aparte. La gramática la fijó el propietario; su extensión al vocabulario de trazabilidad de [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) y los atributos `unimar.adapter.*` son _propuesta_ a `unimar_arch`, no estándar. Ver el [catálogo de adaptadores](../02-diseno/catalogo-adaptadores-xms.es.md).

El ciclo de vida es el mismo para cada adaptador: **definir** (PRD propio) → **construir** y probar contra el sandbox del tercero → **activar** por entorno → **operar** con su panel → **retirar** con aviso. Ningún adaptador se activa sin PRD aprobado.

### 4.2 Enrutamiento, transformación y validación

- **Validar** antes de llamar: datos obligatorios, coherencia de fechas y magnitudes, existencia del cliente en el tercero (Definida, RF-XMS-003).
- **Homologar** ubicaciones y catálogos; sin equivalencia no se envía y el rechazo dice cuál falta (Definida, RF-XMS-004).
- **Traducir** al esquema del tercero y, de vuelta, al modelo canónico (Definida para ORT-06).
- **Descartar** lo obsoleto por versión (Definida, RF-XMS-002).
- **Enrutar por tipo de evento hacia el adaptador correspondiente**: con un solo adaptador es trivial; con varios es Propuesta.

### 4.3 Motor de correlación y trazabilidad de negocio

Distintos identificadores acompañan una misma operación y XMS los enlaza (RF-XMS-014):

| Identificador | Origen | Papel |
| :--- | :--- | :--- |
| `transactionId` | SIL, adoptado por XMS (ADR-0096) | Acompaña la acción de punta a punta; **no es** la clave de la orden |
| `erpCodigo` | SIL | Clave estable de la orden; es la clave de idempotencia ante LOGAWARE |
| Número de ORT | LOGAWARE | Acuse del tercero |

**Corte del identificador.** El `transactionId` viaja SIL → Kafka → XMS y **se corta en LOGAWARE**, que no lo conoce; el enlace del otro lado se hace por `erpCodigo` y número de ORT. Esto es una limitación del tercero, no un defecto de diseño.

La tabla de correlación es el motor mínimo (Definida). Un motor de correlación general entre varios terceros es Visión objetivo.

### 4.4 Monitor de Integraciones (Visión objetivo)

**Nada de esto existe hoy.** La base es el panel de investigación que propone [ADR-0095](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0095-trazabilidad-transaccional-extremo-a-extremo.es.md), `Borrador`: su alcance y su estado son propuesta hasta que se acepte.

| Faceta | Qué permitiría (propuesta) |
| :--- | :--- |
| **Vistas** | Estado por adaptador, mensajes en curso, cola de errores, alertas abiertas |
| **Filtros técnicos** | Identificador de transacción, adaptador, etapa, causa probable, ventana de tiempo |
| **Filtros de negocio** | Expediente, orden de servicio, ORT, `erpCodigo`, cliente |
| **Auditoría** | Línea de tiempo de una orden: quién emitió, qué se envió, qué respondió el tercero |
| **Reprocesamiento** | Reenviar un mensaje de la cola de errores tras corregir la causa; seguro solo por la idempotencia |

**Límites.** El Monitor es una pantalla de consulta y de acción acotada. El reprocesamiento y los permisos de quién puede reprocesar son decisiones por tomar. La búsqueda por negocio exige que el evento lleve esos datos; hoy no está definido qué campos de negocio se conservan en el rastro.

### 4.5 Modos de ejecución y configuración por adaptador

Un mismo broker atiende canales con ritmos distintos. Cada adaptador declara **cómo se ejecuta**:

| Modo | Cuándo se usa | Ejemplo | Estado |
| :--- | :--- | :--- | :--- |
| **Por evento** | La orden sale en cuanto SIL publica el hecho | Adaptador de LOGAWARE por ORT-06 | **Definida** (PRD-XMS-001) |
| **Programado (cron)** | El tercero se consulta o se alimenta en ventanas fijas | Conciliación periódica con un tercero | Visión objetivo |
| **Por lotes (batch)** | Se mueve un volumen junto, normalmente en archivo | Archivos planos o EDI de clientes y socios | Visión objetivo |
| **Bajo demanda** | Una persona autorizada lanza o repite una ejecución | Reproceso desde el Monitor | Propuesta |

Cada adaptador tiene su propia **configuración**, administrada en un **módulo de configuración** y no dentro del código del adaptador:

| Qué se configura | Por qué importa |
| :--- | :--- |
| Destino y entorno del tercero (desarrollo, pruebas, producción) | Activar un adaptador por entorno sin reconstruirlo |
| Referencia a la credencial, nunca la credencial misma | La credencial vive en un gestor de secretos; la configuración solo la nombra |
| Programación (calendario cron, ventanas, tamaño y orden del lote) | Cambiar el ritmo sin tocar código |
| Reintentos, espera, corte automático y umbral de la cola de errores | Los umbrales son propuesta y se ajustan con datos reales |
| Estado: activo, en pausa o retirado, y versión del contrato | Pausar un tercero que falla sin detener a los demás |

**Reglas de gobierno (propuesta).** Todo cambio de configuración queda **auditado** (quién, cuándo, qué valor anterior), se **aprueba** según el entorno y puede **revertirse**. Ningún secreto se muestra ni se registra. El módulo no cambia lo que el adaptador hace con un mensaje; solo ajusta cómo, cuándo y contra qué entorno lo hace. **Mecanismo candidato, Fase 2:** el almacén de configuración, el planificador y el gestor de secretos se eligen en diseño; hoy no hay ninguno decidido.

**Hoy.** El adaptador de LOGAWARE por ORT-06 (Horizonte 1) es **por evento**; sus parámetros (destino, margen de renovación de la sesión, reintentos) se declaran como configuración por entorno en la Fase 2. El módulo gestionado, con su programador, es visión objetivo.

## 5. Atributos de calidad

| Atributo | Lo definido hoy | Visión objetivo |
| :--- | :--- | :--- |
| **Resiliencia** | Reintentos con espera creciente, corte automático (circuit breaker) y cola de errores con alerta, para ORT-06 (RF-XMS-011 a RF-XMS-013); umbrales: propuesta de Fase 2 | Misma política configurable por adaptador |
| **Escalabilidad** | Sin cifras de volumen en la fuente: no medido | Escalado horizontal de los consumidores; requiere medir primero |
| **Seguridad** | Autenticación con LO-01; sesión de 20 minutos sin renovación; **re-autenticación transparente** al vencer (RF-XMS-007, F-001) | Custodia centralizada de credenciales y tokens de cada tercero; verificación de firma en la entrada de terceros |
| **Observabilidad** | Rastro de extremo a extremo con el estándar ADR-0096 (RF-XMS-015) | Estándares de observabilidad de UNIMAR y panel de ADR-0095 |

**Aclaración sobre la sesión.** LOGAWARE **no ofrece renovación de token**. Lo que XMS hace es volver a autenticarse con LO-01 al vencer la sesión, de forma transparente para quien envía. Con una sola autenticación a la vez (propuesta) se evitan sesiones simultáneas.

**Mecanismos candidatos (Fase 2, no decididos).** La cola de reintentos, el corte automático y el almacén de credenciales se eligen en diseño y contra el stack autorizado; este documento no fija productos concretos.

## 6. Vista conceptual de arquitectura

```mermaid
flowchart LR
    subgraph SUITE["Suite SCM"]
        SIL["SIL"]
        OTROS["Otros modulos de la suite"]
    end
    BUS["Bus Kafka de la suite"]
    subgraph XMS["XMS - Integration Broker"]
        ACLOUT["Adaptadores de salida"]
        ACLIN["Adaptadores de entrada - vision objetivo"]
        COR["Motor de correlacion"]
        MON["Monitor de Integraciones - vision objetivo"]
        DLQ["Cola de errores"]
        CFG["Configuracion por adaptador - propuesta"]
        SCH["Programador cron y lotes - vision objetivo"]
    end
    ENTRADA["Entrada de terceros del borde de red"]
    subgraph EXT["Sistemas externos"]
        LOGA["LOGAWARE TMS - ORT-06"]
        FUT["Terceros futuros - cada uno con su PRD"]
    end
    UMS["UMS - plataforma compartida"]

    SIL -->|"publica evento"| BUS
    OTROS -->|"publica evento"| BUS
    BUS --> ACLOUT
    ACLOUT -->|"llamada"| LOGA
    ACLOUT -.->|"visión objetivo"| FUT
    LOGA -->|"acuse o rechazo"| ACLOUT
    ACLOUT -->|"resultado"| BUS
    FUT -.->|"webhook firmado"| ENTRADA
    ENTRADA -.-> ACLIN
    ACLIN -.-> BUS
    ACLOUT --> COR
    ACLIN -.-> COR
    ACLOUT -->|"agotados los reintentos"| DLQ
    CFG -.-> ACLOUT
    CFG -.-> ACLIN
    SCH -.-> ACLOUT
    SCH -.-> ACLIN
    COR -.-> MON
    DLQ -.-> MON
    UMS -. "no pasa por XMS" .- SUITE
```

**Lectura.** Las líneas continuas son la ruta definida (SIL → bus → adaptador → LOGAWARE y vuelta). Las punteadas son visión objetivo. UMS se dibuja aparte a propósito: autentica a la suite pero **no pasa por XMS**. El programador y la configuración por adaptador gobiernan cuándo y cómo se ejecuta cada adaptador (ver 4.5).

![Visión conceptual de XMS como Integration Broker](./anexos/vision-conceptual-xms.svg)

### 6.1 Hoja de ruta por horizontes

| Horizonte | Contenido | Estado |
| :--- | :--- | :--- |
| **Horizonte 1** | Adaptador `LGW-ORT-06` (LOGAWARE por ORT-06), solo `EXPO` y solo la ida (PRD-XMS-001); jerarquía de grupos `LGW` → `LGW-ORT` → `LGW-ORT-06`, _propuesta_ de codificación | **Aprobado como alcance** (el PRD sigue en Borrador hasta su puerta de aprobación) |
| Horizonte 2 | Retorno desde LOGAWARE y demás tipos de servicio | Sin fecha, por validar |
| Horizonte 3 | Monitor de Integraciones con búsqueda por negocio y reprocesamiento | Sin fecha, por validar |
| Horizonte 4 | Adaptadores inbound y multiprotocolo (SOAP, archivos, EDI); ejecución programada (cron y lotes) y módulo de configuración por adaptador; terceros futuros | Sin fecha, por validar; cada uno con su PRD |
| Horizonte 5 | Escalado horizontal y alta disponibilidad | Sin fecha, por validar; exige medir antes |

## 7. Caso de uso ilustrativo: SIL → Kafka → Adaptador XMS → LOGAWARE ORT-06

**Ilustración, no un caso real.** SIL registra la orden de una exportación y la publica en Kafka con su `transactionId` y su `erpCodigo`. El adaptador de XMS la lee, comprueba que el cliente exista en LOGAWARE y que cada ubicación tenga equivalencia, la traduce y llama a ORT-06. Si la sesión venció, se autentica de nuevo con LO-01 y repite con la misma clave. LOGAWARE contesta con el número de ORT; XMS lo publica hacia SIL junto al mismo `transactionId`. Si LOGAWARE no responde, la orden espera en la cola de errores con alerta: ni se pierde ni se envía dos veces.

![Recorrido de la orden de exportación de SIL a LOGAWARE por ORT-06 a través del adaptador de XMS](./anexos/integracion-sil-logaware-ort06.svg)

**Qué demuestra** de la visión: desacoplamiento (SIL nunca llama a LOGAWARE), ACL (el formato de ORT-06 no sale del adaptador), idempotencia, resiliencia y trazabilidad. **Qué no demuestra:** multiprotocolo, inbound ni Monitor. El detalle está en [PRD-XMS-001](./prd-xms-001.es.md).

## 8. Decisiones abiertas

1. ¿Se aprueba la hoja de ruta por horizontes como orden de prioridad, o el propietario fija otra?
2. Alcance y permisos del reprocesamiento desde el Monitor.
3. Qué campos de negocio (expediente, O/S, ORT) se conservan en el rastro para la búsqueda.
4. Si el panel de ADR-0095 se acepta tal cual o se enmienda antes de apoyar el Monitor.
5. Volúmenes esperados: sin ellos no hay objetivo de escalabilidad.
6. Qué adaptadores serán por cron o por lotes y con qué calendario (por validar con negocio y con cada tercero).
7. Quién administra la configuración de un adaptador y con qué aprobación por entorno.

## 9. Glosario

| Término | Significado |
| :--- | :--- |
| **ACL** | Capa anticorrupción: traduce el contrato del tercero al modelo de la suite |
| **Broker** | Intermediario que recibe, traduce y entrega mensajes entre sistemas |
| **Circuit breaker** | Corte automático que pausa llamadas a un tercero que falla de forma sostenida |
| **Cola de errores (DLQ)** | Destino de los mensajes cuyos reintentos se agotaron, con alerta |
| **`erpCodigo`** | Clave estable de la orden; no es el identificador de transacción |
| **`transactionId`** | Identificador que acompaña una acción de punta a punta (ADR-0096) |
| **Ejecución programada (cron)** | Tarea que corre sola en un calendario fijo, por ejemplo cada noche |
| **Lote (batch)** | Conjunto de registros que se procesa junto, normalmente desde un archivo |
| **Módulo de configuración** | Lugar donde se ajusta cada adaptador (destino, calendario, reintentos, estado) sin tocar su código |
| **Idempotencia** | Repetir un mensaje no cambia el resultado |
| **ORT-06** | API de LOGAWARE para crear, cambiar o anular la orden de transporte |
| **Código de adaptador** | Identificador `<SIS>-<FAM>-<NN>` que sigue el código de API del proveedor; el primero es `LGW-ORT-06` (sistema `LGW`, familia `LGW-ORT`). Sin dirección ni modo (atributos). Codificación y atributos `unimar.adapter.*`: _propuesta_ a `unimar_arch` |

## 10. Historial de cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con los agentes `unimar-architect` y `unimar-analyst` | Borrador inicial de la visión de producto y arquitectura de XMS |
| 0.2.0 | 2026-11-17 | aarroyo, con los agentes `unimar-architect` y `unimar-analyst` | Añade los modos de ejecución (evento, cron, lotes, bajo demanda), el módulo de configuración por adaptador (4.5), la imagen de visión conceptual y dos decisiones abiertas |
| 0.2.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | §4.1, §6.1 y glosario: nombra el código del primer adaptador `LGW-ORT-06` y la jerarquía de grupos como propuesta de codificación (`unimar.adapter.*` es propuesta a `unimar_arch`); sin cambios de alcance |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

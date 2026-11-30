# Topics de XMS en el bus de eventos de la suite

Manifiestos declarativos de los topics que XMS **emite** o posee ([ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) D4: se declaran como código en el repositorio del sistema emisor, se revisan en PR y los aplica la Plataforma). Cada uno es un `KafkaTopic` de Strimzi. El bróker tiene `auto.create.topics.enable=false`: un topic que no esté declarado no existe, y el host no los crea.

Sin `replicas`: el factor de replicación lo pone el bróker de cada entorno (ADR-0249 D3). Las particiones sí se fijan, porque cambiarlas después mueve las claves.

## Topics declarados

| Topic | Tipo | Clave | Particiones | Política | Contrato |
| :--- | :--- | :--- | ---: | :--- | :--- |
| `xms.entrega-orden-transporte.evento` | Evento | id de la orden | 6 (propuesta) | `delete`, 7 días | `OrderDeliveryAccepted` (`xms.entrega-orden-transporte.aceptada`) y `OrderDeliveryRejected` (`.rechazada`), con `unimar.adapter.code` en el cuerpo y en las cabeceras |

## Colas de mensajes fallidos de los consumidores de este repositorio

| Topic | Grupo | Qué recibe | Retención |
| :--- | :--- | :--- | :--- |
| `dlq.xms-lgw-ort-06` | `xms-lgw-ort-06` | Lo que el adaptador `LGW-ORT-06` no pudo procesar de `sil.solicitud.evento` tras tres reintentos en sitio, o lo permanente ([D-008](../../../DECISIONS.md#decisiones-locales)) | `delete`, 30 días |

El grupo y la DLQ salen del código del adaptador ([D-006](../../../DECISIONS.md#decisiones-locales)): `xms-<código en minúsculas>` y `dlq.xms-<código en minúsculas>`. Un adaptador nuevo trae su DLQ aquí, y una prueba de arquitectura comprueba que el nombre derivado cumple la convención.

El adaptador de eco `ECO-TST-00` es de pruebas: su DLQ (`dlq.xms-eco-tst-00`) solo existe en [`scripts/dev-infra/topics.txt`](../../../scripts/dev-infra/topics.txt) y en los contenedores de las pruebas, nunca en un clúster de la suite.

## Lo que XMS consume y no declara

`sil.solicitud.evento` (con `ce_type` `sil.solicitud.orden-transporte-emitida` y `.anulada`) es una **propuesta a SIL**, que lo fija como emisor; el manifiesto vive en el repositorio de SIL. XMS filtra por `ce_type` exacto e ignora y confirma el resto (ADR-0249 D6).

## Lo que falta

- **Fila del agregado `entrega-orden-transporte` en el catálogo de eventos** (ADR-0249 D15): sin ella la plataforma no aplica el topic de salida ni su ACL.
- **ACL de escritura** solo para el principal de XMS en su topic de salida (ADR-0249 D2) y de lectura para SIL.
- **Valores de particiones** del topic de salida: propuesta de 6, por medir.

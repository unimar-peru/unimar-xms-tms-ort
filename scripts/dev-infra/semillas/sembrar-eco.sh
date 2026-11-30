#!/usr/bin/env bash
# Semillas del broker (Incremento 1): publica en `sil.solicitud.evento` TODOS los casos que un adaptador debe resolver, con el adaptador de
# eco ECO-TST-00. Las mismas formas que las semillas de las pruebas (Seeds.cs). Requiere `dev-infra.sh up` y el host con el eco encendido.
#
# Uso: bash scripts/dev-infra/semillas/sembrar-eco.sh [prefijo]     (el prefijo hace únicos los ids; por omisión, la hora)
#
# Casos y desenlace esperado:
#   <p>-NUEVA        v1                      -> acuse aceptada, correlación Accepted
#   <p>-DUPLICADA    v1 dos veces (mismo id) -> UN solo acuse (inbox)
#   <p>-VERSION      v2 y luego v1 y v2      -> UN acuse (guardia de versión: igual o menor se descarta)
#   <p>-REENVIO      v1 y luego v2           -> dos acuses (versión posterior)
#   <p>-ANULADA      emitida v1, anulada v2  -> dos acuses
#   <p>-RECHAZO      modo reject             -> acuse rechazada (provider.rejected), sin reintento
#   <p>-MODO         modo desconocido        -> acuse rechazada (echo.mode.invalid)
#   <p>-AJENO        ce_type ajeno           -> ignorado y confirmado, sin DLQ
#   <p>-VENENO       cuerpo que no es JSON   -> DLQ dlq.xms-eco-tst-00, sin bloquear la partición
#   <p>-FALLO        modo fail               -> reintento en sitio (3) y luego DLQ
#   <p>-CAIDO        modo unavailable        -> circuit breaker abierto y luego DLQ por infraestructura
#   <p>-FIN          v1                      -> testigo: su acuse cierra la tanda
set -euo pipefail

PREFIJO="${1:-$(date +%H%M%S)}"
# shellcheck source=../lib-instancia.sh
source "$(dirname "${BASH_SOURCE[0]}")/../lib-instancia.sh"
xms_instancia_resolver   # contenedores de la instancia (XMS_DEV_INFRA_ID, D-054); sin id, los de siempre
KAFKA_CONTAINER="${XMS_KAFKA_CONTAINER:-$XMS_CONTENEDOR_KAFKA}"
BOOTSTRAP="${XMS_KAFKA_INTERNAL:-kafka:19092}"
TOPIC="sil.solicitud.evento"
EMITIDA="sil.solicitud.orden-transporte-emitida"
ANULADA="sil.solicitud.orden-transporte-anulada"
TAB=$'\t'

uuid() { uuidgen | tr 'A-Z' 'a-z'; }

# evento <ce_type> <clave> <version> <modo> [ce_id] [cuerpo]  -> una línea para kafka-console-producer (cabeceras, clave y valor)
evento() {
  local tipo="$1" clave="$2" version="$3" modo="$4" id="${5:-$(uuid)}" cuerpo="${6:-}"
  [ -n "$cuerpo" ] || cuerpo="{\"orderId\":\"$clave\",\"version\":$version,\"erpCodigo\":\"ERP-${clave: -8}\",\"data\":{\"echo\":{\"mode\":\"$modo\"}}}"
  local cabeceras="ce_specversion~1.0,ce_id~$id,ce_source~sil,ce_type~$tipo,content-type~application/json,baggage~unimar.transaction.id=TX-2026-SEMBRADA"
  printf '%s%s%s%s%s\n' "$cabeceras" "$TAB" "$clave" "$TAB" "$cuerpo"
}

{
  evento "$EMITIDA" "$PREFIJO-NUEVA" 1 accept
  ID_DUP="$(uuid)"
  evento "$EMITIDA" "$PREFIJO-DUPLICADA" 1 accept "$ID_DUP"
  evento "$EMITIDA" "$PREFIJO-DUPLICADA" 1 accept "$ID_DUP"
  evento "$EMITIDA" "$PREFIJO-VERSION" 2 accept
  evento "$EMITIDA" "$PREFIJO-VERSION" 1 accept
  evento "$EMITIDA" "$PREFIJO-VERSION" 2 accept
  evento "$EMITIDA" "$PREFIJO-REENVIO" 1 accept
  evento "$EMITIDA" "$PREFIJO-REENVIO" 2 accept
  evento "$EMITIDA" "$PREFIJO-ANULADA" 1 accept
  evento "$ANULADA" "$PREFIJO-ANULADA" 2 accept
  evento "$EMITIDA" "$PREFIJO-RECHAZO" 1 reject
  evento "$EMITIDA" "$PREFIJO-MODO" 1 modo-que-no-existe
  evento "sil.solicitud.otra-cosa" "$PREFIJO-AJENO" 1 accept
  evento "$EMITIDA" "$PREFIJO-VENENO" 1 accept "" "{esto no es json"
  evento "$EMITIDA" "$PREFIJO-FALLO" 1 fail
  evento "$EMITIDA" "$PREFIJO-CAIDO" 1 unavailable
  evento "$EMITIDA" "$PREFIJO-FIN" 1 accept
} | docker exec -i "$KAFKA_CONTAINER" /opt/kafka/bin/kafka-console-producer.sh \
      --bootstrap-server "$BOOTSTRAP" --topic "$TOPIC" \
      --property parse.headers=true --property parse.key=true \
      --property headers.key.separator='~'

echo "Sembradas las órdenes del prefijo $PREFIJO en $TOPIC. El testigo es $PREFIJO-FIN."

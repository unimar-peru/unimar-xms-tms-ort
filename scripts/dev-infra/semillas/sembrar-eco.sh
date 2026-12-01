#!/usr/bin/env bash
# Semillas del broker (Incremento 1): publica en `sil.job.event` TODOS los casos que un adaptador debe resolver, con el adaptador de
# eco ECO-TST-00, como `ServiceOrderSent` de SIL (D-055) con `dispatch.targetSystem.code` = ECO_TEST. Las mismas formas que las semillas de
# las pruebas (Seeds en SilEvent.cs). Requiere `dev-infra.sh up` y el host con el eco encendido.
#
# Uso: bash scripts/dev-infra/semillas/sembrar-eco.sh [prefijo]     (el prefijo hace únicos los ids; por omisión, la hora)
# Con XMS_SEMILLAS_MAPA, anota «<prefijo-caso> <ce_id> <Número ERP>» por envío: el acuse va con clave = ce_id (D-057).
#
# Casos y desenlace esperado:
#   <p>-NUEVA        v1                      -> acuse accepted, correlación Accepted
#   <p>-DUPLICADA    v1 dos veces (mismo id) -> UN solo acuse (inbox)
#   <p>-VERSION      v2 y luego v1 y v2      -> UN acuse (guardia de versión: igual o menor se descarta)
#   <p>-REENVIO      v1 y luego v2           -> dos acuses (versión posterior)
#   <p>-RECHAZO      modo reject             -> acuse rejected (provider.rejected), sin reintento
#   <p>-MODO         modo desconocido        -> acuse rejected (echo.mode.invalid)
#   <p>-AJENO        ce_type ajeno           -> ignorado y confirmado, sin DLQ
#   <p>-OTROTMS      envío a otro sistema    -> ignorado y confirmado, sin acuse ni DLQ (D-055)
#   <p>-VENENO       cuerpo que no es JSON   -> DLQ dlq.xms-eco-tst-00, sin acuse (ilegible), sin bloquear la partición
#   <p>-FALLO        modo fail               -> reintento en sitio (3), acuse failed y DLQ
#   <p>-CAIDO        modo unavailable        -> circuit breaker abierto, acuse failed y DLQ por infraestructura
#   <p>-FIN          v1                      -> testigo: su acuse cierra la tanda
set -euo pipefail

PREFIJO="${1:-$(date +%H%M%S)}"
# shellcheck source=../lib-instancia.sh
source "$(dirname "${BASH_SOURCE[0]}")/../lib-instancia.sh"
xms_instancia_resolver   # contenedores de la instancia (XMS_DEV_INFRA_ID, D-054); sin id, los de siempre
KAFKA_CONTAINER="${XMS_KAFKA_CONTAINER:-$XMS_CONTENEDOR_KAFKA}"
BOOTSTRAP="${XMS_KAFKA_INTERNAL:-kafka:19092}"
TOPIC="sil.job.event"
ENVIADA="sil.job.service-order-sent"
MAPA="${XMS_SEMILLAS_MAPA:-/dev/null}"
TAB=$'\t'

uuid() { uuidgen | tr 'A-Z' 'a-z'; }

# foto <clave> <version> <modo> [sistema destino] -> un ServiceOrderSent mínimo (AsyncAPI 0.8.0 de SIL) con el modo del eco en sentOrder.echo
foto() {
  local clave="$1" version="$2" modo="$3" destino="${4:-ECO_TEST}"
  printf '{"schemaVersion":1,"occurredAt":"2026-11-24T10:42:10-05:00","job":{"id":"%s","code":"EXP-1"},"sentRequest":{"code":"SOL-1","version":%s},"sentOrder":{"id":"%s","code":"ERP-%s","echo":{"mode":"%s"}},"dispatch":{"sequence":1,"targetSystem":{"code":"%s","mdmReferenceId":"0193b500-7c2e-7a10-8b3c-4d5e6f708501"},"replacesDispatchId":null}}' \
    "$(uuid)" "$version" "$clave" "${clave: -8}" "$modo" "$destino"
}

# evento <ce_type> <clave> <version> <modo> [ce_id] [cuerpo]  -> una línea para kafka-console-producer (cabeceras, clave y valor)
evento() {
  local tipo="$1" clave="$2" version="$3" modo="$4" id="${5:-$(uuid)}" cuerpo="${6:-}"
  [ -n "$cuerpo" ] || cuerpo="$(foto "$clave" "$version" "$modo")"
  local cabeceras="ce_specversion~1.0,ce_id~$id,ce_source~sil,ce_type~$tipo,content-type~application/json,baggage~unimar.transaction.id=TX-2026-SEMBRADA"
  printf '%s %s ERP-%s\n' "$clave" "$id" "${clave: -8}" >>"$MAPA"
  printf '%s%s%s%s%s\n' "$cabeceras" "$TAB" "$clave" "$TAB" "$cuerpo"
}

{
  evento "$ENVIADA" "$PREFIJO-NUEVA" 1 accept
  ID_DUP="$(uuid)"
  evento "$ENVIADA" "$PREFIJO-DUPLICADA" 1 accept "$ID_DUP"
  evento "$ENVIADA" "$PREFIJO-DUPLICADA" 1 accept "$ID_DUP"
  evento "$ENVIADA" "$PREFIJO-VERSION" 2 accept
  evento "$ENVIADA" "$PREFIJO-VERSION" 1 accept
  evento "$ENVIADA" "$PREFIJO-VERSION" 2 accept
  evento "$ENVIADA" "$PREFIJO-REENVIO" 1 accept
  evento "$ENVIADA" "$PREFIJO-REENVIO" 2 accept
  evento "$ENVIADA" "$PREFIJO-RECHAZO" 1 reject
  evento "$ENVIADA" "$PREFIJO-MODO" 1 modo-que-no-existe
  evento "sil.job.otra-cosa" "$PREFIJO-AJENO" 1 accept
  evento "$ENVIADA" "$PREFIJO-OTROTMS" 1 accept "" "$(foto "$PREFIJO-OTROTMS" 1 accept OTRO_TMS)"
  evento "$ENVIADA" "$PREFIJO-VENENO" 1 accept "" "{esto no es json"
  evento "$ENVIADA" "$PREFIJO-FALLO" 1 fail
  evento "$ENVIADA" "$PREFIJO-CAIDO" 1 unavailable
  evento "$ENVIADA" "$PREFIJO-FIN" 1 accept
} | docker exec -i "$KAFKA_CONTAINER" /opt/kafka/bin/kafka-console-producer.sh \
      --bootstrap-server "$BOOTSTRAP" --topic "$TOPIC" \
      --property parse.headers=true --property parse.key=true \
      --property headers.key.separator='~'

echo "Sembradas las órdenes del prefijo $PREFIJO en $TOPIC. El testigo es $PREFIJO-FIN."

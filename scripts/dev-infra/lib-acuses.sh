#!/usr/bin/env bash
# Lectura de los acuses de ADR-0304 (D-057) en los E2E locales. El acuse va a `xms.tms-order.event` con clave = dispatchId (el ce_id del
# ServiceOrderSent), así que las semillas dejan en el mapa XMS_SEMILLAS_MAPA una línea «<prefijo-caso> <ce_id> <Número ERP>» por envío y
# aquí se cuentan los acuses de un caso por sus ce_id. Requiere ACUSES (salida de leer_topic sobre xms.tms-order.event) y PREFIJO.

TOPIC_ACUSES="xms.tms-order.event"

ids_de() { # ids_de <caso> -> los ce_id de los envíos del caso, uno por línea
  awk -v caso="$PREFIJO-$1" '$1 == caso { print $2 }' "$XMS_SEMILLAS_MAPA"
}

erp_de() { # erp_de <caso> -> el Número ERP del primer envío del caso
  awk -v caso="$PREFIJO-$1" '$1 == caso { print $3; exit }' "$XMS_SEMILLAS_MAPA"
}

acuses_de() { # acuses_de <caso> -> las líneas de ACUSES cuya clave es un ce_id del caso
  local claves
  claves="$(ids_de "$1" | sed 's/.*/|&|/')"
  [ -n "$claves" ] || return 0
  printf '%s\n' "$ACUSES" | grep -F -f <(printf '%s\n' "$claves") || true
}

n_acuses() { # n_acuses <caso> -> cuántos acuses tiene el caso
  acuses_de "$1" | grep -c . || true
}

acuses_con() { # acuses_con <caso> <patrón> -> cuántos acuses del caso contienen el patrón (ce_type, reasonCode…)
  acuses_de "$1" | grep -c -- "$2" || true
}

acuses_del_prefijo() { # todas las líneas de ACUSES de los envíos sembrados con el prefijo
  local claves
  claves="$(awk -v p="$PREFIJO-" 'index($1, p) == 1 { print "|" $2 "|" }' "$XMS_SEMILLAS_MAPA")"
  [ -n "$claves" ] || return 0
  printf '%s\n' "$ACUSES" | grep -F -f <(printf '%s\n' "$claves") || true
}

anular() { # anular <puerto> <caso> -> código HTTP de la anulación síncrona del primer envío del caso (D-058), cuerpo en ULTIMA_RESPUESTA
  local id erp
  id="$(ids_de "$2" | head -n1)"
  erp="$(erp_de "$2")"
  ULTIMA_RESPUESTA="$(mktemp -t xms-e2e-anulacion.XXXXXX)"
  curl -s -o "$ULTIMA_RESPUESTA" -w '%{http_code}' -X POST "http://127.0.0.1:$1/api/v1/tms/order-cancellations" \
    -H "Idempotency-Key: $id" -H 'Content-Type: application/json' \
    -d "{\"dispatchId\":\"$id\",\"serviceOrderCode\":\"$erp\",\"serviceRequestCode\":\"SOL-1\",\"action\":\"C\",\"requestedBy\":\"e2e\"}"
}

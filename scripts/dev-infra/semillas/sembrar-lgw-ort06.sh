#!/usr/bin/env bash
# Semillas de LGW-ORT-06 (Incremento 2): carga las equivalencias y los lugares (lgw-ort06-homologacion.sql) y publica en
# `sil.solicitud.evento` TODOS los casos del adaptador. Requiere `dev-infra.sh up`, el esquema migrado, el simulador de LOGAWARE y el host con
# LGW-ORT-06 encendido (ver ../e2e-lgw-ort06.sh). Las mismas formas que las semillas de las pruebas (LogawareSeeds en Presentation.IntegrationTest).
#
# Uso: bash scripts/dev-infra/semillas/sembrar-lgw-ort06.sh [prefijo]   (el prefijo hace únicos los ids; por omisión, la hora)
#
# Caso            Qué envía                                         Desenlace esperado
#   NUEVA         v1 válida                                         acuse aceptada con n.° de ORT; LOGAWARE recibe 1 orden
#   DUPLICADA     v1 dos veces con el mismo ce_id                   UN acuse (inbox); LOGAWARE no se vuelve a llamar
#   VERSION       v2, luego v1 y v2                                 UN acuse (guardia de versión)
#   REENVIO       v1 y luego v2 con la misma clave                  dos acuses con el MISMO n.° de ORT; 1 orden en LOGAWARE
#   ANULADA       emitida v1, anulada v2                            dos acuses; la orden queda anulada («C»)
#   RECHAZO       escenario REJECT                                  rechazada con los errores de LOGAWARE, sin reintento
#   PLANIFICADA   alta v1 y cambio v2 sobre orden planificada       v1 aceptada, v2 rechazada (lgw.ort06.already_planned)
#   SINNUMERO     escenario NONUM                                   aceptada sin n.° de ORT y alerta
#   UNAVEZ        escenario 500ONCE                                 falla técnica una vez y se recupera: aceptada
#   LIMITE        escenario 429 (Retry-After de 1 s)                 429 una vez: el limitador pausa y la orden se acepta tras la pausa
#   CAIDO         escenario 500                                     circuit breaker y DLQ por infraestructura
#   LENTA         escenario TIMEOUT (el tercero no responde)        el tope de la orden (OrderTimeout, D-035) corta la llamada y la orden
#                                                                   falla como indisponibilidad ANTES del HandlerTimeout; DLQ por infraestructura
#   BASURA        escenario GARBAGE (respuesta que no es JSON)      reintento en sitio (3) y DLQ
#   TARDIA        escenario LATE                                    aceptada pese a la demora
#   CANTIDAD0     cantidad de contenedores 0                        rechazada ort06.cargo.quantity.invalid, sin llamada
#   RUCMALO       RUC con dígito verificador inválido               rechazada ort06.customer.ruc.invalid, sin llamada
#   RUCNOEXISTE   RUC válido que LOGAWARE no conoce (CLI-01)        rechazada ort06.customer.not_found, sin ORT-06
#   SINEQUIV      centro de costo sin equivalencia                  rechazada ort06.homologation.missing con el código
#   LUGARBAJA     depósito dado de baja en la proyección de MDM     rechazada ort06.location.missing
#   VALORLARGO    categoría cuyo nombre no cabe en LOGAWARE         rechazada ort06.contract.length
#   SECA          carga seca sin transportista ni reefer            aceptada; sin aireAcondicionado, temperatura ni transportista (v0.2)
#   BOOKINGLARGO  booking de más de 20 caracteres                   aceptada; carga[].dctoRef se omite (no cabe en STRING 20) y el booking
#                                                                   viaja completo en dctoReferenciaB
#   IMPO          tipoOperacion IMPO (sin plantilla de tramos)      rechazada ort06.operation.unsupported, sin llamada (Factory, D-052)
#   TEMPMALA      carga refrigerada con temperatura «abc»           rechazada ort06.reefer.temperature.invalid, sin llamada
#   VENENO        cuerpo que no es JSON                             DLQ sin bloquear la partición
#   AJENO         ce_type ajeno                                     ignorado y confirmado
#   FIN           v1 válida                                         testigo: su acuse cierra la tanda
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../../.."

PREFIJO="${1:-$(date +%H%M%S)}"
# shellcheck source=../lib-instancia.sh
source scripts/dev-infra/lib-instancia.sh
xms_instancia_resolver   # contenedores de la instancia (XMS_DEV_INFRA_ID, D-054); sin id, los de siempre
KAFKA_CONTAINER="${XMS_KAFKA_CONTAINER:-$XMS_CONTENEDOR_KAFKA}"
BOOTSTRAP="${XMS_KAFKA_INTERNAL:-kafka:19092}"
TOPIC="sil.solicitud.evento"
EMITIDA="sil.solicitud.orden-transporte-emitida"
ANULADA="sil.solicitud.orden-transporte-anulada"
TAB=$'\t'
PASS="$(grep '^XMS_SQL_SA_PASSWORD=' scripts/dev-infra/.env | cut -d= -f2-)"

echo "Equivalencias y lugares (lgw-ort06-homologacion.sql)"
docker exec -i "$XMS_CONTENEDOR_SQL" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$PASS" -d unimar_xms -b -I \
  <scripts/dev-infra/semillas/lgw-ort06-homologacion.sql >/dev/null

uuid() { uuidgen | tr 'A-Z' 'a-z'; }
erp() { printf 'SIM-%s-%s' "$1" "$(printf '%s%s' "$PREFIJO" "$2" | shasum | cut -c1-8)"; }   # <= 20 caracteres

DATA='{"tipoOperacion":"EXPO","expediente":"exp-2026-0001","booking":"bkg 123456","cliente":{"ruc":"20100412447","contacto":{"nombre":"Juan Perez","correo":"jperez@cliente.pe","celular":"999-123-456"}},"tipoCarga":"REFRIGERADA","categoriaCarga":"AGRO","tipoServicio":"EXPO","centroCosto":"CALLAO","prioridad":"media","valorReferencial":150000.5,"refrigerada":true,"contenedores":[{"tipoIso":"40RH","cantidad":2,"pesoKg":52000.5},{"tipoIso":"20GP","cantidad":1,"pesoKg":21000}],"transportista":{"documento":"20512345671"},"ubicaciones":{"depositoTemporal":"DEP-CALLAO-01","planta":"PLA-AGRO-01","terminal":"TER-APM-01"},"citas":{"retiroVacio":{"inicio":"2026-12-01T13:00:00Z"},"llenado":{"inicio":"2026-12-01T18:00:00Z","fin":"2026-12-01T20:30:00Z"},"ingresoPuerto":{"inicio":"2026-12-02T14:00:00Z"},"cutOff":"2026-12-02T22:00:00Z"},"notas":"Carga delicada","maritimo":{"naviera":"msc","nave":"msc anna","viaje":"fx123a","etd":"2026-12-04T05:00:00Z","pol":"pecll","pod":"nlrtm"},"reefer":{"temperatura":"-0.5","ventilacion":"15","coldTreatment":true}}'
# Carga seca: sin transportista, sin refrigeración ni condiciones reefer (no viajan aireAcondicionado ni temperatura).
DATA_SECA='{"tipoOperacion":"EXPO","expediente":"exp-2026-0002","booking":"bkg 654321","cliente":{"ruc":"20100412447"},"tipoCarga":"SECA","categoriaCarga":"GENERAL","tipoServicio":"EXPO","centroCosto":"CALLAO","refrigerada":false,"contenedores":[{"tipoIso":"20GP","cantidad":3,"pesoKg":21000}],"ubicaciones":{"depositoTemporal":"DEP-CALLAO-01","planta":"PLA-AGRO-01","terminal":"TER-APM-01"},"citas":{"retiroVacio":{"inicio":"2026-12-01T13:00:00Z"},"llenado":{"inicio":"2026-12-01T18:00:00Z"},"ingresoPuerto":{"inicio":"2026-12-02T14:00:00Z"}}}'
DATA_ANULACION='{"cliente":{"ruc":"20100412447"},"motivoAnulacion":"Cliente cancela"}'

# evento <ce_type> <clave> <version> <erp> <data> [ce_id] [cuerpo completo]
evento() {
  local tipo="$1" clave="$2" version="$3" codigo="$4" data="$5" id="${6:-$(uuid)}" cuerpo="${7:-}"
  [ -n "$cuerpo" ] || cuerpo="{\"orderId\":\"$clave\",\"version\":$version,\"erpCodigo\":\"$codigo\",\"data\":$data}"
  local cabeceras="ce_specversion~1.0,ce_id~$id,ce_source~sil,ce_type~$tipo,content-type~application/json,baggage~unimar.transaction.id=TX-2026-SEMBRADA"
  printf '%s%s%s%s%s\n' "$cabeceras" "$TAB" "$clave" "$TAB" "$cuerpo"
}

{
  evento "$EMITIDA" "$PREFIJO-NUEVA" 1 "$(erp ACC NUEVA)" "$DATA"
  ID_DUP="$(uuid)"
  evento "$EMITIDA" "$PREFIJO-DUPLICADA" 1 "$(erp ACC DUPLICADA)" "$DATA" "$ID_DUP"
  evento "$EMITIDA" "$PREFIJO-DUPLICADA" 1 "$(erp ACC DUPLICADA)" "$DATA" "$ID_DUP"
  evento "$EMITIDA" "$PREFIJO-VERSION" 2 "$(erp ACC VERSION)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-VERSION" 1 "$(erp ACC VERSION)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-VERSION" 2 "$(erp ACC VERSION)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-REENVIO" 1 "$(erp ACC REENVIO)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-REENVIO" 2 "$(erp ACC REENVIO)" "${DATA/\"cantidad\":2/\"cantidad\":5}"
  evento "$EMITIDA" "$PREFIJO-ANULADA" 1 "$(erp ACC ANULADA)" "$DATA"
  evento "$ANULADA" "$PREFIJO-ANULADA" 2 "$(erp ACC ANULADA)" "$DATA_ANULACION"
  evento "$EMITIDA" "$PREFIJO-RECHAZO" 1 "$(erp REJECT RECHAZO)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-PLANIFICADA" 1 "$(erp PLANNED PLANIFICADA)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-PLANIFICADA" 2 "$(erp PLANNED PLANIFICADA)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-SINNUMERO" 1 "$(erp NONUM SINNUMERO)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-UNAVEZ" 1 "$(erp 500ONCE UNAVEZ)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-TARDIA" 1 "$(erp LATE TARDIA)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-LIMITE" 1 "$(erp 429 LIMITE)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-CANTIDAD0" 1 "$(erp ACC CANTIDAD0)" "${DATA/\"cantidad\":2/\"cantidad\":0}"
  evento "$EMITIDA" "$PREFIJO-RUCMALO" 1 "$(erp ACC RUCMALO)" "${DATA/20100412447/20100412448}"
  evento "$EMITIDA" "$PREFIJO-RUCNOEXISTE" 1 "$(erp ACC RUCNOEXISTE)" "${DATA/20100412447/20100000009}"
  evento "$EMITIDA" "$PREFIJO-SINEQUIV" 1 "$(erp ACC SINEQUIV)" "${DATA/\"centroCosto\":\"CALLAO\"/\"centroCosto\":\"LIMA-NORTE\"}"
  evento "$EMITIDA" "$PREFIJO-LUGARBAJA" 1 "$(erp ACC LUGARBAJA)" "${DATA/DEP-CALLAO-01/DEP-BAJA-01}"
  evento "$EMITIDA" "$PREFIJO-VALORLARGO" 1 "$(erp ACC VALORLARGO)" "${DATA/\"categoriaCarga\":\"AGRO\"/\"categoriaCarga\":\"LARGA\"}"
  evento "$EMITIDA" "$PREFIJO-SECA" 1 "$(erp ACC SECA)" "$DATA_SECA"
  evento "$EMITIDA" "$PREFIJO-BOOKINGLARGO" 1 "$(erp ACC BOOKINGLARGO)" "${DATA/bkg 123456/bkg 123456 con un booking de mas de veinte caracteres}"
  evento "$EMITIDA" "$PREFIJO-IMPO" 1 "$(erp ACC IMPO)" "${DATA/\"tipoOperacion\":\"EXPO\"/\"tipoOperacion\":\"IMPO\"}"
  evento "$EMITIDA" "$PREFIJO-TEMPMALA" 1 "$(erp ACC TEMPMALA)" "${DATA/\"temperatura\":\"-0.5\"/\"temperatura\":\"abc\"}"
  evento "$EMITIDA" "$PREFIJO-VENENO" 1 "$(erp ACC VENENO)" "$DATA" "" "{esto no es json"
  evento "sil.solicitud.otra-cosa" "$PREFIJO-AJENO" 1 "$(erp ACC AJENO)" "$DATA"
  # Los tres casos que fallan o se demoran van al final: el circuito abierto y la DLQ no deben demorar a los demás.
  evento "$EMITIDA" "$PREFIJO-BASURA" 1 "$(erp GARBAGE BASURA)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-CAIDO" 1 "$(erp 500 CAIDO)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-LENTA" 1 "$(erp TIMEOUT LENTA)" "$DATA"
  evento "$EMITIDA" "$PREFIJO-FIN" 1 "$(erp ACC FIN)" "$DATA"
} | docker exec -i "$KAFKA_CONTAINER" /opt/kafka/bin/kafka-console-producer.sh \
      --bootstrap-server "$BOOTSTRAP" --topic "$TOPIC" \
      --property parse.headers=true --property parse.key=true \
      --property headers.key.separator='~'

echo "Sembradas las órdenes del prefijo $PREFIJO en $TOPIC. El testigo es $PREFIJO-FIN."

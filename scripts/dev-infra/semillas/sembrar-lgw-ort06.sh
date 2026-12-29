#!/usr/bin/env bash
# Semillas de LGW-ORT-06 (Incremento 2): carga las equivalencias, los lugares y los mapeos de cliente y transportista (D-061,
# lgw-ort06-homologacion.sql) y publica en
# `sil.job.event` TODOS los casos del adaptador como `ServiceOrderSent` de SIL (D-055) hacia LOGAWARE_TMS. Con XMS_SEMILLAS_MAPA anota
# «<prefijo-caso> <ce_id> <Número ERP>» por envío: el acuse de ADR-0304 va con clave = ce_id (D-057). Requiere `dev-infra.sh up`, el esquema migrado, el simulador de LOGAWARE y el host con
# LGW-ORT-06 encendido (ver ../e2e-lgw-ort06.sh). Las mismas formas que las semillas de las pruebas (LogawareSeeds en Presentation.IntegrationTest).
#
# Uso: bash scripts/dev-infra/semillas/sembrar-lgw-ort06.sh [prefijo]   (el prefijo hace únicos los ids; por omisión, la hora)
#
# Caso            Qué envía                                         Desenlace esperado
#   NUEVA         v1 válida                                         acuse aceptada con n.° de ORT; LOGAWARE recibe 1 orden
#   DUPLICADA     v1 dos veces con el mismo ce_id                   UN acuse (inbox); LOGAWARE no se vuelve a llamar
#   VERSION       v2, luego v1 y v2                                 UN acuse (guardia de versión)
#   REENVIO       v1 y luego v2 con la misma clave                  dos acuses con el MISMO n.° de ORT; 1 orden en LOGAWARE
#   ANULADA       v1; el E2E la anula después por HTTP (D-058)      accepted y luego cancelled; la orden queda anulada («C»)
#   RECHAZO       escenario REJECT                                  rechazada con los errores de LOGAWARE, sin reintento
#   PLANIFICADA   alta v1 y cambio v2 sobre orden planificada       v1 aceptada, v2 rechazada (lgw.ort06.already_planned)
#   SINNUMERO     escenario NONUM                                   aceptada con ORT nula (respuesta documentada de ORT-06)
#   UNAVEZ        escenario 500ONCE                                 falla técnica una vez y se recupera: aceptada
#   LIMITE        escenario 429 (Retry-After de 1 s)                 429 una vez: el limitador pausa y la orden se acepta tras la pausa
#   CAIDO         escenario 500                                     circuit breaker, acuse failed y DLQ por infraestructura
#   LENTA         escenario TIMEOUT (el tercero no responde)        el tope de la orden (OrderTimeout, D-035) corta la llamada y la orden
#                                                                   falla como indisponibilidad ANTES del HandlerTimeout; DLQ por infraestructura
#   BASURA        escenario GARBAGE (respuesta que no es JSON)      reintento en sitio (3), acuse failed y DLQ
#   TARDIA        escenario LATE                                    aceptada pese a la demora
#   CANTIDAD0     cantidad de contenedores 0                        rechazada ort06.cargo.quantity.invalid, sin llamada
#   RUCMALO       cliente CLI-RUCMALO, mapeado a un RUC inválido     rechazada ort06.customer.ruc.invalid (homologación), sin llamada
#   RUCNOEXISTE   cliente CLI-NOLGW, mapeado a un RUC que LOGAWARE   rechazada ort06.customer.not_found, sin ORT-06
#                 no conoce (CLI-01)
#   CLIENTEBAJA   cliente CLI-BAJA, con el mapeo dado de baja       aceptada; la fila no cuenta y viaja su RUC de SIL (20104420282)
#   SINMAPEO      cliente sin fila de mapeo y sin PE-RUC            rechazada ort06.homologation.missing (cliente), sin llamada
#   SOLORUC       cliente sin código, con RUC de SIL 20601234565    aceptada; viaja el documento mapeado por RUC (20512345671)
#   CONTRANSP     transport.carrier TRA-0001 (propuesta a SIL)       aceptada; transportistaDctoIdentidadNumero mapeado y comprobado en PRO-01
#   TRANSPNOEXISTE transport.carrier TRA-NOLGW (PRO-01 no lo tiene) rechazada ort06.carrier.not_found, sin ORT-06
#   SINEQUIV      sede (centro de costo) sin equivalencia           rechazada ort06.homologation.missing con el código
#   LUGARBAJA     depósito dado de baja en la proyección de MDM     rechazada ort06.location.missing
#   VALORLARGO    categoría cuya equivalencia no cabe en LOGAWARE   rechazada ort06.contract.length
#   SECA          carga seca sin transportista ni reefer            aceptada; sin aireAcondicionado, temperatura ni transportista (v0.2)
#   BOOKINGLARGO  booking de más de 20 caracteres                   aceptada; cargas[].dctoRef se omite (no cabe en STRING 20) y el booking
#                                                                   viaja completo en dctoReferenciaB
#   IMPO          tipoOperacion IMPO (sin plantilla de tramos)      rechazada ort06.operation.unsupported, sin llamada (Factory, D-052)
#   SINCORREO     dispatch sin senderEmail                          rechazada ort06.contact.mail.missing, sin llamada
#   VENENO        cuerpo que no es JSON                             DLQ sin acuse (ilegible), sin bloquear la partición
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
TOPIC="sil.job.event"
ENVIADA="sil.job.service-order-sent"
MAPA="${XMS_SEMILLAS_MAPA:-/dev/null}"
TAB=$'\t'
PASS="$(grep '^XMS_SQL_SA_PASSWORD=' scripts/dev-infra/.env | cut -d= -f2-)"

echo "Equivalencias y lugares (lgw-ort06-homologacion.sql)"
docker exec -i "$XMS_CONTENEDOR_SQL" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$PASS" -d unimar_xms -b -I \
  <scripts/dev-infra/semillas/lgw-ort06-homologacion.sql >/dev/null

uuid() { uuidgen | tr 'A-Z' 'a-z'; }
erp() { printf 'SIM-%s-%s' "$1" "$(printf '%s%s' "$PREFIJO" "$2" | shasum | cut -c1-8)"; }   # <= 20 caracteres

# La foto de SIL (AsyncAPI 0.8.0): el mismo pedido que LogawareSeeds.Data() volcado por SilPhoto. Lo que SIL no trae (contacto, peso, volumen,
# temperatura, retiro del vacío e ingreso a puerto) lo completan los valores por omisión del adaptador (D-056). __ORDEN__, __ERP__, __VERSION__ y
# __EXPEDIENTE__ los pone `foto`.
GRUPO_REEFER='{"position":1,"status":"CURRENT","containerCount":2,"containerSize":{"code":"40"},"containerType":{"code":"RH"},"productType":{"code":"AGRO","name":"Agro"},"product":{"mdmReferenceId":"0193b200-7c2e-7a10-8b3c-4d5e6f708201","code":"PALTA-HASS","name":"Palta Hass"},"dangerousGoodsDivisionCodes":[]}'
GRUPO_SECO='{"position":2,"status":"CURRENT","containerCount":1,"containerSize":{"code":"20"},"containerType":{"code":"GP"},"productType":{"code":"AGRO","name":"Agro"},"product":{"mdmReferenceId":"0193b200-7c2e-7a10-8b3c-4d5e6f708201","code":"PALTA-HASS","name":"Palta Hass"},"dangerousGoodsDivisionCodes":[]}'
PLANTILLA='{"schemaVersion":1,"occurredAt":"2026-11-24T10:42:10-05:00","job":{"id":"__EXPEDIENTE__","code":"exp-2026-0001","operationType":"EXPO","bookingNumber":"bkg 123456","site":{"code":"CALLAO","name":"Callao"},"customer":{"code":"CLI-0001","name":"Cliente","taxIdentifier":{"type":"PE-RUC","number":"20100412447","countryCode":"PE"}},"carrier":{"code":"LIN-1","name":"msc"},"vessel":{"name":"msc anna"},"voyage":{"number":"fx123a","portCalls":[]},"portOfLoading":{"code":"pecll"},"portInstitution":{"code":"TER-APM-01"},"portOfDischarge":{"code":"nlrtm"},"cutOff":"2026-12-02T22:00:00Z","sailing":"2026-12-04T05:00:00Z","containerGroups":[__GRUPOS__],"documents":[]},"sentRequest":{"code":"SOL-1","version":__VERSION__},"sentOrder":{"id":"__ORDEN__","code":"__ERP__","service":{"unitCode":"CONTENEDOR"},"transport":{"emptyContainerDepotAddress":{"code":"DEP-CALLAO-01"},"fillingPlace":{"code":"PLA-AGRO-01"},"fillingAt":"2026-12-01T18:00:00Z","observations":"Carga delicada"}},"dispatch":{"sequence":1,"targetSystem":{"code":"LOGAWARE_TMS","mdmReferenceId":"0193b500-7c2e-7a10-8b3c-4d5e6f708501"},"replacesDispatchId":null,"senderEmail":"operador@unimar.example"}}'
GRUPO_SECO_GENERAL='{"position":1,"status":"CURRENT","containerCount":3,"containerSize":{"code":"20"},"containerType":{"code":"GP"},"productType":{"code":"GENERAL","name":"General"},"product":{"mdmReferenceId":"0193b200-7c2e-7a10-8b3c-4d5e6f708202","code":"QUINUA","name":"Quinua"},"dangerousGoodsDivisionCodes":[]}'
DATA="${PLANTILLA/__GRUPOS__/$GRUPO_REEFER,$GRUPO_SECO}"
# Carga seca: un grupo de contenedores secos (no viajan aireAcondicionado ni temperatura) de categoría GENERAL.
DATA_SECA="${PLANTILLA/__GRUPOS__/$GRUPO_SECO_GENERAL}"
# D-061: el cliente sin código (se mapea por su RUC de SIL) y el transportista terrestre en sentOrder.transport.carrier (propuesta a SIL).
CLIENTE_CON_CODIGO='"customer":{"code":"CLI-0001","name":"Cliente","taxIdentifier":{"type":"PE-RUC","number":"20100412447"'
CLIENTE_SOLO_RUC='"customer":{"name":"Cliente","taxIdentifier":{"type":"PE-RUC","number":"20601234565"'
TRANSPORTE='"transport":{'
DATA_SOLO_RUC="${DATA/"$CLIENTE_CON_CODIGO"/$CLIENTE_SOLO_RUC}"
# Sin fila vigente viaja el RUC de SIL (el simulador conoce 20104420282 y ninguna fila lo tiene); sin PE-RUC no hay documento que enviar.
CLIENTE_DE_BAJA='"customer":{"code":"CLI-BAJA","name":"Cliente","taxIdentifier":{"type":"PE-RUC","number":"20104420282"'
CLIENTE_SIN_PE_RUC='"customer":{"code":"CLI-DESCONOCIDO","name":"Cliente","taxIdentifier":{"type":"US-EIN","number":"123456789"'
DATA_CLIENTE_DE_BAJA="${DATA/"$CLIENTE_CON_CODIGO"/$CLIENTE_DE_BAJA}"
DATA_CLIENTE_SIN_PE_RUC="${DATA/"$CLIENTE_CON_CODIGO"/$CLIENTE_SIN_PE_RUC}"
TRANSPORTISTA='"carrier":{"code":"TRA-0001","name":"Transportes","taxIdentifier":{"type":"PE-RUC","number":"20512345671","countryCode":"PE"}},'
DATA_CON_TRANSPORTISTA="${DATA/"$TRANSPORTE"/$TRANSPORTE$TRANSPORTISTA}"
DATA_TRANSPORTISTA_NOLGW="${DATA_CON_TRANSPORTISTA/TRA-0001/TRA-NOLGW}"

# foto <clave> <version> <erp> <plantilla> -> la plantilla con la orden, la versión, el Número ERP y un expediente nuevo
foto() {
  local cuerpo="$4"
  cuerpo="${cuerpo//__ORDEN__/$1}"; cuerpo="${cuerpo//__VERSION__/$2}"; cuerpo="${cuerpo//__ERP__/$3}"; cuerpo="${cuerpo//__EXPEDIENTE__/$(uuid)}"
  printf '%s' "$cuerpo"
}

# evento <ce_type> <clave> <version> <erp> <plantilla> [ce_id] [cuerpo completo]
evento() {
  local tipo="$1" clave="$2" version="$3" codigo="$4" data="$5" id="${6:-$(uuid)}" cuerpo="${7:-}"
  [ -n "$cuerpo" ] || cuerpo="$(foto "$clave" "$version" "$codigo" "$data")"
  local cabeceras="ce_specversion~1.0,ce_id~$id,ce_source~sil,ce_type~$tipo,content-type~application/json,baggage~unimar.transaction.id=TX-2026-SEMBRADA"
  printf '%s %s %s\n' "$clave" "$id" "$codigo" >>"$MAPA"
  printf '%s%s%s%s%s\n' "$cabeceras" "$TAB" "$clave" "$TAB" "$cuerpo"
}

{
  evento "$ENVIADA" "$PREFIJO-NUEVA" 1 "$(erp ACC NUEVA)" "$DATA"
  ID_DUP="$(uuid)"
  evento "$ENVIADA" "$PREFIJO-DUPLICADA" 1 "$(erp ACC DUPLICADA)" "$DATA" "$ID_DUP"
  evento "$ENVIADA" "$PREFIJO-DUPLICADA" 1 "$(erp ACC DUPLICADA)" "$DATA" "$ID_DUP"
  evento "$ENVIADA" "$PREFIJO-VERSION" 2 "$(erp ACC VERSION)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-VERSION" 1 "$(erp ACC VERSION)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-VERSION" 2 "$(erp ACC VERSION)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-REENVIO" 1 "$(erp ACC REENVIO)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-REENVIO" 2 "$(erp ACC REENVIO)" "${DATA/\"containerCount\":2/\"containerCount\":5}"
  evento "$ENVIADA" "$PREFIJO-ANULADA" 1 "$(erp ACC ANULADA)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-RECHAZO" 1 "$(erp REJECT RECHAZO)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-PLANIFICADA" 1 "$(erp PLANNED PLANIFICADA)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-PLANIFICADA" 2 "$(erp PLANNED PLANIFICADA)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-SINNUMERO" 1 "$(erp NONUM SINNUMERO)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-UNAVEZ" 1 "$(erp 500ONCE UNAVEZ)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-TARDIA" 1 "$(erp LATE TARDIA)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-LIMITE" 1 "$(erp 429 LIMITE)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-CANTIDAD0" 1 "$(erp ACC CANTIDAD0)" "${DATA/\"containerCount\":2/\"containerCount\":0}"
  evento "$ENVIADA" "$PREFIJO-RUCMALO" 1 "$(erp ACC RUCMALO)" "${DATA/CLI-0001/CLI-RUCMALO}"
  evento "$ENVIADA" "$PREFIJO-RUCNOEXISTE" 1 "$(erp ACC RUCNOEXISTE)" "${DATA/CLI-0001/CLI-NOLGW}"
  evento "$ENVIADA" "$PREFIJO-CLIENTEBAJA" 1 "$(erp ACC CLIENTEBAJA)" "$DATA_CLIENTE_DE_BAJA"
  evento "$ENVIADA" "$PREFIJO-SINMAPEO" 1 "$(erp ACC SINMAPEO)" "$DATA_CLIENTE_SIN_PE_RUC"
  evento "$ENVIADA" "$PREFIJO-SOLORUC" 1 "$(erp ACC SOLORUC)" "$DATA_SOLO_RUC"
  evento "$ENVIADA" "$PREFIJO-CONTRANSP" 1 "$(erp ACC CONTRANSP)" "$DATA_CON_TRANSPORTISTA"
  evento "$ENVIADA" "$PREFIJO-TRANSPNOEXISTE" 1 "$(erp ACC TRANSPNOEXISTE)" "$DATA_TRANSPORTISTA_NOLGW"
  evento "$ENVIADA" "$PREFIJO-SINEQUIV" 1 "$(erp ACC SINEQUIV)" "${DATA/\"site\":{\"code\":\"CALLAO\"/\"site\":{\"code\":\"LIMA-NORTE\"}"
  evento "$ENVIADA" "$PREFIJO-LUGARBAJA" 1 "$(erp ACC LUGARBAJA)" "${DATA/DEP-CALLAO-01/DEP-BAJA-01}"
  evento "$ENVIADA" "$PREFIJO-VALORLARGO" 1 "$(erp ACC VALORLARGO)" "${DATA//\"productType\":{\"code\":\"AGRO\"/\"productType\":{\"code\":\"LARGA\"}"
  evento "$ENVIADA" "$PREFIJO-SECA" 1 "$(erp ACC SECA)" "$DATA_SECA"
  evento "$ENVIADA" "$PREFIJO-BOOKINGLARGO" 1 "$(erp ACC BOOKINGLARGO)" "${DATA/bkg 123456/bkg 123456 con un booking de mas de veinte caracteres}"
  evento "$ENVIADA" "$PREFIJO-IMPO" 1 "$(erp ACC IMPO)" "${DATA/\"operationType\":\"EXPO\"/\"operationType\":\"IMPO\"}"
  evento "$ENVIADA" "$PREFIJO-SINCORREO" 1 "$(erp ACC SINCORREO)" "${DATA/,\"senderEmail\":\"operador@unimar.example\"/}"
  evento "$ENVIADA" "$PREFIJO-VENENO" 1 "$(erp ACC VENENO)" "$DATA" "" "{esto no es json"
  evento "sil.job.otra-cosa" "$PREFIJO-AJENO" 1 "$(erp ACC AJENO)" "$DATA"
  # Los tres casos que fallan o se demoran van al final: el circuito abierto y la DLQ no deben demorar a los demás.
  evento "$ENVIADA" "$PREFIJO-BASURA" 1 "$(erp GARBAGE BASURA)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-CAIDO" 1 "$(erp 500 CAIDO)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-LENTA" 1 "$(erp TIMEOUT LENTA)" "$DATA"
  evento "$ENVIADA" "$PREFIJO-FIN" 1 "$(erp ACC FIN)" "$DATA"
} | docker exec -i "$KAFKA_CONTAINER" /opt/kafka/bin/kafka-console-producer.sh \
      --bootstrap-server "$BOOTSTRAP" --topic "$TOPIC" \
      --property parse.headers=true --property parse.key=true \
      --property headers.key.separator='~'

echo "Sembradas las órdenes del prefijo $PREFIJO en $TOPIC. El testigo es $PREFIJO-FIN."

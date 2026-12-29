#!/usr/bin/env bash
# E2E LOCAL de LGW-ORT-06 (Incremento 2): dev-infra (Kafka + SQL Server) -> Migrator -> simulador de LOGAWARE -> host de XMS con LGW-ORT-06
# encendido -> semillas (todos los casos, como ServiceOrderSent de SIL) -> verificación del rastro (acuses, DLQ, correlación y lo que LOGAWARE recibió). Sale con 0 solo si
# TODO coincide. «100 % contra simulador, cierre condicional»: este script no prueba nada contra el sandbox real de LogAware.
#
# Uso (desde la raíz): bash scripts/dev-infra/e2e-lgw-ort06.sh [--conservar]    (--conservar deja la infraestructura arriba al terminar)
# Requisitos: Docker y el SDK de .NET 10. La clave de SQL Server sale de scripts/dev-infra/.env (la genera `dev-infra.sh up`).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
# shellcheck source=lib-esperas.sh
source scripts/dev-infra/lib-esperas.sh   # carga también lib-instancia.sh: contenedores y puertos de la instancia (D-054)
# shellcheck source=lib-acuses.sh
source scripts/dev-infra/lib-acuses.sh    # acuses de ADR-0304 por el ce_id de cada envío sembrado (D-057) y la anulación HTTP (D-058)
CONSERVAR=0; [ "${1:-}" = "--conservar" ] && CONSERVAR=1
PUERTO="$XMS_E2E_PUERTO"   # 5199 en la instancia predeterminada; la segunda réplica usa PUERTO+1
PREFIJO="L$(date +%H%M%S)"
LOG="$(mktemp -t xms-e2e-lgw-host.XXXXXX)"
XMS_SEMILLAS_MAPA="$(mktemp -t xms-e2e-lgw-mapa.XXXXXX)"; export XMS_SEMILLAS_MAPA
HOST_PID=""
HOST_B_PID=""
LOG_B="$(mktemp -t xms-e2e-lgw-host-b.XXXXXX)"
FALLOS=0

limpiar() {
  [ -n "$HOST_PID" ] && kill "$HOST_PID" 2>/dev/null || true
  [ -n "$HOST_B_PID" ] && { pkill -P "$HOST_B_PID" 2>/dev/null; kill "$HOST_B_PID" 2>/dev/null; } || true
  bash scripts/dev-infra/simulador-logaware.sh down >/dev/null 2>&1 || true
  [ "$CONSERVAR" -eq 1 ] || bash scripts/dev-infra/dev-infra.sh down >/dev/null 2>&1 || true
}
trap limpiar EXIT

verificar() { # verificar "<descripción>" <esperado> <real>
  if [ "$2" = "$3" ]; then echo "  [OK] $1 ($3)"; else echo "  [X]  $1: esperado $2, hubo $3"; FALLOS=$((FALLOS + 1)); fi
}

leer_topic() { # leer_topic <topic> -> "<headers>|<clave>|<valor>" por línea
  docker exec "$XMS_CONTENEDOR_KAFKA" /opt/kafka/bin/kafka-console-consumer.sh --bootstrap-server kafka:19092 --topic "$1" --from-beginning \
    --timeout-ms 8000 --property print.key=true --property print.headers=true --property key.separator='|' 2>/dev/null || true
}

xms_instancia_resumen   # qué instancia y qué puertos usa este E2E (quien lee el log lo sabe)
echo "1/8 Infraestructura local (Kafka, SQL Server, observabilidad)"
LOG_UP="$(mktemp -t xms-e2e-up.XXXXXX)"
bash scripts/dev-infra/dev-infra.sh up >"$LOG_UP" 2>&1 || { echo "  ✘ dev-infra.sh up falló:" >&2; cat "$LOG_UP" >&2; exit 1; }
esperar_sql          # tope XMS_ESPERA_SQL_S (240 s); unhealthy o salida = falla en el acto (código 3)
esperar_kafka_init   # tope XMS_ESPERA_KAFKA_INIT_S (120 s); exige salida 0 (código 4)

echo "2/8 Esquema (Migrator)"
bash scripts/dev-infra/migrar-local.sh migrate

echo "3/8 Simulador de LOGAWARE"
# Con el n.° de ORT en data.numero (el Swagger documenta solo isSuccess; SINNUMERO ejerce la aceptación sin número).
Simulator__OrtNumberInReply=true bash scripts/dev-infra/simulador-logaware.sh up
bash scripts/dev-infra/simulador-logaware.sh reset >/dev/null

# arrancar_host <puerto> <log>: deja el PID en ULTIMO_PID. El candado de líder (D-036) va con latidos de un segundo para no esperar de más.
# El cupo de 60 llamadas por hora se levanta: aquí se hacen más y las órdenes esperarían hasta una hora.
arrancar_host() {
  env "ConnectionStrings__Xms=$(xms_cadena_sql "$PASS")" \
    "Messaging__Kafka__BootstrapServers=$XMS_KAFKA_BOOTSTRAP" Messaging__Kafka__SecurityProtocol=Plaintext Messaging__Kafka__AllowPlaintext=true \
    Messaging__Kafka__RetryBaseDelay=00:00:00.100 Messaging__Kafka__RetryMaxDelay=00:00:00.500 \
    Messaging__Kafka__InfrastructureProbeLimit=4 Messaging__Kafka__InfrastructureCircuitBreakDuration=00:00:02 \
    Messaging__Outbox__PollInterval=00:00:00.300 \
    Messaging__Kafka__HandlerTimeout=00:00:20 "Xms__Adapters__LGW-ORT-06__OrderTimeout=00:00:04" \
    "Authentication__Jwks__Url=$XMS_SIM_URL/ums/.well-known/jwks.json" Authentication__Jwks__MinRefreshMinutes=0 \
    "Xms__Adapters__LGW-ORT-06__Enabled=true" "Xms__Adapters__LGW-ORT-06__BaseUrl=$XMS_SIM_URL/test-api" "Xms__Adapters__LGW-ORT-06__LoginUrl=$XMS_SIM_URL/lms-mobile/api/LoginWebAPI" "Xms__Adapters__LGW-ORT-06__CallTimeout=00:00:05" \
    "Xms__Adapters__LGW-ORT-06__CircuitBreaker__MinimumThroughput=6" "Xms__Adapters__LGW-ORT-06__CircuitBreaker__SamplingDuration=00:00:01" \
    "Xms__Adapters__LGW-ORT-06__CircuitBreaker__BreakDuration=00:00:01" \
    "Xms__Adapters__LGW-ORT-06__Quota__Limit=100000" \
    "Xms__Adapters__LGW-ORT-06__Leader__AcquireInterval=00:00:01" "Xms__Adapters__LGW-ORT-06__Leader__HeartbeatInterval=00:00:01" \
    "Xms__Adapters__LGW-ORT-06__Leader__HeartbeatTimeout=00:00:01" \
    XMS_LGW_USER=simulador XMS_LGW_PASSWORD=simulador XMS_LGW_COMPANY=UNITST \
    "Observability__Tracing__OtlpEndpoint=${XMS_OTLP_ENDPOINT:-}" \
    ASPNETCORE_ENVIRONMENT=Development "ASPNETCORE_URLS=http://127.0.0.1:$1" \
    dotnet run --no-build --no-launch-profile --project src/apps/xms-api/Unimar.Xms.Presentation >"$2" 2>&1 &
  ULTIMO_PID=$!
  esperar_http "http://127.0.0.1:$1/health" "$ULTIMO_PID" "$2" "El host de XMS"   # tope XMS_ESPERA_HTTP_S (90 s), código 5
}

echo "4/8 Host de XMS con LGW-ORT-06 encendido (las credenciales llegan por referencia env:)"
PASS="$(grep '^XMS_SQL_SA_PASSWORD=' scripts/dev-infra/.env | cut -d= -f2-)"
dotnet build src/apps/xms-api/Unimar.Xms.Presentation --nologo -v q >/dev/null
arrancar_host "$PUERTO" "$LOG"
HOST_PID=$ULTIMO_PID
sleep 5   # el grupo de consumo se asigna tras responder la salud

echo "5/8 Semillas: todos los casos"
bash scripts/dev-infra/semillas/sembrar-lgw-ort06.sh "$PREFIJO"

echo "6/8 Esperando el testigo $PREFIJO-FIN"
hay_acuse() { ACUSES="$(leer_topic "$TOPIC_ACUSES")"; [ "$(n_acuses "$1")" -ge 1 ]; }
# Sin testigo no hay verificación válida: vencer el tope FALLA (código 5), no sigue a verificar con datos a medias.
esperar_hasta "${XMS_ESPERA_TESTIGO_S:-240}" "el acuse del testigo $PREFIJO-FIN" hay_acuse FIN

echo "7/8 Verificación"
# D-058: la anulación síncrona de ANULADA, como la pide SIL; su repetición con la misma clave devuelve lo guardado.
RESPUESTA_ANULACION="$(mktemp -t xms-e2e-anulacion.XXXXXX)"
CODIGO_SIN_TOKEN="$(anular "$PUERTO" ANULADA "$RESPUESTA_ANULACION" -)"
CODIGO_ANULACION="$(anular "$PUERTO" ANULADA "$RESPUESTA_ANULACION")"; CUERPO_ANULACION="$(cat "$RESPUESTA_ANULACION")"
CODIGO_REPETIDA="$(anular "$PUERTO" ANULADA "$RESPUESTA_ANULACION")"
sleep 2   # el relay publica el acuse cancelled
ACUSES="$(leer_topic "$TOPIC_ACUSES")"
DLQ="$(leer_topic dlq.xms-lgw-ort-06)"
n() { printf '%s\n' "$1" | grep -c "|$PREFIJO-$2|" || true; }
ACEPTADA='ce_type:xms.tms-order.accepted'
verificar "NUEVA: un acuse accepted" 1 "$(acuses_con NUEVA "$ACEPTADA")"
verificar "DUPLICADA: un solo acuse (inbox)" 1 "$(n_acuses DUPLICADA)"
verificar "VERSION: un solo acuse (guardia de versión)" 1 "$(n_acuses VERSION)"
verificar "REENVIO: dos acuses" 2 "$(n_acuses REENVIO)"
verificar "ANULADA: sin token de cliente de UMS, 401 (ADR-0308 D5.4)" 401 "$CODIGO_SIN_TOKEN"
verificar "ANULADA: 200 ACCEPTED y la repetición también 200" "200 200" "$CODIGO_ANULACION $CODIGO_REPETIDA"
verificar "ANULADA: la respuesta dice ACCEPTED" 1 "$(printf '%s' "$CUERPO_ANULACION" | grep -c '"outcome":"ACCEPTED"' || true)"
verificar "ANULADA: accepted y luego un solo cancelled (ADR-0304 D8.6)" "1 1" "$(acuses_con ANULADA "$ACEPTADA") $(acuses_con ANULADA 'ce_type:xms.tms-order.cancelled')"
verificar "RECHAZO: rechazada por LOGAWARE" 1 "$(acuses_con RECHAZO 'lgw.rejected')"
verificar "PLANIFICADA: dos acuses, el segundo rechazado" 1 "$(acuses_con PLANIFICADA 'lgw.ort06.already_planned')"
verificar "SINNUMERO: un acuse accepted (con ORT nula)" 1 "$(acuses_con SINNUMERO "$ACEPTADA")"
verificar "UNAVEZ: accepted tras una falla técnica" 1 "$(acuses_con UNAVEZ "$ACEPTADA")"
verificar "TARDIA: accepted pese a la demora" 1 "$(acuses_con TARDIA "$ACEPTADA")"
verificar "LIMITE: accepted tras el 429 con Retry-After (el limitador pausó)" 1 "$(acuses_con LIMITE "$ACEPTADA")"
verificar "CANTIDAD0: rechazada sin llamar" 1 "$(acuses_con CANTIDAD0 'ort06.cargo.quantity.invalid')"
verificar "RUCMALO: cliente mapeado a un RUC inválido, rechazada sin llamar (D-061)" 1 "$(acuses_con RUCMALO 'ort06.customer.ruc.invalid')"
verificar "RUCNOEXISTE: cliente mapeado a un RUC que LOGAWARE no tiene, rechazada por CLI-01" 1 "$(acuses_con RUCNOEXISTE 'ort06.customer.not_found')"
verificar "CLIENTEBAJA: mapeo del cliente dado de baja, viaja su RUC de SIL: accepted" 1 "$(acuses_con CLIENTEBAJA "$ACEPTADA")"
verificar "SINMAPEO: cliente sin fila de mapeo ni PE-RUC, rechazada sin llamar" 1 "$(acuses_con SINMAPEO 'ort06.homologation.missing')"
verificar "SOLORUC: cliente sin código, mapeado por su RUC de SIL: accepted" 1 "$(acuses_con SOLORUC "$ACEPTADA")"
verificar "CONTRANSP: con transport.carrier mapeado y comprobado en PRO-01: accepted" 1 "$(acuses_con CONTRANSP "$ACEPTADA")"
verificar "TRANSPNOEXISTE: transportista mapeado que PRO-01 no tiene, rechazada sin ORT-06" 1 "$(acuses_con TRANSPNOEXISTE 'ort06.carrier.not_found')"
verificar "SINEQUIV: rechazada con el código que falta" 1 "$(acuses_con SINEQUIV 'ort06.homologation.missing')"
verificar "LUGARBAJA: rechazada" 1 "$(acuses_con LUGARBAJA 'ort06.location.missing')"
verificar "VALORLARGO: rechazada, no se trunca" 1 "$(acuses_con VALORLARGO 'ort06.contract.length')"
verificar "SECA: accepted (carga seca, sin transportista ni reefer)" 1 "$(acuses_con SECA "$ACEPTADA")"
verificar "BOOKINGLARGO: accepted (dctoRef se omite, el booking va completo en dctoReferenciaB)" 1 "$(acuses_con BOOKINGLARGO "$ACEPTADA")"
verificar "IMPO: rechazada sin llamar, sin plantilla de tramos" 1 "$(acuses_con IMPO 'ort06.operation.unsupported')"
verificar "SINCORREO: rechazada sin llamar, quien transfiere no tiene correo" 1 "$(acuses_con SINCORREO 'ort06.contact.mail.missing')"
verificar "AJENO: sin acuse ni DLQ" 0 "$(( $(n_acuses AJENO) + $(n "$DLQ" AJENO) ))"
verificar "VENENO: en la DLQ y sin acuse (ilegible)" "1 0" "$(n "$DLQ" VENENO) $(n_acuses VENENO)"
verificar "BASURA: acuse failed y DLQ tras los reintentos" "1 1" "$(acuses_con BASURA 'ce_type:xms.tms-order.failed') $(n "$DLQ" BASURA)"
verificar "CAIDO: acuse failed y DLQ por infraestructura" "1 1" "$(acuses_con CAIDO 'ce_type:xms.tms-order.failed') $(n "$DLQ" CAIDO)"
verificar "LENTA: acuse failed y DLQ por infraestructura (el tope de la orden cortó la llamada del tercero que no responde)" "1 1" "$(acuses_con LENTA 'ce_type:xms.tms-order.failed') $(n "$DLQ" LENTA)"
verificar "FIN: el testigo tiene acuse" 1 "$(n_acuses FIN)"
DEL_PREFIJO="$(acuses_del_prefijo)"
verificar "Acuses con unimar.adapter.code LGW-ORT-06" "$(printf '%s\n' "$DEL_PREFIJO" | grep -c .)" "$(printf '%s\n' "$DEL_PREFIJO" | grep -c 'unimar.adapter.code:LGW-ORT-06' || true)"
verificar "Acuses del alta con el localizador adoptado de la entrada (el cancelled lleva el suyo)" "$(printf '%s\n' "$DEL_PREFIJO" | grep -vc 'xms.tms-order.cancelled')" "$(printf '%s\n' "$DEL_PREFIJO" | grep -c 'unimar.transaction.id:TX-2026-SEMBRADA' || true)"

# D-035: con el tercero lento la orden termina clasificada por SU tope (OrderTimeout 4 s < CallTimeout 5 s < HandlerTimeout 20 s) y el
# manejador del consumidor no vence a mitad de orden. El bloque registra «superó el tiempo límite» cuando el manejador vence.
verificar "Ningún manejador venció por HandlerTimeout (la orden termina antes, clasificada)" 0 "$(grep -c 'superó el tiempo límite' "$LOG" || true)"
# La indisponibilidad por tope de orden trae como causa directa la cancelación; la de un fallo HTTP trae LogawareUnavailableException.
CORTES="$(grep -A1 'ProviderUnavailableException: El tercero de .* no está disponible\.$' "$LOG" | grep -c -- '---> System.OperationCanceledException' || true)"
verificar "El tope de la orden cortó al menos una llamada lenta (indisponibilidad con causa de cancelación, no de fallo HTTP)" 1 "$([ "${CORTES:-0}" -ge 1 ] && echo 1 || echo 0)"

ESTADO="$(bash scripts/dev-infra/simulador-logaware.sh status)"
verificar "LOGAWARE recibió 16 órdenes distintas (las que se aceptaron; reenviar no duplica)" 16 "$(printf '%s' "$ESTADO" | grep -o '"erpCodigo"' | wc -l | tr -d '[:space:]')"
verificar "LOGAWARE respondió un solo 429 (el de LIMITE) y el limitador no lo repitió" 1 "$(printf '%s' "$ESTADO" | grep -o '"rateLimited":[0-9]*' | cut -d: -f2)"
verificar "LOGAWARE vio 1 inicio de sesión mientras el token vale (sin tormenta)" 1 "$(printf '%s' "$ESTADO" | grep -o '"logins":[0-9]*' | cut -d: -f2)"

FILAS="$(docker exec "$XMS_CONTENEDOR_SQL" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$PASS" -d unimar_xms -h -1 -W \
  -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM xms_correlation.OrderCorrelations WHERE OrderId LIKE '$PREFIJO-%' AND AdapterCode='LGW-ORT-06' AND AdapterFamily='LGW-ORT' AND AdapterSystem='LGW'" 2>/dev/null | tr -d '[:space:]')"
verificar "Correlaciones del prefijo con código, familia y sistema (todas menos AJENO y VENENO; BASURA, CAIDO y LENTA quedan «en curso» tras la DLQ, D-027)" 30 "${FILAS:-0}"

# D-036: dos réplicas. La segunda espera SIN consumir (un solo miembro en el grupo); al morir la líder de golpe (kill -9, sin cerrar nada) SQL Server libera el
# candado, la segunda lo toma y consume. Tras una muerte brusca el reparto de particiones espera además la sesión del grupo de Kafka (45 s por omisión).
echo "8/8 Dos réplicas: la segunda espera y, al caer la líder, asume"
arrancar_host "$((PUERTO + 1))" "$LOG_B"
HOST_B_PID=$ULTIMO_PID
sleep 5
miembros() { docker exec "$XMS_CONTENEDOR_KAFKA" /opt/kafka/bin/kafka-consumer-groups.sh --bootstrap-server kafka:19092 --describe --group xms-lgw-ort-06 --members 2>/dev/null | grep -c '^xms-lgw-ort-06 ' || true; }
# El host elige líder también para los lugares de MDM (recurso xms.mdm-locations): aquí solo cuenta el candado del adaptador.
TOMO='tomó el candado de líder de xms:leader:LGW-ORT-06;'
ESPERA='espera el candado de líder de xms:leader:LGW-ORT-06 '
verificar "La líder tomó el candado" 1 "$(grep -ci "$TOMO" "$LOG" || true)"
verificar "La segunda espera el candado de líder" 1 "$(grep -ci "$ESPERA" "$LOG_B" || true)"
verificar "La segunda NO lo tomó mientras la líder vive" 0 "$(grep -ci "$TOMO" "$LOG_B" || true)"
verificar "Un solo consumidor en el grupo xms-lgw-ort-06 con dos réplicas vivas" 1 "$(miembros)"
pkill -9 -P "$HOST_PID" 2>/dev/null || true   # `dotnet run` lanza la aplicación como proceso hijo: sin matarla, la líder seguiría viva
kill -9 "$HOST_PID" 2>/dev/null || true
HOST_PID=""
# Sin relevo no hay nada que verificar: vencer el tope FALLA (código 5).
esperar_hasta "${XMS_ESPERA_RELEVO_S:-90}" "que la segunda réplica tome el candado de líder" grep -qi "$TOMO" "$LOG_B"
verificar "Al caer la líder la segunda tomó el candado" 1 "$(grep -ci "$TOMO" "$LOG_B" || true)"
PREFIJO_B="${PREFIJO}B"
bash scripts/dev-infra/semillas/sembrar-lgw-ort06.sh "$PREFIJO_B" >/dev/null
PREFIJO_A="$PREFIJO"; PREFIJO="$PREFIJO_B"
esperar_hasta "${XMS_ESPERA_TESTIGO_S:-240}" "el acuse de $PREFIJO_B-NUEVA tras el relevo" hay_acuse NUEVA
verificar "La segunda consumió y acusó una orden nueva tras el relevo" 1 "$(n_acuses NUEVA)"
PREFIJO="$PREFIJO_A"

echo
if [ "$FALLOS" -eq 0 ]; then echo "E2E de LGW-ORT-06: TODO en verde (contra el simulador)."; else echo "E2E de LGW-ORT-06: $FALLOS verificación(es) fallida(s). Log del host: $LOG"; exit 1; fi

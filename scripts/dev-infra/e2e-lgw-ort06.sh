#!/usr/bin/env bash
# E2E LOCAL de LGW-ORT-06 (Incremento 2): dev-infra (Kafka + SQL Server) -> Migrator -> simulador de LOGAWARE -> host de XMS con LGW-ORT-06
# encendido -> semillas (todos los casos) -> verificación del rastro (acuses, DLQ, correlación y lo que LOGAWARE recibió). Sale con 0 solo si
# TODO coincide. «100 % contra simulador, cierre condicional»: este script no prueba nada contra el sandbox real de LogAware.
#
# Uso (desde la raíz): bash scripts/dev-infra/e2e-lgw-ort06.sh [--conservar]    (--conservar deja la infraestructura arriba al terminar)
# Requisitos: Docker y el SDK de .NET 10. La clave de SQL Server sale de scripts/dev-infra/.env (la genera `dev-infra.sh up`).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
# shellcheck source=lib-esperas.sh
source scripts/dev-infra/lib-esperas.sh   # carga también lib-instancia.sh: contenedores y puertos de la instancia (D-054)
CONSERVAR=0; [ "${1:-}" = "--conservar" ] && CONSERVAR=1
PUERTO="$XMS_E2E_PUERTO"   # 5199 en la instancia predeterminada; la segunda réplica usa PUERTO+1
PREFIJO="L$(date +%H%M%S)"
LOG="$(mktemp -t xms-e2e-lgw-host.XXXXXX)"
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
bash scripts/dev-infra/simulador-logaware.sh up
bash scripts/dev-infra/simulador-logaware.sh reset >/dev/null

# arrancar_host <puerto> <log>: deja el PID en ULTIMO_PID. El candado de líder (D-036) va con latidos de un segundo para no esperar de más.
arrancar_host() {
  env "ConnectionStrings__Xms=$(xms_cadena_sql "$PASS")" \
    "Messaging__Kafka__BootstrapServers=$XMS_KAFKA_BOOTSTRAP" Messaging__Kafka__SecurityProtocol=Plaintext Messaging__Kafka__AllowPlaintext=true \
    Messaging__Kafka__RetryBaseDelay=00:00:00.100 Messaging__Kafka__RetryMaxDelay=00:00:00.500 \
    Messaging__Kafka__InfrastructureProbeLimit=4 Messaging__Kafka__InfrastructureCircuitBreakDuration=00:00:02 \
    Messaging__Outbox__PollInterval=00:00:00.300 \
    Messaging__Kafka__HandlerTimeout=00:00:20 "Xms__Adapters__LGW-ORT-06__OrderTimeout=00:00:04" \
    "Xms__Adapters__LGW-ORT-06__Enabled=true" "Xms__Adapters__LGW-ORT-06__BaseUrl=$XMS_SIM_URL" "Xms__Adapters__LGW-ORT-06__CallTimeout=00:00:05" \
    "Xms__Adapters__LGW-ORT-06__CircuitBreaker__MinimumThroughput=6" "Xms__Adapters__LGW-ORT-06__CircuitBreaker__SamplingDuration=00:00:01" \
    "Xms__Adapters__LGW-ORT-06__CircuitBreaker__BreakDuration=00:00:01" \
    "Xms__Adapters__LGW-ORT-06__Leader__AcquireInterval=00:00:01" "Xms__Adapters__LGW-ORT-06__Leader__HeartbeatInterval=00:00:01" \
    "Xms__Adapters__LGW-ORT-06__Leader__HeartbeatTimeout=00:00:01" \
    XMS_LGW_USER=simulador XMS_LGW_PASSWORD=simulador \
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
hay_acuse() { leer_topic xms.entrega-orden-transporte.evento | grep -q "|$1|"; }
# Sin testigo no hay verificación válida: vencer el tope FALLA (código 5), no sigue a verificar con datos a medias.
esperar_hasta "${XMS_ESPERA_TESTIGO_S:-240}" "el acuse del testigo $PREFIJO-FIN" hay_acuse "$PREFIJO-FIN"

echo "7/8 Verificación"
ACUSES="$(leer_topic xms.entrega-orden-transporte.evento)"
DLQ="$(leer_topic dlq.xms-lgw-ort-06)"
n() { printf '%s\n' "$1" | grep -c "|$PREFIJO-$2|" || true; }
motivo() { printf '%s\n' "$ACUSES" | grep "|$PREFIJO-$1|" | grep -c "$2" || true; }
verificar "NUEVA: un acuse" 1 "$(n "$ACUSES" NUEVA)"
verificar "DUPLICADA: un solo acuse (inbox)" 1 "$(n "$ACUSES" DUPLICADA)"
verificar "VERSION: un solo acuse (guardia de versión)" 1 "$(n "$ACUSES" VERSION)"
verificar "REENVIO: dos acuses" 2 "$(n "$ACUSES" REENVIO)"
verificar "ANULADA: dos acuses" 2 "$(n "$ACUSES" ANULADA)"
verificar "RECHAZO: rechazada por LOGAWARE" 1 "$(motivo RECHAZO 'lgw.rejected')"
verificar "PLANIFICADA: dos acuses, el segundo rechazado" 1 "$(motivo PLANIFICADA 'lgw.ort06.already_planned')"
verificar "SINNUMERO: un acuse aceptada" 1 "$(motivo SINNUMERO 'aceptada')"
verificar "UNAVEZ: aceptada tras una falla técnica" 1 "$(motivo UNAVEZ 'aceptada')"
verificar "TARDIA: aceptada pese a la demora" 1 "$(motivo TARDIA 'aceptada')"
verificar "LIMITE: aceptada tras el 429 con Retry-After (el limitador pausó)" 1 "$(motivo LIMITE 'aceptada')"
verificar "CANTIDAD0: rechazada sin llamar" 1 "$(motivo CANTIDAD0 'ort06.cargo.quantity.invalid')"
verificar "RUCMALO: rechazada sin llamar" 1 "$(motivo RUCMALO 'ort06.customer.ruc.invalid')"
verificar "RUCNOEXISTE: rechazada por CLI-01" 1 "$(motivo RUCNOEXISTE 'ort06.customer.not_found')"
verificar "SINEQUIV: rechazada con el código que falta" 1 "$(motivo SINEQUIV 'ort06.homologation.missing')"
verificar "LUGARBAJA: rechazada" 1 "$(motivo LUGARBAJA 'ort06.location.missing')"
verificar "VALORLARGO: rechazada, no se trunca" 1 "$(motivo VALORLARGO 'ort06.contract.length')"
verificar "SECA: aceptada (carga seca, sin transportista ni reefer)" 1 "$(motivo SECA 'aceptada')"
verificar "BOOKINGLARGO: aceptada (dctoRef se omite, el booking va completo en dctoReferenciaB)" 1 "$(motivo BOOKINGLARGO 'aceptada')"
verificar "IMPO: rechazada sin llamar, sin plantilla de tramos" 1 "$(motivo IMPO 'ort06.operation.unsupported')"
verificar "TEMPMALA: rechazada sin llamar" 1 "$(motivo TEMPMALA 'ort06.reefer.temperature.invalid')"
verificar "AJENO: sin acuse ni DLQ" 0 "$(( $(n "$ACUSES" AJENO) + $(n "$DLQ" AJENO) ))"
verificar "VENENO: en la DLQ" 1 "$(n "$DLQ" VENENO)"
verificar "BASURA: en la DLQ tras los reintentos" 1 "$(n "$DLQ" BASURA)"
verificar "CAIDO: en la DLQ por infraestructura" 1 "$(n "$DLQ" CAIDO)"
verificar "LENTA: en la DLQ por infraestructura (el tope de la orden cortó la llamada del tercero que no responde)" 1 "$(n "$DLQ" LENTA)"
verificar "FIN: el testigo tiene acuse" 1 "$(n "$ACUSES" FIN)"
verificar "Acuses con unimar.adapter.code LGW-ORT-06" "$(printf '%s\n' "$ACUSES" | grep -c "|$PREFIJO-")" "$(printf '%s\n' "$ACUSES" | grep "|$PREFIJO-" | grep -c 'unimar.adapter.code:LGW-ORT-06' || true)"
verificar "Acuses con el localizador adoptado de la entrada" "$(printf '%s\n' "$ACUSES" | grep -c "|$PREFIJO-")" "$(printf '%s\n' "$ACUSES" | grep "|$PREFIJO-" | grep -c 'unimar.transaction.id:TX-2026-SEMBRADA' || true)"

# D-035: con el tercero lento la orden termina clasificada por SU tope (OrderTimeout 4 s < CallTimeout 5 s < HandlerTimeout 20 s) y el
# manejador del consumidor no vence a mitad de orden. El bloque registra «superó el tiempo límite» cuando el manejador vence.
verificar "Ningún manejador venció por HandlerTimeout (la orden termina antes, clasificada)" 0 "$(grep -c 'superó el tiempo límite' "$LOG" || true)"
# La indisponibilidad por tope de orden trae como causa directa la cancelación; la de un fallo HTTP trae LogawareUnavailableException.
CORTES="$(grep -A1 'ProviderUnavailableException: El tercero de .* no está disponible\.$' "$LOG" | grep -c -- '---> System.OperationCanceledException' || true)"
verificar "El tope de la orden cortó al menos una llamada lenta (indisponibilidad con causa de cancelación, no de fallo HTTP)" 1 "$([ "${CORTES:-0}" -ge 1 ] && echo 1 || echo 0)"

ESTADO="$(bash scripts/dev-infra/simulador-logaware.sh status)"
verificar "LOGAWARE recibió 13 órdenes distintas (las que se aceptaron; reenviar no duplica)" 13 "$(printf '%s' "$ESTADO" | grep -o '"erpCodigo"' | wc -l | tr -d '[:space:]')"
verificar "LOGAWARE respondió un solo 429 (el de LIMITE) y el limitador no lo repitió" 1 "$(printf '%s' "$ESTADO" | grep -o '"rateLimited":[0-9]*' | cut -d: -f2)"
verificar "LOGAWARE vio 1 inicio de sesión mientras el token vale (sin tormenta)" 1 "$(printf '%s' "$ESTADO" | grep -o '"logins":[0-9]*' | cut -d: -f2)"

FILAS="$(docker exec "$XMS_CONTENEDOR_SQL" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$PASS" -d unimar_xms -h -1 -W \
  -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM xms_correlation.OrderCorrelations WHERE OrderId LIKE '$PREFIJO-%' AND AdapterCode='LGW-ORT-06' AND AdapterFamily='LGW-ORT' AND AdapterSystem='LGW'" 2>/dev/null | tr -d '[:space:]')"
verificar "Correlaciones del prefijo con código, familia y sistema (todas menos AJENO y VENENO; BASURA, CAIDO y LENTA quedan «en curso» tras la DLQ, D-027)" 25 "${FILAS:-0}"

# D-036: dos réplicas. La segunda espera SIN consumir (un solo miembro en el grupo); al morir la líder de golpe (kill -9, sin cerrar nada) SQL Server libera el
# candado, la segunda lo toma y consume. Tras una muerte brusca el reparto de particiones espera además la sesión del grupo de Kafka (45 s por omisión).
echo "8/8 Dos réplicas: la segunda espera y, al caer la líder, asume"
arrancar_host "$((PUERTO + 1))" "$LOG_B"
HOST_B_PID=$ULTIMO_PID
sleep 5
miembros() { docker exec "$XMS_CONTENEDOR_KAFKA" /opt/kafka/bin/kafka-consumer-groups.sh --bootstrap-server kafka:19092 --describe --group xms-lgw-ort-06 --members 2>/dev/null | grep -c '^xms-lgw-ort-06 ' || true; }
verificar "La líder tomó el candado" 1 "$(grep -ci 'tomó el candado de líder' "$LOG" || true)"
verificar "La segunda espera el candado de líder" 1 "$(grep -ci 'espera el candado de líder' "$LOG_B" || true)"
verificar "La segunda NO lo tomó mientras la líder vive" 0 "$(grep -ci 'tomó el candado de líder' "$LOG_B" || true)"
verificar "Un solo consumidor en el grupo xms-lgw-ort-06 con dos réplicas vivas" 1 "$(miembros)"
pkill -9 -P "$HOST_PID" 2>/dev/null || true   # `dotnet run` lanza la aplicación como proceso hijo: sin matarla, la líder seguiría viva
kill -9 "$HOST_PID" 2>/dev/null || true
HOST_PID=""
# Sin relevo no hay nada que verificar: vencer el tope FALLA (código 5).
esperar_hasta "${XMS_ESPERA_RELEVO_S:-90}" "que la segunda réplica tome el candado de líder" grep -qi 'tomó el candado de líder' "$LOG_B"
verificar "Al caer la líder la segunda tomó el candado" 1 "$(grep -ci 'tomó el candado de líder' "$LOG_B" || true)"
PREFIJO_B="${PREFIJO}B"
bash scripts/dev-infra/semillas/sembrar-lgw-ort06.sh "$PREFIJO_B" >/dev/null
esperar_hasta "${XMS_ESPERA_TESTIGO_S:-240}" "el acuse de $PREFIJO_B-NUEVA tras el relevo" hay_acuse "$PREFIJO_B-NUEVA"
verificar "La segunda consumió y acusó una orden nueva tras el relevo" 1 "$(leer_topic xms.entrega-orden-transporte.evento | grep -c "|$PREFIJO_B-NUEVA|" || true)"

echo
if [ "$FALLOS" -eq 0 ]; then echo "E2E de LGW-ORT-06: TODO en verde (contra el simulador)."; else echo "E2E de LGW-ORT-06: $FALLOS verificación(es) fallida(s). Log del host: $LOG"; exit 1; fi

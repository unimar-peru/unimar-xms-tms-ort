#!/usr/bin/env bash
# E2E LOCAL del adaptador de eco ECO-TST-00 (Incremento 1): dev-infra (Kafka + SQL Server) -> Migrator -> host de XMS -> semillas
# (todos los casos) -> verificación del rastro (acuses, DLQ y correlación). Sale con 0 solo si TODO coincide.
#
# Uso (desde la raíz): bash scripts/dev-infra/e2e-eco.sh [--conservar]    (--conservar deja la infraestructura arriba al terminar)
# Requisitos: Docker y el SDK de .NET 10. La clave de SQL Server sale de scripts/dev-infra/.env (la genera `dev-infra.sh up`).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
# shellcheck source=lib-esperas.sh
source scripts/dev-infra/lib-esperas.sh   # carga también lib-instancia.sh: contenedores y puertos de la instancia (D-054)
CONSERVAR=0; [ "${1:-}" = "--conservar" ] && CONSERVAR=1
PUERTO="$XMS_E2E_PUERTO"   # 5199 en la instancia predeterminada
PREFIJO="E2E$(date +%H%M%S)"
LOG="$(mktemp -t xms-e2e-host.XXXXXX)"
HOST_PID=""
FALLOS=0

limpiar() {
  [ -n "$HOST_PID" ] && kill "$HOST_PID" 2>/dev/null || true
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
echo "1/6 Infraestructura local (Kafka, SQL Server, observabilidad)"
LOG_UP="$(mktemp -t xms-e2e-up.XXXXXX)"
bash scripts/dev-infra/dev-infra.sh up >"$LOG_UP" 2>&1 || { echo "  ✘ dev-infra.sh up falló:" >&2; cat "$LOG_UP" >&2; exit 1; }
esperar_sql          # tope XMS_ESPERA_SQL_S (240 s); unhealthy o salida = falla en el acto (código 3)
esperar_kafka_init   # tope XMS_ESPERA_KAFKA_INIT_S (120 s); exige salida 0 (código 4)

echo "2/6 Esquema (Migrator)"
bash scripts/dev-infra/migrar-local.sh migrate

echo "3/6 Host de XMS con el eco encendido"
PASS="$(grep '^XMS_SQL_SA_PASSWORD=' scripts/dev-infra/.env | cut -d= -f2-)"
dotnet build src/apps/xms-api/Unimar.Xms.Presentation --nologo -v q >/dev/null
env "ConnectionStrings__Xms=$(xms_cadena_sql "$PASS")" \
    "Messaging__Kafka__BootstrapServers=$XMS_KAFKA_BOOTSTRAP" Messaging__Kafka__SecurityProtocol=Plaintext Messaging__Kafka__AllowPlaintext=true \
    Messaging__Kafka__RetryBaseDelay=00:00:00.100 Messaging__Kafka__RetryMaxDelay=00:00:00.500 \
    Messaging__Kafka__InfrastructureProbeLimit=4 Messaging__Kafka__InfrastructureCircuitBreakDuration=00:00:02 \
    Messaging__Outbox__PollInterval=00:00:00.300 "Xms__Adapters__ECO-TST-00__Enabled=true" \
    "Xms__Adapters__ECO-TST-00__CircuitBreaker__MinimumThroughput=2" "Xms__Adapters__ECO-TST-00__CircuitBreaker__SamplingDuration=00:00:01" \
    "Xms__Adapters__ECO-TST-00__CircuitBreaker__BreakDuration=00:00:01" \
    "Observability__Tracing__OtlpEndpoint=${XMS_OTLP_ENDPOINT:-}" \
    ASPNETCORE_ENVIRONMENT=Development "ASPNETCORE_URLS=http://127.0.0.1:${PUERTO}" \
    dotnet run --no-build --no-launch-profile --project src/apps/xms-api/Unimar.Xms.Presentation >"$LOG" 2>&1 &
HOST_PID=$!
esperar_http "http://127.0.0.1:${PUERTO}/health" "$HOST_PID" "$LOG" "El host de XMS"   # tope XMS_ESPERA_HTTP_S (90 s), código 5
sleep 5   # el grupo de consumo se asigna tras responder la salud

echo "4/6 Semillas: todos los casos"
bash scripts/dev-infra/semillas/sembrar-eco.sh "$PREFIJO"

echo "5/6 Esperando el testigo $PREFIJO-FIN"
hay_acuse() { leer_topic xms.entrega-orden-transporte.evento | grep -q "|$1|"; }
# Sin testigo no hay verificación válida: vencer el tope FALLA (código 5), no sigue a verificar con datos a medias.
esperar_hasta "${XMS_ESPERA_TESTIGO_S:-180}" "el acuse del testigo $PREFIJO-FIN" hay_acuse "$PREFIJO-FIN"

echo "6/6 Verificación"
ACUSES="$(leer_topic xms.entrega-orden-transporte.evento)"
DLQ="$(leer_topic dlq.xms-eco-tst-00)"
n() { printf '%s\n' "$1" | grep -c "|$PREFIJO-$2|" || true; }
verificar "NUEVA: un acuse" 1 "$(n "$ACUSES" NUEVA)"
verificar "DUPLICADA: un solo acuse (inbox)" 1 "$(n "$ACUSES" DUPLICADA)"
verificar "VERSION: un solo acuse (guardia de versión)" 1 "$(n "$ACUSES" VERSION)"
verificar "REENVIO: dos acuses" 2 "$(n "$ACUSES" REENVIO)"
verificar "ANULADA: dos acuses" 2 "$(n "$ACUSES" ANULADA)"
verificar "RECHAZO: un acuse rechazada" 1 "$(printf '%s\n' "$ACUSES" | grep "|$PREFIJO-RECHAZO|" | grep -c 'rechazada' || true)"
verificar "MODO: un acuse rechazada" 1 "$(printf '%s\n' "$ACUSES" | grep "|$PREFIJO-MODO|" | grep -c 'echo.mode.invalid' || true)"
verificar "AJENO: sin acuse ni DLQ" 0 "$(( $(n "$ACUSES" AJENO) + $(n "$DLQ" AJENO) ))"
verificar "VENENO: en la DLQ" 1 "$(n "$DLQ" VENENO)"
verificar "FALLO: en la DLQ tras los reintentos" 1 "$(n "$DLQ" FALLO)"
verificar "CAIDO: en la DLQ por infraestructura" 1 "$(n "$DLQ" CAIDO)"
verificar "FIN: el testigo tiene acuse" 1 "$(n "$ACUSES" FIN)"
verificar "Acuses con unimar.adapter.code ECO-TST-00" "$(printf '%s\n' "$ACUSES" | grep -c "|$PREFIJO-")" "$(printf '%s\n' "$ACUSES" | grep "|$PREFIJO-" | grep -c 'unimar.adapter.code:ECO-TST-00' || true)"
verificar "Acuses con el localizador adoptado de la entrada" "$(printf '%s\n' "$ACUSES" | grep -c "|$PREFIJO-")" "$(printf '%s\n' "$ACUSES" | grep "|$PREFIJO-" | grep -c 'unimar.transaction.id:TX-2026-SEMBRADA' || true)"

FILAS="$(docker exec "$XMS_CONTENEDOR_SQL" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$PASS" -d unimar_xms -h -1 -W \
  -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM xms_correlation.OrderCorrelations WHERE OrderId LIKE '$PREFIJO-%' AND AdapterCode='ECO-TST-00' AND AdapterFamily='ECO-TST' AND AdapterSystem='ECO'" 2>/dev/null | tr -d '[:space:]')"
verificar "Correlaciones del prefijo con código, familia y sistema (las 10 órdenes que entran: NUEVA, DUPLICADA, VERSION, REENVIO, ANULADA, RECHAZO, MODO, FALLO, CAIDO y FIN; FALLO y CAIDO quedan «Received» porque la fase 1 reserva antes de llamar, D-029)" 10 "${FILAS:-0}"

echo
if [ "$FALLOS" -eq 0 ]; then echo "E2E del eco: TODO en verde."; else echo "E2E del eco: $FALLOS verificación(es) fallida(s). Log del host: $LOG"; exit 1; fi

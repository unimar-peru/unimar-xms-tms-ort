#!/usr/bin/env bash
# Pruebas de lib-esperas.sh y de la detección previa de dev-infra.sh con un `docker` y un `curl` FALSOS en el PATH (D-053).
# No toca Docker, contenedores, volúmenes ni red: corre igual en CI sin Docker. Salida 0 solo si todo coincide.
# Uso (desde la raíz): bash scripts/dev-infra/pruebas/pruebas-esperas.sh   (o: bash scripts/verify-local.sh scripts)
set -uo pipefail
AQUI="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEV_INFRA="$(cd "$AQUI/.." && pwd)"
TMP="$(mktemp -d -t xms-pruebas-esperas.XXXXXX)"
trap 'rm -rf "$TMP"' EXIT
mkdir -p "$TMP/bin"
FALLOS=0
# Instancia predeterminada (nombres `xms-*`): nada heredado del pre-push que lanza la prueba ni del .env del desarrollador (D-054).
# shellcheck source=../lib-instancia.sh
source "$DEV_INFRA/lib-instancia.sh"
xms_instancia_limpiar_entorno
unset XMS_SQL_SA_PASSWORD
export XMS_DEV_INFRA_ENV_FILE="$TMP/sin-env"

# ── Shim: docker y curl falsos; el «estado del mundo» llega por variables FAKE_* ─────────────────────────────────────────────────────
cat >"$TMP/bin/docker" <<'SHIM'
#!/usr/bin/env bash
echo "docker $*" >>"${FAKE_LOG_LLAMADAS:-/dev/null}"
case "$1" in
  inspect)   # docker inspect -f <formato> <nombre>
    fmt="$3"; nombre="$4"
    case "$nombre" in
      xms-sqlserver)
        case "$fmt" in
          *Health*) printf '%s\n' "${FAKE_SQL_SALUD:-}" ;;
          *) [ "${FAKE_SQL_ESTADO:-ausente}" = ausente ] && exit 1; printf '%s\n' "$FAKE_SQL_ESTADO" ;;
        esac ;;
      xms-kafka-init)
        [ "${FAKE_KAFKA_ESTADO:-ausente}" = ausente ] && exit 1
        case "$fmt" in *ExitCode*) printf '%s\n' "${FAKE_KAFKA_SALIDA:-0}" ;; *) printf '%s\n' "$FAKE_KAFKA_ESTADO" ;; esac ;;
      *) exit 1 ;;
    esac ;;
  logs) case "$4" in xms-sqlserver) printf '%s\n' "${FAKE_SQL_LOGS:-}" ;; *) printf '%s\n' "${FAKE_KAFKA_LOGS:-}" ;; esac ;;
  volume) [ "${FAKE_VOLUMEN:-0}" = 1 ] || exit 1 ;;
  exec) printf '%s\n' "${FAKE_EXEC_SALIDA:-}"; exit "${FAKE_EXEC_RC:-0}" ;;
  compose) echo "COMPOSE_LLAMADO" >>"${FAKE_LOG_LLAMADAS:-/dev/null}"; exit 0 ;;
  ps) echo "NAMES STATUS" ;;
  *) exit 0 ;;
esac
SHIM
cat >"$TMP/bin/curl" <<'SHIM'
#!/usr/bin/env bash
[ "${FAKE_CURL_OK:-0}" = 1 ]
SHIM
chmod +x "$TMP/bin/docker" "$TMP/bin/curl"

# caso <descripción> <código esperado> <texto esperado en la salida|-> <comando...> : corre el comando en un bash limpio con el shim.
caso() {
  local desc="$1" esperado="$2" texto="$3" salida rc; shift 3
  salida="$(PATH="$TMP/bin:$PATH" XMS_ESPERA_PASO_S=1 "$@" 2>&1)"; rc=$?
  if [ "$rc" -eq "$esperado" ] && { [ "$texto" = - ] || printf '%s' "$salida" | grep -qF -- "$texto"; }; then
    echo "  [OK] $desc (código $rc)"
  else
    echo "  [X]  $desc: esperado código $esperado y «$texto»; hubo código $rc"; printf '%s\n' "$salida" | sed 's/^/        /'; FALLOS=$((FALLOS + 1))
  fi
}
lib() { bash -c 'set -euo pipefail; source "$1"; shift; "$@"' _ "$DEV_INFRA/lib-esperas.sh" "$@"; }

echo "esperar_sql"
export FAKE_SQL_LOGS="Login failed for user 'sa'. Reason: Password did not match that for the login provided."
FAKE_SQL_ESTADO=running FAKE_SQL_SALUD=unhealthy XMS_ESPERA_SQL_S=30 \
  caso "unhealthy + Login failed falla en el acto (no espera el tope) con el paso a seguir" 3 "dev-infra.sh reset" lib esperar_sql
FAKE_SQL_ESTADO=running FAKE_SQL_SALUD=unhealthy XMS_ESPERA_SQL_S=30 \
  caso "el mensaje trae el estado y el final del log" 3 "docker logs --tail 20 xms-sqlserver" lib esperar_sql
FAKE_SQL_ESTADO=running FAKE_SQL_SALUD=unhealthy FAKE_SQL_LOGS="otro error" \
  caso "unhealthy sin Login failed también falla (código 3) sin prometer el reset de clave" 3 "Paso a seguir: revisa los logs" lib esperar_sql
FAKE_SQL_ESTADO=exited FAKE_SQL_SALUD= FAKE_SQL_LOGS="boom" \
  caso "contenedor que salió falla en el acto" 3 "el contenedor salió" lib esperar_sql
FAKE_SQL_ESTADO=running FAKE_SQL_SALUD=starting XMS_ESPERA_SQL_S=2 FAKE_SQL_LOGS="arrancando" \
  caso "starting eterno corta por tope" 3 "tope de 2 s agotado" lib esperar_sql
FAKE_SQL_ESTADO=running FAKE_SQL_SALUD=healthy \
  caso "sano pasa" 0 - lib esperar_sql

echo "esperar_kafka_init"
FAKE_KAFKA_ESTADO=exited FAKE_KAFKA_SALIDA=1 FAKE_KAFKA_LOGS="topic creation failed" \
  caso "kafka-init con salida 1 falla con código 4 y muestra su log" 4 "topic creation failed" lib esperar_kafka_init
FAKE_KAFKA_ESTADO=running XMS_ESPERA_KAFKA_INIT_S=2 FAKE_KAFKA_LOGS="creando" \
  caso "kafka-init que no termina corta por tope (4)" 4 "no terminó en 2 s" lib esperar_kafka_init
FAKE_KAFKA_ESTADO=exited FAKE_KAFKA_SALIDA=0 \
  caso "kafka-init con salida 0 pasa" 0 - lib esperar_kafka_init

echo "esperar_http y esperar_hasta"
echo "x" >"$TMP/host.log"
sleep 60 & VIVO=$!
XMS_ESPERA_HTTP_S=2 FAKE_CURL_OK=0 \
  caso "/health sin respuesta corta por tope (5)" 5 "no respondió" lib esperar_http http://127.0.0.1:1/health "$VIVO" "$TMP/host.log" "El host"
XMS_ESPERA_HTTP_S=30 FAKE_CURL_OK=1 \
  caso "/health que responde pasa" 0 - lib esperar_http http://127.0.0.1:1/health "$VIVO" "$TMP/host.log" "El host"
kill "$VIVO" 2>/dev/null; wait "$VIVO" 2>/dev/null
XMS_ESPERA_HTTP_S=30 FAKE_CURL_OK=0 \
  caso "proceso muerto falla en el acto (5)" 5 "no arrancó" lib esperar_http http://127.0.0.1:1/health "$VIVO" "$TMP/host.log" "El host"
caso "esperar_hasta vence con código 5 y mensaje (testigo que no llega)" 5 "Venció el tope de 2 s esperando" lib esperar_hasta 2 "el testigo FIN" false
caso "esperar_hasta pasa si la condición se cumple" 0 - lib esperar_hasta 2 "algo" true

echo "con_tope (watchdog global)"
caso "un comando que pasa del tope devuelve 124" 124 - lib con_tope 1 sleep 30
caso "un comando sano devuelve su código (0)" 0 - lib con_tope 5 true
caso "un comando que falla devuelve su código (7), no 124" 7 - lib con_tope 5 bash -c 'exit 7'
caso "un comando que tarda (1 s) pero no pasa el tope devuelve 0, no 124" 0 - lib con_tope 10 sleep 1
caso "un comando lento que falla devuelve su código (7), no 124" 7 - lib con_tope 10 bash -c 'sleep 1; exit 7'

echo "dev-infra.sh up: detección previa (nunca borra, nunca llama a compose si aborta)"
SIMULA="$TMP/dev-infra"; mkdir -p "$SIMULA"; cp "$DEV_INFRA/dev-infra.sh" "$DEV_INFRA/lib-esperas.sh" "$DEV_INFRA/lib-instancia.sh" "$DEV_INFRA/docker-compose.yml" "$SIMULA/"
up() { bash "$SIMULA/dev-infra.sh" up; }
rm -f "$SIMULA/.env"; : >"$TMP/llamadas.log"
FAKE_VOLUMEN=1 FAKE_LOG_LLAMADAS="$TMP/llamadas.log" \
  caso "volumen existente sin clave en .env aborta con la instrucción de reset" 3 "dev-infra.sh reset" up
if [ ! -e "$SIMULA/.env" ] && ! grep -q 'COMPOSE_LLAMADO\|down' "$TMP/llamadas.log"; then echo "  [OK] no generó .env, no llamó a compose ni borró nada"; else echo "  [X]  tocó .env o compose"; FALLOS=$((FALLOS + 1)); fi
echo 'XMS_SQL_SA_PASSWORD=Xms-prueba-aA1!' >"$SIMULA/.env"
FAKE_SQL_ESTADO=running FAKE_EXEC_RC=1 FAKE_EXEC_SALIDA="Login failed for user 'sa'." \
  caso "SQL en marcha y la clave del .env no abre sesión aborta con el reset" 3 "no abre sesión" up
FAKE_SQL_ESTADO=running FAKE_EXEC_RC=0 FAKE_LOG_LLAMADAS="$TMP/llamadas.log" \
  caso "SQL en marcha y la clave abre sesión: sigue y levanta" 0 "Listo:" up
rm -f "$SIMULA/.env"
caso "primera vez sin nada previo: genera .env y levanta" 0 "Listo:" up
[ -s "$SIMULA/.env" ] && echo "  [OK] .env generado" || { echo "  [X]  .env no se generó"; FALLOS=$((FALLOS + 1)); }

echo
if [ "$FALLOS" -eq 0 ]; then echo "Pruebas de esperas: TODO en verde."; else echo "Pruebas de esperas: $FALLOS fallida(s)."; exit 1; fi

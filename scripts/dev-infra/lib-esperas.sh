#!/usr/bin/env bash
# Esperas con tope del dev-infra de XMS (D-053). Se carga con `source` (dev-infra.sh, migrar-local.sh, los E2E y el simulador): no se ejecuta.
# Nunca se espera sin tope ni en silencio (SD-05, S-23): al vencer o al detectar el fallo, cada función dice QUÉ pasó, muestra la evidencia
# y el paso a seguir, y devuelve un código propio. Con `set -e` el llamador sale con ese código.
#   3  SQL Server no llegó a «healthy» (unhealthy, salió o vencieron XMS_ESPERA_SQL_S)
#   4  <prefijo>-kafka-init no terminó con éxito (salió distinto de 0 o venció XMS_ESPERA_KAFKA_INIT_S)
#   5  un servicio HTTP no respondió (murió su proceso o venció XMS_ESPERA_HTTP_S) o una espera de resultado venció
# Topes (segundos) y paso, configurables por entorno: XMS_ESPERA_SQL_S=240 · XMS_ESPERA_KAFKA_INIT_S=120 · XMS_ESPERA_HTTP_S=90 · XMS_ESPERA_PASO_S=2
# Los nombres de contenedor y volumen son los de la instancia (lib-instancia.sh, D-054): `xms-*` sin XMS_DEV_INFRA_ID.
# shellcheck source=lib-instancia.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib-instancia.sh"
xms_instancia_resolver || return $?

_espera_paso() { sleep "${XMS_ESPERA_PASO_S:-2}"; }

# La clave de `sa` del volumen no coincide con la de scripts/dev-infra/.env: SQL Server la fija al inicializar el volumen.
_aviso_reset() {
  local p; p="$(xms_prefijo_comando)"
  echo "  La clave SA guardada en el volumen de SQL Server NO es la de scripts/dev-infra/.env (el volumen $XMS_VOLUMEN_SQL" >&2
  echo "  se creó con otra clave, p. ej. desde otro worktree que usa la misma instancia, y es compartido)." >&2
  echo "  Paso a seguir (borra los datos locales de TODA la infraestructura de la instancia ${XMS_DEV_INFRA_ID:-predeterminada}, no se hace solo):" >&2
  echo "    ${p}bash scripts/dev-infra/dev-infra.sh reset && ${p}bash scripts/dev-infra/dev-infra.sh up" >&2
  echo "  O aísla este worktree con su propia instancia: XMS_DEV_INFRA_ID=<id> (ver scripts/dev-infra/README.md)." >&2
}

_fallo_sql() { # _fallo_sql <motivo> <estado> <salud>
  local logs; logs="$(docker logs --tail 20 "$XMS_CONTENEDOR_SQL" 2>&1 || true)"
  echo "  ✘ SQL Server no está sano: $1 (estado=$2, salud=${3:-sin healthcheck})." >&2
  echo "  --- docker logs --tail 20 $XMS_CONTENEDOR_SQL ---" >&2
  printf '%s\n' "$logs" >&2
  echo "  -------------------------------------------" >&2
  if printf '%s' "$logs" | grep -q "Login failed for user 'sa'"; then _aviso_reset
  else echo "  Paso a seguir: revisa los logs de arriba y '$(xms_prefijo_comando)bash scripts/dev-infra/dev-infra.sh status'; si persiste, 'dev-infra.sh reset'." >&2; fi
  return 3
}

esperar_sql() {
  local tope="${XMS_ESPERA_SQL_S:-240}" inicio="$SECONDS" estado salud
  while :; do
    estado="$(docker inspect -f '{{.State.Status}}' "$XMS_CONTENEDOR_SQL" 2>/dev/null)" || estado="ausente"
    salud="$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{end}}' "$XMS_CONTENEDOR_SQL" 2>/dev/null)" || salud=""
    [ "$salud" = "healthy" ] && return 0
    [ "$salud" = "unhealthy" ] && { _fallo_sql "el healthcheck reporta unhealthy" "$estado" "$salud"; return 3; }
    case "$estado" in exited|dead) _fallo_sql "el contenedor salió" "$estado" "$salud"; return 3 ;; esac
    [ $((SECONDS - inicio)) -ge "$tope" ] && { _fallo_sql "tope de ${tope} s agotado" "$estado" "$salud"; return 3; }
    _espera_paso
  done
}

esperar_kafka_init() {
  local tope="${XMS_ESPERA_KAFKA_INIT_S:-120}" inicio="$SECONDS" estado codigo
  while :; do
    estado="$(docker inspect -f '{{.State.Status}}' "$XMS_CONTENEDOR_KAFKA_INIT" 2>/dev/null)" || estado="ausente"
    if [ "$estado" = "exited" ]; then
      codigo="$(docker inspect -f '{{.State.ExitCode}}' "$XMS_CONTENEDOR_KAFKA_INIT" 2>/dev/null)" || codigo="?"
      [ "$codigo" = "0" ] && return 0
      echo "  ✘ $XMS_CONTENEDOR_KAFKA_INIT salió con código $codigo (los topics no se crearon)." >&2
      docker logs --tail 30 "$XMS_CONTENEDOR_KAFKA_INIT" >&2 2>&1 || true
      echo "  Paso a seguir: revisa los logs y repite '$(xms_prefijo_comando)bash scripts/dev-infra/dev-infra.sh up'." >&2
      return 4
    fi
    if [ $((SECONDS - inicio)) -ge "$tope" ]; then
      echo "  ✘ $XMS_CONTENEDOR_KAFKA_INIT no terminó en ${tope} s (estado=$estado)." >&2
      docker logs --tail 30 "$XMS_CONTENEDOR_KAFKA_INIT" >&2 2>&1 || true
      return 4
    fi
    _espera_paso
  done
}

# esperar_http <url> <pid> <log> [nombre]: espera un 2xx; si el proceso muere o vence el tope, muestra el final del log.
esperar_http() {
  local url="$1" pid="$2" log="$3" nombre="${4:-el servicio}" tope="${XMS_ESPERA_HTTP_S:-90}" inicio="$SECONDS"
  until curl -fs --max-time 3 "$url" >/dev/null 2>&1; do
    if ! kill -0 "$pid" 2>/dev/null; then
      echo "  ✘ $nombre no arrancó (el proceso $pid murió). Final de $log:" >&2; tail -30 "$log" >&2 || true; return 5
    fi
    if [ $((SECONDS - inicio)) -ge "$tope" ]; then
      echo "  ✘ $nombre no respondió en $url tras ${tope} s. Final de $log:" >&2; tail -30 "$log" >&2 || true; return 5
    fi
    _espera_paso
  done
}

# esperar_hasta <tope_s> <descripción> <comando...>: espera a que el comando salga con 0; si vence, falla con 5 (no sigue en silencio).
esperar_hasta() {
  local tope="$1" que="$2" inicio="$SECONDS"; shift 2
  until "$@"; do
    [ $((SECONDS - inicio)) -ge "$tope" ] && { echo "  ✘ Venció el tope de ${tope} s esperando: $que." >&2; return 5; }
    _espera_paso
  done
}

# ── Tope global de un comando (watchdog portable: macOS no trae `timeout`) ────────────────────────────────────────────────────────
_descendientes() { local h; for h in $(pgrep -P "$1" 2>/dev/null); do _descendientes "$h"; echo "$h"; done; }

# con_tope <segundos> <comando...>: ejecuta el comando; si pasa el tope, mata su árbol de procesos y devuelve 124 (como `timeout`).
# Si no, devuelve el código del comando. Solo bash y pgrep: sirve igual en macOS y en Linux.
con_tope() {
  local tope="$1" marca pid vig rc; shift
  marca="$(mktemp -t xms-tope.XXXXXX)"; rm -f "$marca"
  "$@" & pid=$!
  (
    # `|| exit 0`: si el comando termina antes, el padre mata este `sleep`; sin la salida, el vigilante seguiría a la línea
    # siguiente y dejaría la marca de «tiempo agotado» sobre un comando que ya terminó (falso 124).
    sleep "$tope" || exit 0
    : >"$marca"
    for h in $(_descendientes "$pid"); do kill -TERM "$h" 2>/dev/null; done
    kill -TERM "$pid" 2>/dev/null; sleep 5; kill -KILL "$pid" 2>/dev/null
  ) >/dev/null 2>&1 &
  vig=$!
  wait "$pid" && rc=0 || rc=$?
  # Primero el vigilante y después su `sleep`, para que no llegue a escribir la marca.
  { kill "$vig" || true; pkill -P "$vig" || true; wait "$vig" || true; } 2>/dev/null
  if [ -e "$marca" ]; then rm -f "$marca"; return 124; fi
  return "$rc"
}

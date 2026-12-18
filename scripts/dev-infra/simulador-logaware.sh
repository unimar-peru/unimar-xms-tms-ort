#!/usr/bin/env bash
# Simulador de LOGAWARE (D-005, Incremento 2) como proceso local, con el contrato real (Swagger de /test-api): LO-01 por PUT en
# <url>/lms-mobile/api/LoginWebAPI (token JWT con exp, compañía UNITST) y, bajo <url>/test-api, CLI-01, PRO-01 y ORT-06 (orden plana
# validada contra el esquema del Swagger), con éxito, rechazo de negocio, orden planificada, 401, 5xx, 429 con Retry-After, tiempo
# agotado, respuesta tardía, aceptación con o sin número (Simulator__OrtNumberInReply) y bloqueo tras 3 inicios de sesión fallidos.
# Anota la hora real de cada llamada que recibe (`status` trae arrivals y rateLimited): sirve para medir el límite de llamadas (D-033).
# El escenario de cada orden lo elige su erpCodigo (SIM-<ESCENARIO>-xxxxxxxx; ver scripts/dev-infra/semillas/README.md).
#
# Uso (desde la raíz): bash scripts/dev-infra/simulador-logaware.sh up|down|status|reset|expirar
#   LGW_SIM_PORT          puerto (por omisión el de la instancia, lib-instancia.sh: 18080 sin XMS_DEV_INFRA_ID)
#   Simulator__TokenLifetime   vigencia del token (por omisión 00:30:00; usa 00:00:30 para ver la re-autenticación)
#   Simulator__AuthFailure     Http401 (por omisión) o TextOnly
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
# shellcheck source=lib-esperas.sh
source scripts/dev-infra/lib-esperas.sh   # carga también lib-instancia.sh: puerto, PID y log son los de la instancia (D-054)
URL="$XMS_SIM_URL"
PIDFILE="$XMS_SIM_PIDFILE"
LOG_SIM="$XMS_SIM_LOG"

case "${1:-status}" in
  up)
    if [ -f "$PIDFILE" ] && kill -0 "$(cat "$PIDFILE")" 2>/dev/null; then echo "Ya está en marcha ($URL)."; exit 0; fi
    dotnet build src/apps/xms-api/Unimar.Xms.Simulators.Logaware --nologo -v q >/dev/null
    LGW_SIM_URL="$URL" nohup dotnet run --no-build --no-launch-profile --project src/apps/xms-api/Unimar.Xms.Simulators.Logaware \
      >"$LOG_SIM" 2>&1 &
    echo $! >"$PIDFILE"
    esperar_http "$URL/health" "$(cat "$PIDFILE")" "$LOG_SIM" "El simulador"
    echo "Simulador de LOGAWARE en $URL: APIs en $URL/test-api y LO-01 en $URL/lms-mobile/api/LoginWebAPI (usuario y clave «simulador», compañía UNITST)."
    ;;
  down)
    if [ -f "$PIDFILE" ]; then kill "$(cat "$PIDFILE")" 2>/dev/null || true; rm -f "$PIDFILE"; fi
    echo "Simulador detenido."
    ;;
  status) curl -fs "$URL/sim/state" || { echo "El simulador no responde en $URL."; exit 1; }; echo ;;
  reset) curl -fs -X POST "$URL/sim/reset" && echo "Simulador en estado inicial (también desbloquea la cuenta)." ;;
  expirar) curl -fs -X POST "$URL/sim/expire-tokens" && echo "Tokens vencidos del lado del servidor (simula el vencimiento de 30 minutos)." ;;
  *) echo "uso: $0 up|down|status|reset|expirar" >&2; exit 2 ;;
esac

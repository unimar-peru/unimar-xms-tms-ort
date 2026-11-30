#!/usr/bin/env bash
# Instancia del dev-infra de XMS (D-054, G-030): ÚNICO punto que calcula el proyecto Compose, los nombres de contenedor y volumen,
# los puertos del host y lo que de ellos se deriva (bootstrap de Kafka, cadena de SQL Server, endpoint OTLP, URL del simulador).
# Se carga con `source` y después se llama a `xms_instancia_resolver`: no se ejecuta. Compatible con bash 3.2 (macOS).
#
# XMS_DEV_INFRA_ID (opcional, [a-z0-9]{1,12}):
#   sin definir o vacío -> la instancia PREDETERMINADA de siempre: proyecto `xms-dev`, contenedores `xms-*`, volumen
#                          `xms-dev_xms-sqlserver-data` y los puertos de hoy (9092, 1433, 4317/4318, 3100, 3200, 9090, 3000;
#                          host del E2E 5199 y 5200; simulador 18080). Quien no la define no nota nada.
#   con valor `<id>`    -> proyecto `xms-dev-<id>`, contenedores `xms-<id>-*`, volúmenes dentro de su proyecto
#                          (`xms-dev-<id>_xms-sqlserver-data`) y puertos en un bloque propio (fórmula abajo).
# Precedencia del id: entorno (también definido y vacío, que fuerza la predeterminada) > `scripts/dev-infra/.env` >
# derivado del worktree (solo con `--derivar <raíz>`, lo usa verify-local.sh) > predeterminada.
#
# Fórmula del bloque (determinista, sin estado): ranura = cksum(id) mod 400; base = 21000 + 20 × ranura.
#   +0 Kafka · +1 SQL Server · +2 OTLP gRPC · +3 OTLP HTTP · +4 Loki · +5 Tempo · +6 Prometheus · +7 Grafana
#   +8 host de XMS del E2E (+9 su segunda réplica, PUERTO+1) · +10 simulador de LOGAWARE · +11 a +19 libres.
# Todo bloque cae en [21000, 28999]: fuera de los puertos de la suite en local (unilog, UMS: ver README) y por debajo de los
# rangos efímeros de Linux (32768+) y macOS (49152+). Dos ids distintos comparten ranura con probabilidad 1/400: el E2E lo
# detecta (puerto ocupado) y se cambia el id. Un puerto explícito (XMS_*_PORT, XMS_E2E_PUERTO, LGW_SIM_PORT) siempre manda.

XMS_DEV_INFRA_RANURAS=400
XMS_DEV_INFRA_BASE=21000
XMS_DEV_INFRA_TAMANO_BLOQUE=20

# Las variables de puerto, en orden de desplazamiento dentro del bloque, con su valor predeterminado (instancia sin id).
_XMS_PUERTOS="XMS_KAFKA_PORT:9092 XMS_SQL_PORT:1433 XMS_OTLP_GRPC_PORT:4317 XMS_OTLP_HTTP_PORT:4318 XMS_LOKI_PORT:3100
XMS_TEMPO_PORT:3200 XMS_PROMETHEUS_PORT:9090 XMS_GRAFANA_PORT:3000 XMS_E2E_PUERTO:5199 LGW_SIM_PORT:18080"
# Desplazamiento de cada variable (la segunda réplica del E2E, +9, es XMS_E2E_PUERTO + 1 y no tiene variable propia).
_xms_desplazamiento() {
  case "$1" in
    XMS_KAFKA_PORT) echo 0 ;; XMS_SQL_PORT) echo 1 ;; XMS_OTLP_GRPC_PORT) echo 2 ;; XMS_OTLP_HTTP_PORT) echo 3 ;;
    XMS_LOKI_PORT) echo 4 ;; XMS_TEMPO_PORT) echo 5 ;; XMS_PROMETHEUS_PORT) echo 6 ;; XMS_GRAFANA_PORT) echo 7 ;;
    XMS_E2E_PUERTO) echo 8 ;; LGW_SIM_PORT) echo 10 ;; *) return 1 ;;
  esac
}

_XMS_DEV_INFRA_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# xms_id_valido <id>: 0 si cumple [a-z0-9]{1,12}.
xms_id_valido() { [[ "$1" =~ ^[a-z0-9]{1,12}$ ]]; }

# xms_ranura <id>: ranura del bloque, cksum (CRC POSIX, mismo valor en macOS y Linux) módulo 400.
xms_ranura() { local crc; crc="$(printf '%s' "$1" | cksum | awk '{print $1}')"; echo $((crc % XMS_DEV_INFRA_RANURAS)); }

# xms_base_bloque <ranura>: primer puerto del bloque.
xms_base_bloque() { echo $((XMS_DEV_INFRA_BASE + XMS_DEV_INFRA_TAMANO_BLOQUE * $1)); }

# xms_id_de_worktree <raíz>: imprime el id derivado si <raíz> es un worktree SECUNDARIO de git; nada si es el checkout principal
# (o no es un repositorio). El id es `wt` + el cksum de la ruta absoluta del worktree: estable y distinto por worktree.
xms_id_de_worktree() {
  local raiz="$1" dir comun
  dir="$(cd "$raiz" && git rev-parse --absolute-git-dir 2>/dev/null)" || return 0
  comun="$(cd "$raiz" && git rev-parse --git-common-dir 2>/dev/null)" || return 0
  comun="$(cd "$raiz" && cd "$comun" && pwd -P)" || return 0
  dir="$(cd "$dir" && pwd -P)" || return 0
  [ "$dir" = "$comun" ] && return 0   # checkout principal: conserva la instancia predeterminada
  printf 'wt%s\n' "$(cd "$raiz" && pwd -P | tr -d '\n' | cksum | awk '{print $1}')"
}

# _xms_de_env_file <clave>: valor de la clave en scripts/dev-infra/.env (o XMS_DEV_INFRA_ENV_FILE); código 1 si no está.
_xms_de_env_file() {
  local archivo="${XMS_DEV_INFRA_ENV_FILE:-$_XMS_DEV_INFRA_DIR/.env}" linea
  linea="$(grep -s "^$1=" "$archivo" | tail -1)" || return 1
  [ -n "$linea" ] || return 1
  printf '%s\n' "${linea#*=}"
}

# xms_instancia_resolver [--derivar <raíz>]: fija y EXPORTA la instancia. Código 2 con mensaje si el id no es válido.
# Exporta: XMS_DEV_INFRA_ID, XMS_DEV_INFRA_ORIGEN, XMS_DEV_PROYECTO, XMS_DEV_PREFIJO, XMS_CONTENEDOR_{KAFKA,KAFKA_INIT,SQL},
# XMS_VOLUMEN_SQL, las diez variables de puerto, XMS_KAFKA_BOOTSTRAP, XMS_OTLP_GRPC_URL, XMS_SIM_URL, XMS_SIM_PIDFILE, XMS_SIM_LOG.
# Volver a resolver (cada script hijo lo hace al cargar la biblioteca) da lo mismo: se conserva el origen de la primera resolución
# (XMS_DEV_INFRA_RESUELTO) y un puerto que la biblioteca calculó (XMS_DEV_INFRA_CALCULADOS) no cuenta como explícito.
xms_instancia_resolver() {
  local derivar_de="" id origen valor par var defecto actual base="" calculados=""
  [ "${1:-}" = "--derivar" ] && derivar_de="${2:-}"
  if [ -n "${XMS_DEV_INFRA_ID+x}" ] && [ -n "${XMS_DEV_INFRA_RESUELTO+x}" ] && [ "$XMS_DEV_INFRA_ID" = "$XMS_DEV_INFRA_RESUELTO" ] \
     && [ -n "${XMS_DEV_INFRA_ORIGEN:-}" ]; then
    id="$XMS_DEV_INFRA_ID"; origen="$XMS_DEV_INFRA_ORIGEN"   # ya resuelta (p. ej. por verify-local.sh): mismo id, mismo origen
  elif [ -n "${XMS_DEV_INFRA_ID+x}" ]; then
    id="$XMS_DEV_INFRA_ID"; origen="entorno"
  elif valor="$(_xms_de_env_file XMS_DEV_INFRA_ID)"; then
    id="$valor"; origen="scripts/dev-infra/.env"
  elif [ -n "$derivar_de" ] && id="$(xms_id_de_worktree "$derivar_de")" && [ -n "$id" ]; then
    origen="derivado del worktree $(cd "$derivar_de" && pwd -P)"
  else
    id=""; origen="predeterminada"
  fi
  if [ -n "$id" ] && ! xms_id_valido "$id"; then
    echo "  ✘ XMS_DEV_INFRA_ID='$id' ($origen) no es válido: usa de 1 a 12 caracteres [a-z0-9] (p. ej. wt2), o déjalo sin definir" >&2
    echo "    para la instancia predeterminada (proyecto xms-dev)." >&2
    return 2
  fi
  [ -z "$id" ] && [ "${origen%% *}" != "predeterminada" ] && origen="predeterminada ($origen: vacío)"
  export XMS_DEV_INFRA_ID="$id" XMS_DEV_INFRA_ORIGEN="$origen" XMS_DEV_INFRA_RESUELTO="$id"
  if [ -z "$id" ]; then
    export XMS_DEV_PROYECTO="xms-dev" XMS_DEV_PREFIJO="xms"
  else
    export XMS_DEV_PROYECTO="xms-dev-$id" XMS_DEV_PREFIJO="xms-$id"
    base="$(xms_base_bloque "$(xms_ranura "$id")")"
  fi
  export XMS_CONTENEDOR_KAFKA="$XMS_DEV_PREFIJO-kafka" XMS_CONTENEDOR_KAFKA_INIT="$XMS_DEV_PREFIJO-kafka-init" \
         XMS_CONTENEDOR_SQL="$XMS_DEV_PREFIJO-sqlserver" XMS_VOLUMEN_SQL="${XMS_DEV_PROYECTO}_xms-sqlserver-data"
  # Puertos: entorno > .env > bloque de la instancia (con id) > predeterminado (sin id).
  for par in $_XMS_PUERTOS; do
    var="${par%%:*}"; defecto="${par#*:}"; actual="${!var:-}"
    case " ${XMS_DEV_INFRA_CALCULADOS:-} " in *" $var=$actual "*) actual="" ;; esac   # lo calculó una resolución anterior
    if [ -n "$actual" ]; then valor="$actual"
    else
      if valor="$(_xms_de_env_file "$var")" && [ -n "$valor" ]; then :
      elif [ -n "$base" ]; then valor=$((base + $(_xms_desplazamiento "$var")))
      else valor="$defecto"; fi
      calculados="$calculados $var=$valor"
    fi
    export "$var=$valor"
  done
  export XMS_DEV_INFRA_CALCULADOS="$calculados"
  export XMS_KAFKA_BOOTSTRAP="localhost:$XMS_KAFKA_PORT" XMS_OTLP_GRPC_URL="http://localhost:$XMS_OTLP_GRPC_PORT" \
         XMS_SIM_URL="http://127.0.0.1:$LGW_SIM_PORT" \
         XMS_SIM_PIDFILE="${TMPDIR:-/tmp}/$XMS_DEV_PREFIJO-simulador-logaware.pid" \
         XMS_SIM_LOG="${TMPDIR:-/tmp}/$XMS_DEV_PREFIJO-simulador-logaware.log"
}

# xms_instancia_limpiar_entorno: olvida toda variable de instancia heredada (ids, nombres y puertos). Lo usan las pruebas, que no deben
# heredar la instancia del pre-push que las lanza.
xms_instancia_limpiar_entorno() {
  local par
  unset XMS_DEV_INFRA_ID XMS_DEV_INFRA_ORIGEN XMS_DEV_INFRA_RESUELTO XMS_DEV_INFRA_CALCULADOS XMS_DEV_PROYECTO XMS_DEV_PREFIJO XMS_CONTENEDOR_KAFKA XMS_CONTENEDOR_KAFKA_INIT \
        XMS_CONTENEDOR_SQL XMS_VOLUMEN_SQL XMS_KAFKA_BOOTSTRAP XMS_OTLP_GRPC_URL XMS_SIM_URL XMS_SIM_PIDFILE XMS_SIM_LOG
  for par in $_XMS_PUERTOS; do unset "${par%%:*}"; done
}

# xms_cadena_sql <clave>: cadena de conexión de XMS contra el SQL Server de la instancia.
xms_cadena_sql() { printf 'Server=localhost,%s;Database=unimar_xms;User Id=sa;Password=%s;TrustServerCertificate=true' "$XMS_SQL_PORT" "$1"; }

# xms_prefijo_comando: lo que hay que anteponer a un comando para repetirlo sobre esta misma instancia (vacío en la predeterminada).
xms_prefijo_comando() { [ -n "${XMS_DEV_INFRA_ID:-}" ] && printf 'XMS_DEV_INFRA_ID=%s ' "$XMS_DEV_INFRA_ID"; return 0; }

# xms_instancia_resumen: qué instancia y qué puertos se usan (observabilidad: quien lee el log sabe dónde corrió).
xms_instancia_resumen() {
  printf 'Instancia dev-infra: %s (origen: %s) · proyecto %s · contenedores %s-*\n' \
    "${XMS_DEV_INFRA_ID:-predeterminada}" "$XMS_DEV_INFRA_ORIGEN" "$XMS_DEV_PROYECTO" "$XMS_DEV_PREFIJO"
  printf '  Puertos: Kafka %s · SQL Server %s · OTLP %s/%s · Loki %s · Tempo %s · Prometheus %s · Grafana %s · host E2E %s (+1) · simulador %s\n' \
    "$XMS_KAFKA_PORT" "$XMS_SQL_PORT" "$XMS_OTLP_GRPC_PORT" "$XMS_OTLP_HTTP_PORT" "$XMS_LOKI_PORT" "$XMS_TEMPO_PORT" \
    "$XMS_PROMETHEUS_PORT" "$XMS_GRAFANA_PORT" "$XMS_E2E_PUERTO" "$LGW_SIM_PORT"
}

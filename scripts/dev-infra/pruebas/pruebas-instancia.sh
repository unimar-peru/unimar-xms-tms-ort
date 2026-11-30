#!/usr/bin/env bash
# Pruebas de lib-instancia.sh (D-054, G-030): instancia del dev-infra por XMS_DEV_INFRA_ID. Sin Docker: un `docker` y un `dotnet`
# FALSOS en el PATH para los scripts, y el `docker compose config` REAL, que solo interpola y valida el archivo (no arranca nada, no
# toca contenedores ni volúmenes). Salida 0 solo si todo coincide.
# Uso (desde la raíz): bash scripts/dev-infra/pruebas/pruebas-instancia.sh   (o: bash scripts/verify-local.sh scripts)
set -uo pipefail
AQUI="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEV_INFRA="$(cd "$AQUI/.." && pwd)"
RAIZ="$(cd "$DEV_INFRA/../.." && pwd)"
TMP="$(mktemp -d -t xms-pruebas-instancia.XXXXXX)"
TMP="$(cd "$TMP" && pwd -P)"
VIVOS=()
trap 'for p in ${VIVOS[@]+"${VIVOS[@]}"}; do kill "$p" 2>/dev/null; done; rm -rf "$TMP"' EXIT
mkdir -p "$TMP/bin" "$TMP/simtmp"
FALLOS=0
# Nada heredado: ni la instancia del pre-push que lanza la prueba ni el GIT_DIR de un hook.
unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_COMMON_DIR

ok() { echo "  [OK] $1"; }
mal() { echo "  [X]  $1"; FALLOS=$((FALLOS + 1)); }
igual() { # igual <descripción> <esperado> <real>
  if [ "$2" = "$3" ]; then ok "$1 ($3)"; else mal "$1: esperado «$2», hubo «$3»"; fi
}
contiene() { # contiene <descripción> <texto> <salida>
  if printf '%s' "$3" | grep -qF -- "$2"; then ok "$1"; else mal "$1: falta «$2» en:"; printf '%s\n' "$3" | sed 's/^/        /'; fi
}

# inst [VAR=valor ...] -- '<bash tras cargar lib-instancia.sh>': entorno limpio (env -i), sin .env del desarrollador.
inst() {
  local asig=()
  while [ "$1" != "--" ]; do asig+=("$1"); shift; done; shift
  env -i PATH="$PATH" HOME="$HOME" TMPDIR="$TMP/simtmp" XMS_DEV_INFRA_ENV_FILE="$TMP/sin-env" ${asig[@]+"${asig[@]}"} \
    bash -c 'source "$0" && '"$1" "$DEV_INFRA/lib-instancia.sh" 2>&1
}
# La fórmula, escrita aparte de la biblioteca: si alguien la cambia en un solo lado, estas pruebas lo delatan.
base_esperada() { local crc; crc="$(printf '%s' "$1" | cksum | awk '{print $1}')"; echo $((21000 + 20 * (crc % 400))); }
VARS='$XMS_DEV_PROYECTO|$XMS_DEV_PREFIJO|$XMS_CONTENEDOR_SQL|$XMS_CONTENEDOR_KAFKA|$XMS_CONTENEDOR_KAFKA_INIT|$XMS_VOLUMEN_SQL'
PUERTOS='$XMS_KAFKA_PORT $XMS_SQL_PORT $XMS_OTLP_GRPC_PORT $XMS_OTLP_HTTP_PORT $XMS_LOKI_PORT $XMS_TEMPO_PORT $XMS_PROMETHEUS_PORT $XMS_GRAFANA_PORT $XMS_E2E_PUERTO $LGW_SIM_PORT'

echo "Sin XMS_DEV_INFRA_ID: todo como hoy"
igual "proyecto, prefijo, contenedores y volumen de siempre" \
  "xms-dev|xms|xms-sqlserver|xms-kafka|xms-kafka-init|xms-dev_xms-sqlserver-data" "$(inst -- "xms_instancia_resolver && echo \"$VARS\"")"
igual "puertos de siempre (Kafka, SQL, OTLP, Loki, Tempo, Prometheus, Grafana, host E2E, simulador)" \
  "9092 1433 4317 4318 3100 3200 9090 3000 5199 18080" "$(inst -- "xms_instancia_resolver && echo \"$PUERTOS\"")"
igual "bootstrap, OTLP, simulador y PID del simulador de siempre" \
  "localhost:9092|http://localhost:4317|http://127.0.0.1:18080|$TMP/simtmp/xms-simulador-logaware.pid" \
  "$(inst -- 'xms_instancia_resolver && echo "$XMS_KAFKA_BOOTSTRAP|$XMS_OTLP_GRPC_URL|$XMS_SIM_URL|$XMS_SIM_PIDFILE"')"
igual "cadena de SQL Server en el 1433" "Server=localhost,1433;Database=unimar_xms;User Id=sa;Password=p;TrustServerCertificate=true" \
  "$(inst -- 'xms_instancia_resolver && xms_cadena_sql p')"
igual "sin prefijo de comando" "[]" "$(inst -- 'xms_instancia_resolver && echo "[$(xms_prefijo_comando)]"')"
igual "definido y vacío también es la predeterminada" "xms-dev 9092" \
  "$(inst XMS_DEV_INFRA_ID= -- 'xms_instancia_resolver && echo "$XMS_DEV_PROYECTO $XMS_KAFKA_PORT"')"

echo "Con XMS_DEV_INFRA_ID=wt2: nombres prefijados y puertos en su bloque"
B="$(base_esperada wt2)"
igual "proyecto, contenedores y volumen de la instancia" \
  "xms-dev-wt2|xms-wt2|xms-wt2-sqlserver|xms-wt2-kafka|xms-wt2-kafka-init|xms-dev-wt2_xms-sqlserver-data" \
  "$(inst XMS_DEV_INFRA_ID=wt2 -- "xms_instancia_resolver && echo \"$VARS\"")"
igual "puertos = base del bloque + desplazamiento (+0…+8, +10)" \
  "$B $((B + 1)) $((B + 2)) $((B + 3)) $((B + 4)) $((B + 5)) $((B + 6)) $((B + 7)) $((B + 8)) $((B + 10))" \
  "$(inst XMS_DEV_INFRA_ID=wt2 -- "xms_instancia_resolver && echo \"$PUERTOS\"")"
igual "bootstrap, cadena SQL, URL y PID del simulador de la instancia" \
  "localhost:$B|Server=localhost,$((B + 1));Database=unimar_xms;User Id=sa;Password=p;TrustServerCertificate=true|http://127.0.0.1:$((B + 10))|$TMP/simtmp/xms-wt2-simulador-logaware.pid" \
  "$(inst XMS_DEV_INFRA_ID=wt2 -- 'xms_instancia_resolver && echo "$XMS_KAFKA_BOOTSTRAP|$(xms_cadena_sql p)|$XMS_SIM_URL|$XMS_SIM_PIDFILE"')"
igual "prefijo de comando para repetir sobre la misma instancia" "[XMS_DEV_INFRA_ID=wt2 ]" \
  "$(inst XMS_DEV_INFRA_ID=wt2 -- 'xms_instancia_resolver && echo "[$(xms_prefijo_comando)]"')"
contiene "el resumen dice instancia, origen y puertos" "Instancia dev-infra: wt2 (origen: entorno) · proyecto xms-dev-wt2" \
  "$(inst XMS_DEV_INFRA_ID=wt2 -- 'xms_instancia_resolver && xms_instancia_resumen')"
contiene "el resumen trae el puerto de Kafka de la instancia" "Kafka $B ·" "$(inst XMS_DEV_INFRA_ID=wt2 -- 'xms_instancia_resolver && xms_instancia_resumen')"
igual "la misma id da siempre el mismo bloque (determinista)" \
  "$(inst XMS_DEV_INFRA_ID=wt2 -- 'xms_instancia_resolver && echo $XMS_KAFKA_PORT')" "$(inst XMS_DEV_INFRA_ID=wt2 -- 'xms_instancia_resolver && echo $XMS_KAFKA_PORT')"

echo "Id inválido: error claro, código 2"
for malo in WT2 wt-2 abcdefghijklm "a b" "wt_2"; do
  salida="$(inst "XMS_DEV_INFRA_ID=$malo" -- 'xms_instancia_resolver; echo "rc=$?"')"
  if printf '%s' "$salida" | grep -q 'rc=2' && printf '%s' "$salida" | grep -qF "XMS_DEV_INFRA_ID='$malo'" \
     && printf '%s' "$salida" | grep -q 'no es válido'; then ok "«${malo}» rechazado con código 2 y el motivo"
  else mal "«${malo}» no se rechazó como se esperaba:"; printf '%s\n' "$salida" | sed 's/^/        /'; fi
done
igual "12 caracteres es el máximo válido" "xms-dev-abcdefghijkl" "$(inst XMS_DEV_INFRA_ID=abcdefghijkl -- 'xms_instancia_resolver && echo $XMS_DEV_PROYECTO')"

echo "Los puertos explícitos mandan"
igual "con id, XMS_KAFKA_PORT explícito se respeta y el resto sigue en el bloque" "19999 $((B + 1))" \
  "$(inst XMS_DEV_INFRA_ID=wt2 XMS_KAFKA_PORT=19999 -- 'xms_instancia_resolver && echo "$XMS_KAFKA_PORT $XMS_SQL_PORT"')"
igual "con id, XMS_E2E_PUERTO y LGW_SIM_PORT explícitos se respetan" "6001 6002 http://127.0.0.1:6002" \
  "$(inst XMS_DEV_INFRA_ID=wt2 XMS_E2E_PUERTO=6001 LGW_SIM_PORT=6002 -- 'xms_instancia_resolver && echo "$XMS_E2E_PUERTO $LGW_SIM_PORT $XMS_SIM_URL"')"
igual "sin id, XMS_SQL_PORT explícito se respeta (como hoy)" "14333 9092" \
  "$(inst XMS_SQL_PORT=14333 -- 'xms_instancia_resolver && echo "$XMS_SQL_PORT $XMS_KAFKA_PORT"')"

echo "Volver a resolver (cada script hijo carga la biblioteca) da lo mismo"
igual "el origen de la primera resolución se conserva (lo hereda el E2E del pre-push)" "wt2|derivado del worktree /x" \
  "$(inst XMS_DEV_INFRA_ID=wt2 XMS_DEV_INFRA_RESUELTO=wt2 'XMS_DEV_INFRA_ORIGEN=derivado del worktree /x' -- 'xms_instancia_resolver && echo "$XMS_DEV_INFRA_ID|$XMS_DEV_INFRA_ORIGEN"')"
igual "un puerto calculado por una resolución anterior no cuenta como explícito: otro id, otro bloque" "$(base_esperada wt3)" \
  "$(inst XMS_DEV_INFRA_ID=wt2 -- 'xms_instancia_resolver && XMS_DEV_INFRA_ID=wt3 && xms_instancia_resolver && echo $XMS_KAFKA_PORT')"
igual "un puerto explícito sigue mandando al volver a resolver" "19999" \
  "$(inst XMS_DEV_INFRA_ID=wt2 XMS_KAFKA_PORT=19999 -- 'xms_instancia_resolver && XMS_DEV_INFRA_ID=wt3 && xms_instancia_resolver && echo $XMS_KAFKA_PORT')"
igual "sin id, resolver dos veces sigue en la predeterminada y su origen" "xms-dev|predeterminada|9092" \
  "$(inst -- 'xms_instancia_resolver && xms_instancia_resolver && echo "$XMS_DEV_PROYECTO|$XMS_DEV_INFRA_ORIGEN|$XMS_KAFKA_PORT"')"

echo "scripts/dev-infra/.env y precedencia"
printf 'XMS_SQL_SA_PASSWORD=x\nXMS_DEV_INFRA_ID=abc\nXMS_GRAFANA_PORT=23999\n' >"$TMP/con-id.env"
igual "el id y un puerto del .env se aplican" "abc|scripts/dev-infra/.env|23999" \
  "$(inst XMS_DEV_INFRA_ENV_FILE="$TMP/con-id.env" -- 'xms_instancia_resolver && echo "$XMS_DEV_INFRA_ID|$XMS_DEV_INFRA_ORIGEN|$XMS_GRAFANA_PORT"')"
igual "el entorno manda sobre el .env" "wt2" \
  "$(inst XMS_DEV_INFRA_ENV_FILE="$TMP/con-id.env" XMS_DEV_INFRA_ID=wt2 -- 'xms_instancia_resolver && echo $XMS_DEV_INFRA_ID')"
igual "vacío en el entorno fuerza la predeterminada aunque el .env diga otra" "xms-dev" \
  "$(inst XMS_DEV_INFRA_ENV_FILE="$TMP/con-id.env" XMS_DEV_INFRA_ID= -- 'xms_instancia_resolver && echo $XMS_DEV_PROYECTO')"

echo "Pre-push: id derivado solo en un worktree secundario"
git init -q "$TMP/repo" && git -C "$TMP/repo" -c user.email=p@p -c user.name=p commit -q --allow-empty -m inicio \
  && git -C "$TMP/repo" worktree add -q "$TMP/wt-a" -b a && git -C "$TMP/repo" worktree add -q "$TMP/wt-b" -b b
igual "checkout principal: sin id derivado" "[]" "$(inst -- "echo \"[\$(xms_id_de_worktree '$TMP/repo')]\"")"
ID_A="$(inst -- "xms_id_de_worktree '$TMP/wt-a'")"; ID_B="$(inst -- "xms_id_de_worktree '$TMP/wt-b'")"
if [[ "$ID_A" =~ ^wt[0-9]{1,10}$ ]]; then ok "worktree secundario: id derivado válido ($ID_A)"; else mal "id derivado inesperado: «${ID_A}»"; fi
igual "el id derivado es estable" "$ID_A" "$(inst -- "xms_id_de_worktree '$TMP/wt-a'")"
if [ -n "$ID_B" ] && [ "$ID_A" != "$ID_B" ]; then ok "dos worktrees, dos ids ($ID_A, $ID_B)"; else mal "dos worktrees comparten id: «${ID_A}» «${ID_B}»"; fi
igual "--derivar en el checkout principal: la predeterminada" "xms-dev|predeterminada" \
  "$(inst -- "xms_instancia_resolver --derivar '$TMP/repo' && echo \"\$XMS_DEV_PROYECTO|\$XMS_DEV_INFRA_ORIGEN\"")"
contiene "--derivar en un worktree: su instancia y el origen dice de dónde salió" "xms-dev-$ID_A|derivado del worktree $TMP/wt-a" \
  "$(inst -- "xms_instancia_resolver --derivar '$TMP/wt-a' && echo \"\$XMS_DEV_PROYECTO|\$XMS_DEV_INFRA_ORIGEN\"")"
igual "un XMS_DEV_INFRA_ID explícito manda sobre el derivado" "xms-dev-wt2" \
  "$(inst XMS_DEV_INFRA_ID=wt2 -- "xms_instancia_resolver --derivar '$TMP/wt-a' && echo \$XMS_DEV_PROYECTO")"

# verify-local.sh completo (modo `instancia`, que no arranca nada) en el checkout principal y en un worktree: el origen «derivado»
# sobrevive a la carga de lib-esperas.sh, que vuelve a resolver (de él depende que el pre-push borre su instancia al terminar).
for d in repo wt-a; do
  mkdir -p "$TMP/$d/scripts/dev-infra"
  cp "$RAIZ/scripts/verify-local.sh" "$TMP/$d/scripts/"; cp "$DEV_INFRA/lib-instancia.sh" "$DEV_INFRA/lib-esperas.sh" "$TMP/$d/scripts/dev-infra/"
done
vl() { env -i PATH="$PATH" HOME="$HOME" TMPDIR="$TMP/simtmp" XMS_DEV_INFRA_ENV_FILE="$TMP/sin-env" "$@" 2>/dev/null; }
contiene "verify-local.sh en el checkout principal: la predeterminada" "Instancia dev-infra: predeterminada (origen: predeterminada) · proyecto xms-dev ·" \
  "$(vl bash "$TMP/repo/scripts/verify-local.sh" instancia)"
contiene "verify-local.sh en un worktree: la derivada, con su origen intacto tras cargar lib-esperas.sh" \
  "Instancia dev-infra: $ID_A (origen: derivado del worktree $TMP/wt-a) · proyecto xms-dev-$ID_A" "$(vl bash "$TMP/wt-a/scripts/verify-local.sh" instancia)"
contiene "verify-local.sh en un worktree con XMS_DEV_INFRA_ID= vacío: la predeterminada" "proyecto xms-dev ·" \
  "$(vl XMS_DEV_INFRA_ID= bash "$TMP/wt-a/scripts/verify-local.sh" instancia)"

echo "Sin choque de puertos en ninguna de las 400 ranuras"
# Puertos que la suite levanta en local (fuente: README de scripts/dev-infra, e2e-integracion, mdm-dev, ums-mock y los scripts de
# unimar-unilog; src/infra/local/compose y launchSettings de unimar-ums; y los predeterminados de este dev-infra), 2026-11-24.
RESERVADOS=" 1433 2466 2476 2477 2486 3000 3100 3200 4200 4317 4318 4319 5099 5155 5173 5180 5181 5199 5200 5265 5280 5293 5321 5322 \
5365 5393 5455 5480 6379 6380 6390 6391 6392 6393 6455 7114 8080 8081 8082 8317 8443 8444 8445 8446 8889 9090 9092 9308 12345 13133 \
14330 18080 18443 30080 30443 "
choques=0; fuera=0; min=99999; max=0
for ranura in $(seq 0 399); do
  base="$(inst -- "xms_base_bloque $ranura")"
  for d in 0 1 2 3 4 5 6 7 8 9 10; do
    p=$((base + d))
    case "$RESERVADOS" in *" $p "*) choques=$((choques + 1)) ;; esac
    { [ "$p" -lt 21000 ] || [ "$p" -gt 28999 ]; } && fuera=$((fuera + 1))
    [ "$p" -lt "$min" ] && min=$p; [ "$p" -gt "$max" ] && max=$p
  done
done
igual "ningún puerto de bloque coincide con uno reservado de la suite" 0 "$choques"
igual "todos en [21000, 28999] (bajo los efímeros de Linux, 32768+, y macOS, 49152+)" "0 21000 28990" "$fuera $min $max"
igual "bloques disjuntos: 20 puertos por ranura y 11 usados" "20" "$(( $(inst -- 'xms_base_bloque 1') - $(inst -- 'xms_base_bloque 0') ))"

# ── Scripts con un docker FALSO (sin Docker): dev-infra.sh, esperar_sql, simulador y migrador sobre SU instancia ───────────────────────
cat >"$TMP/bin/docker" <<'SHIM'
#!/usr/bin/env bash
echo "docker $* [PROYECTO=${XMS_DEV_PROYECTO:-}]" >>"${FAKE_LOG_LLAMADAS:-/dev/null}"
case "$1" in
  volume) [ "$3" = "${FAKE_VOLUMEN_NOMBRE:-}" ] ;;
  inspect)
    if [ "$#" -eq 2 ]; then [ "$2" = "${FAKE_SQL_NOMBRE:-}" ]; exit; fi
    fmt="$3"; nombre="$4"
    [ "$nombre" = "${FAKE_SQL_NOMBRE:-}" ] || exit 1
    case "$fmt" in *Health*) echo "${FAKE_SQL_SALUD:-healthy}" ;; *) echo running ;; esac ;;
  exec) exit 0 ;;
  logs) echo "sin logs" ;;
  compose) exit 0 ;;
  *) exit 0 ;;
esac
SHIM
cat >"$TMP/bin/dotnet" <<'SHIM'
#!/usr/bin/env bash
echo "dotnet ConnectionStrings__Xms=${ConnectionStrings__Xms:-}"
SHIM
chmod +x "$TMP/bin/docker" "$TMP/bin/dotnet"
COPIA="$TMP/copia"; mkdir -p "$COPIA/scripts/dev-infra"
cp "$DEV_INFRA"/{dev-infra.sh,lib-esperas.sh,lib-instancia.sh,docker-compose.yml,migrar-local.sh,simulador-logaware.sh} "$COPIA/scripts/dev-infra/"
# corre [VAR=valor ...] -- <script> <args>: el script de la copia, con el shim y sin heredar instancia.
corre() {
  local asig=()
  while [ "$1" != "--" ]; do asig+=("$1"); shift; done; shift
  env -i PATH="$TMP/bin:$PATH" HOME="$HOME" TMPDIR="$TMP/simtmp" XMS_ESPERA_PASO_S=1 FAKE_LOG_LLAMADAS="$TMP/llamadas.log" \
    ${asig[@]+"${asig[@]}"} bash "$COPIA/scripts/dev-infra/$1" "${@:2}" 2>&1
}

echo "dev-infra.sh actúa solo sobre su instancia"
rm -f "$COPIA/scripts/dev-infra/.env"; : >"$TMP/llamadas.log"
salida="$(corre XMS_DEV_INFRA_ID=wt2 FAKE_VOLUMEN_NOMBRE=xms-dev-wt2_xms-sqlserver-data -- dev-infra.sh up)"; rc=$?
igual "volumen de SU instancia sin clave en .env: aborta (3)" 3 "$rc"
contiene "el paso a seguir repite el id de la instancia" "XMS_DEV_INFRA_ID=wt2 bash scripts/dev-infra/dev-infra.sh reset" "$salida"
contiene "y nombra el volumen de la instancia" "xms-dev-wt2_xms-sqlserver-data" "$salida"
salida="$(corre XMS_DEV_INFRA_ID=wt2 FAKE_VOLUMEN_NOMBRE=xms-dev_xms-sqlserver-data -- dev-infra.sh up)"; rc=$?
igual "el volumen de la predeterminada (de otro checkout) NO bloquea a wt2: levanta" 0 "$rc"
contiene "y anuncia la instancia y sus puertos" "Kafka (host)  localhost:$B" "$salida"
contiene "compose corre con el proyecto de la instancia" "docker compose -f docker-compose.yml up -d [PROYECTO=xms-dev-wt2]" "$(cat "$TMP/llamadas.log")"
: >"$TMP/llamadas.log"
corre XMS_DEV_INFRA_ID=wt2 -- dev-infra.sh reset >/dev/null; corre XMS_DEV_INFRA_ID=wt2 -- dev-infra.sh down >/dev/null
igual "reset y down con id: solo el proyecto xms-dev-wt2" \
  "docker compose -f docker-compose.yml down -v [PROYECTO=xms-dev-wt2]|docker compose -f docker-compose.yml down [PROYECTO=xms-dev-wt2]" \
  "$(grep 'compose' "$TMP/llamadas.log" | paste -sd'|' -)"
: >"$TMP/llamadas.log"; corre -- dev-infra.sh reset >/dev/null
igual "reset sin id: el proyecto xms-dev de siempre" "docker compose -f docker-compose.yml down -v [PROYECTO=xms-dev]" "$(grep compose "$TMP/llamadas.log")"
: >"$TMP/llamadas.log"; salida="$(corre XMS_DEV_INFRA_ID=Mal -- dev-infra.sh up)"; rc=$?
igual "id inválido: dev-infra.sh sale con 2" 2 "$rc"
igual "y no llama a Docker" "" "$(cat "$TMP/llamadas.log")"
contiene "dev-infra.sh instancia imprime el resumen" "proyecto xms-dev-wt2" "$(corre XMS_DEV_INFRA_ID=wt2 -- dev-infra.sh instancia)"

echo "esperar_sql mira el contenedor de su instancia"
# shellcheck disable=SC2016 # se expande en el bash hijo
esperar='source "$0" && esperar_sql'
igual "con id, sano si xms-wt2-sqlserver está healthy" 0 \
  "$(env -i PATH="$TMP/bin:$PATH" XMS_DEV_INFRA_ENV_FILE="$TMP/sin-env" XMS_DEV_INFRA_ID=wt2 FAKE_SQL_NOMBRE=xms-wt2-sqlserver XMS_ESPERA_PASO_S=1 \
     bash -c "$esperar" "$COPIA/scripts/dev-infra/lib-esperas.sh" >/dev/null 2>&1; echo $?)"
igual "con id, el xms-sqlserver sano de otra instancia no le vale (tope, 3)" 3 \
  "$(env -i PATH="$TMP/bin:$PATH" XMS_DEV_INFRA_ENV_FILE="$TMP/sin-env" XMS_DEV_INFRA_ID=wt2 FAKE_SQL_NOMBRE=xms-sqlserver XMS_ESPERA_SQL_S=1 XMS_ESPERA_PASO_S=1 \
     bash -c "$esperar" "$COPIA/scripts/dev-infra/lib-esperas.sh" >/dev/null 2>&1; echo $?)"

echo "migrar-local.sh conecta al SQL Server de su instancia"
echo 'XMS_SQL_SA_PASSWORD=Xms-prueba-aA1!' >"$COPIA/scripts/dev-infra/.env"
contiene "sin id: localhost,1433" "ConnectionStrings__Xms=Server=localhost,1433;" "$(corre FAKE_SQL_NOMBRE=xms-sqlserver -- migrar-local.sh status)"
contiene "con id: localhost,$((B + 1))" "ConnectionStrings__Xms=Server=localhost,$((B + 1));" \
  "$(corre XMS_DEV_INFRA_ID=wt2 FAKE_SQL_NOMBRE=xms-wt2-sqlserver -- migrar-local.sh status)"

echo "simulador-logaware.sh down detiene solo el de su instancia"
sleep 60 & PID_PRED=$!; disown "$PID_PRED"; sleep 60 & PID_WT2=$!; disown "$PID_WT2"; VIVOS+=("$PID_PRED" "$PID_WT2")
echo "$PID_PRED" >"$TMP/simtmp/xms-simulador-logaware.pid"; echo "$PID_WT2" >"$TMP/simtmp/xms-wt2-simulador-logaware.pid"
corre XMS_DEV_INFRA_ID=wt2 -- simulador-logaware.sh down >/dev/null
sleep 1
if ! kill -0 "$PID_WT2" 2>/dev/null && [ ! -e "$TMP/simtmp/xms-wt2-simulador-logaware.pid" ]; then ok "el simulador de wt2 se detuvo y su PID se borró"; else mal "el simulador de wt2 sigue vivo"; fi
if kill -0 "$PID_PRED" 2>/dev/null && [ -e "$TMP/simtmp/xms-simulador-logaware.pid" ]; then ok "el de la predeterminada sigue vivo"; else mal "down de wt2 detuvo el simulador de otra instancia"; fi

echo "Punto único: ningún script nombra a mano contenedores, volumen ni puertos del host"
# Fuera de lib-instancia.sh y de estas pruebas, los scripts no escriben `xms-sqlserver`, `xms-kafka`, `xms-dev_`, ni los puertos del
# host como valor por omisión (docker-compose.yml lleva los de la predeterminada como respaldo de `docker compose` a mano).
sueltas="$(cd "$RAIZ" && grep -nE 'xms-sqlserver|xms-kafka([^-]|-init)|xms-dev_|:-(9092|1433|4317|5199|18080)\}|localhost[:,](9092|1433|4317)|127\.0\.0\.1:(5199|18080)' \
  scripts/*.sh scripts/dev-infra/*.sh scripts/dev-infra/semillas/*.sh 2>/dev/null | grep -v '^scripts/dev-infra/lib-instancia.sh:' | grep -vE ':[0-9]+:\s*#')"
igual "referencias sueltas" "" "$sueltas"

echo "docker compose config (interpola y valida; no arranca nada)"
if docker compose version >/dev/null 2>&1; then
  : >"$TMP/vacio.env"
  config() { # config [VAR=valor ...]: el compose resuelto para esa instancia
    env -i PATH="$PATH" HOME="$HOME" XMS_SQL_SA_PASSWORD=solo-para-validar XMS_DEV_INFRA_ENV_FILE="$TMP/sin-env" "$@" \
      bash -c 'source "$0" && xms_instancia_resolver && docker compose --env-file "$1" -f "$2" config' \
      "$DEV_INFRA/lib-instancia.sh" "$TMP/vacio.env" "$DEV_INFRA/docker-compose.yml" 2>&1
  }
  sin="$(config)"; con="$(config XMS_DEV_INFRA_ID=wt2)"
  contiene "sin id: proyecto xms-dev" "name: xms-dev"$'\n' "$sin"
  contiene "sin id: contenedor xms-sqlserver" "container_name: xms-sqlserver" "$sin"
  contiene "sin id: volumen xms-dev_xms-sqlserver-data" "name: xms-dev_xms-sqlserver-data" "$sin"
  contiene "sin id: Kafka anuncia localhost:9092" "HOST://localhost:9092," "$sin"
  contiene "sin id: SQL publicado en 1433" 'published: "1433"' "$sin"
  contiene "con id: proyecto xms-dev-wt2" "name: xms-dev-wt2"$'\n' "$con"
  contiene "con id: contenedor xms-wt2-sqlserver" "container_name: xms-wt2-sqlserver" "$con"
  contiene "con id: contenedor xms-wt2-kafka-init" "container_name: xms-wt2-kafka-init" "$con"
  contiene "con id: volumen dentro de su proyecto" "name: xms-dev-wt2_xms-sqlserver-data" "$con"
  contiene "con id: Kafka anuncia el puerto de la instancia" "HOST://localhost:$B," "$con"
  contiene "con id: SQL publicado en el bloque" "published: \"$((B + 1))\"" "$con"
  igual "con id, ningún contenedor sin el prefijo xms-wt2-" "" "$(printf '%s\n' "$con" | grep 'container_name:' | grep -v 'container_name: xms-wt2-')"
else
  echo "  ⚠ OMITIDO: no hay \`docker compose\` en esta máquina; los casos de interpolación del compose no corrieron (las demás sí)."
fi

echo
if [ "$FALLOS" -eq 0 ]; then echo "Pruebas de instancia: TODO en verde."; else echo "Pruebas de instancia: $FALLOS fallida(s)."; exit 1; fi

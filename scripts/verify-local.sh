#!/usr/bin/env bash
# ─────────────────────────────────────────────────────────────────────────────
# Pipeline de calidad y SEGURIDAD LOCAL-FIRST de unimar-xms (S-23, ADR-0106).
#
# Adaptado de scripts/verify-local.sh de unimar-unilog. Todos los controles corren en la máquina del
# desarrollador: el CI de GitHub puede no arrancar por facturación, así que el gate real es el pre-push local
# (.husky/pre-push, paso 9). El CI de servidor corre los validadores del estándar (gobernanza.yml) y, como apoyo,
# el job de build y pruebas.
#
# Uso:
#   scripts/verify-local.sh fast     # solución completa + build con analizadores (rápido)
#   scripts/verify-local.sh prepush  # lo que corre .husky/pre-push (paso 9): secretos, deps, build, pruebas, cobertura y, AL FINAL,
#                                    # el E2E (solo si el push toca código o infraestructura local; si solo toca docs, lo dice y lo omite)
#   scripts/verify-local.sh full     # igual que prepush, pero el E2E corre SIEMPRE (sin filtro de rutas)
#   scripts/verify-local.sh estabilidad  # OPCIONAL: repite N veces (XMS_ESTABILIDAD_N, 10 por defecto) las pruebas con oyentes de
#                                        # observabilidad y exige verde cada vez (guardia contra carreras entre pruebas en paralelo)
#   scripts/verify-local.sh e2e      # SOLO el E2E real (e2e-eco.sh y e2e-lgw-ort06.sh, sin --conservar); siempre corre
#   scripts/verify-local.sh instancia  # qué instancia del dev-infra usaría el E2E aquí (y sus puertos); no arranca nada
#   scripts/verify-local.sh <gate>   # uno: secrets|deps|scripts|solucion|build|tests-dotnet|coverage|e2e|estabilidad
#
# Instancia del dev-infra del E2E (D-054, G-030): en el checkout PRINCIPAL, la predeterminada (`xms-dev`, puertos de siempre); en un
# worktree SECUNDARIO de git, una propia derivada de su ruta (`XMS_DEV_INFRA_ID=wt<cksum>`), para que dos pre-push de worktrees
# distintos no se pisen. Manda XMS_DEV_INFRA_ID si viene del entorno o de scripts/dev-infra/.env (vacío fuerza la predeterminada).
#
# Requisitos locales: dotnet (SDK 10), Docker en marcha (gate `e2e`: sin Docker FALLA, nunca se salta en silencio, SD-05)
# y gitleaks (brew install gitleaks | https://github.com/gitleaks/gitleaks).
# Sin gitleaks, el gate `secrets` FALLA con aviso explícito: no hay push sin escáner de secretos (S-23, S-43).
# ─────────────────────────────────────────────────────────────────────────────
set -uo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
FAILED=0

# Soluciones .NET: una por app (src/apps/<app>/*.slnx). Cada gate las recorre todas; una app nueva entra en las puertas
# sin tocar este script. Cada carpeta de solución declara el suelo de cada proyecto de prueba en su suelos-pruebas.txt.
SOLUCIONES=()
while IFS= read -r sln; do SOLUCIONES+=("$sln"); done < <(find src/apps -mindepth 2 -maxdepth 2 -name '*.slnx' | sort)

# Sin solución .NET no hay nada que compilar, probar ni medir: los gates lo dicen y pasan en vacío.
sin_solucion() {
  [ "${#SOLUCIONES[@]}" -gt 0 ] && return 1
  echo "  sin soluciones .NET en src/apps/*/*.slnx: se omite."
}

run() { # run <nombre> <cmd...>
  local name="$1"; shift
  printf '\n\033[1m▶ %s\033[0m\n' "$name"
  if "$@"; then printf '\033[32m[OK] %s\033[0m\n' "$name"; else printf '\033[31m[X] %s FALLO\033[0m\n' "$name"; FAILED=1; fi
}

# Ningún Directory.Build.targets ajeno al árbol puede redefinir la ejecución de pruebas desde el entorno.
MSBUILD_SIN_GANCHOS="-p:ImportDirectoryBuildTargets=false -p:CustomBeforeDirectoryBuildTargets= -p:CustomAfterDirectoryBuildTargets="

# ── Gates individuales ───────────────────────────────────────────────────────

gate_secrets_full() {   # todo el árbol de trabajo; el rango empujado lo cubre el paso 9.a del hook
  if ! command -v gitleaks >/dev/null; then
    echo "  ✘ gitleaks NO está instalado: sin escáner de secretos no hay push (S-23, S-43)." >&2
    echo "    Instálalo: brew install gitleaks  (o https://github.com/gitleaks/gitleaks#installing)." >&2
    return 1
  fi
  gitleaks dir . --no-banner --config .gitleaks.toml --redact
}

# El feed corporativo de NuGet (GitHub Packages) exige credencial (src/NuGet.Config, S-43: no se versiona). Si no viene
# por variable de entorno, se toma en memoria de la sesión de `gh`, que necesita el scope read:packages; nunca se escribe
# en disco ni se imprime.
credencial_nuget() {
  [ -n "${NuGetPackageSourceCredentials_unimar:-}" ] && return 0
  command -v gh >/dev/null || return 0
  local usuario token
  usuario="$(gh api user --jq .login 2>/dev/null)" || return 0
  token="$(gh auth token 2>/dev/null)" || return 0
  [ -n "$usuario" ] && [ -n "$token" ] && export NuGetPackageSourceCredentials_unimar="Username=${usuario};Password=${token}"
  return 0
}

# Los paquetes vulnerables del JSON de `dotnet list`, uno por línea: <proyecto>: <paquete> <versión> (<gravedad>) <aviso>.
_vulnerables() {
  awk -F'"' '
    $2 == "path"            { n = split($4, ruta, "/"); proyecto = ruta[n] }
    $2 == "id"              { paquete = $4 }
    $2 == "resolvedVersion" { version = $4 }
    $2 == "severity"        { gravedad = $4 }
    $2 == "advisoryurl"     { print "  ✘ " proyecto ": " paquete " " version " (" gravedad ") " $4 }'
}

gate_deps() {           # vulnerabilidades en dependencias NuGet (directas y transitivas)
  sin_solucion && return 0
  credencial_nuget
  local salida ok=0 sln
  for sln in "${SOLUCIONES[@]}"; do
    # En JSON: el texto de dotnet cambia con el idioma de la consola, y buscarlo dio «sin vulnerables» con la consola en español.
    if ! salida="$(dotnet list "$sln" package --vulnerable --include-transitive --format json 2>&1)"; then
      # Un fallo del comando (p. ej. 401 del feed) no es «sin vulnerables»: se muestra y bloquea.
      echo "$salida"; ok=1
    elif ! grep -q '"projects"' <<<"$salida" || grep -qE '"level": *"error"' <<<"$salida"; then
      echo "$salida"; echo "  ✘ $(basename "$sln"): dotnet no pudo revisar las dependencias." >&2; ok=1
    elif grep -q '"vulnerabilities"' <<<"$salida"; then
      _vulnerables <<<"$salida"; ok=1
    else
      echo "  NuGet ($(basename "$sln")): sin paquetes vulnerables."
    fi
  done
  return $ok
}

gate_solucion_completa() {   # ningún .csproj fuera de la solución de su app: lo que no está, ninguna puerta lo compila
  local fuera=0 sln app csproj nombre
  sin_solucion && return 0
  for sln in "${SOLUCIONES[@]}"; do
    app="$(dirname "$sln")"
    while IFS= read -r csproj; do
      nombre="$(basename "$csproj")"
      if ! grep -q "$nombre" "$sln"; then
        echo "  ✘ $nombre no está en $(basename "$sln"): ninguna puerta lo compila." >&2
        echo "    Añádelo con: dotnet sln $sln add $csproj" >&2
        fuera=$((fuera + 1))
      fi
    done < <(find "$app" -name '*.csproj' -not -path '*/bin/*' -not -path '*/obj/*')
  done
  [ "$fuera" -eq 0 ]
}

gate_build() {          # build .NET con SonarAnalyzer y TreatWarningsAsErrors (S-37)
  sin_solucion && return 0
  local sln
  for sln in "${SOLUCIONES[@]}"; do
    dotnet build "$sln" --nologo -v q || return 1
  done
}

_dotnet_test_mtp() { # _dotnet_test_mtp <csproj> <suelo>: dotnet test con Microsoft.Testing.Platform y suelo de pruebas
  # .NET 10 ejecuta MTP de forma nativa: global.json fija `test.runner`.
  # `env -u TESTINGPLATFORM_EXITCODE_IGNORE`: esa variable vuelve verde cualquier exit code.
  # Exit 8 = cero pruebas; 9 = menos pruebas que el suelo.
  local csproj="$1" suelo="$2" rc=0
  DOTNET_CLI_UI_LANGUAGE=en env -u TESTINGPLATFORM_EXITCODE_IGNORE \
    dotnet test --project "$csproj" \
      --minimum-expected-tests "$suelo" \
      $MSBUILD_SIN_GANCHOS \
    || rc=$?
  if [ "$rc" -ne 0 ]; then
    echo "  ✘ $csproj: dotnet test falló (rc=$rc). Con «succeeded» y total < $suelo, el rojo es el SUELO; con «total: 0», no descubrió pruebas." >&2
  fi
  return "$rc"
}

gate_tests_dotnet() {   # unitarias, de arquitectura e integración (WebApplicationFactory y Testcontainers: Kafka y SQL Server REALES)
  sin_solucion && return 0
  # El suelo es el recuento medido; se revisa AL ALZA con el recuento, nunca a la baja sin ficha en GAPS.md.
  # Todo proyecto de prueba de la app debe tener suelo: uno sin declarar es una prueba que ninguna puerta corre.
  # Las pruebas con contenedores necesitan Docker; sin él se saltan con el motivo y el informe debe decirlo.
  local sln app suelos csproj proyecto suelo
  for sln in "${SOLUCIONES[@]}"; do
    app="$(dirname "$sln")"; suelos="$app/suelos-pruebas.txt"
    [ -f "$suelos" ] || { echo "  ✘ falta $suelos" >&2; return 1; }
    # Se lista antes de ejecutar: dotnet test no debe heredar la lista por stdin.
    local proyectos=()
    while IFS= read -r csproj; do proyectos+=("$csproj"); done \
      < <(find "$app" \( -name '*Test.csproj' \) -not -path '*/bin/*' -not -path '*/obj/*' | sort)
    for csproj in "${proyectos[@]}"; do
      proyecto="$(basename "$csproj" .csproj)"
      suelo="$(awk -v p="$proyecto" '$1 == p { print $2 }' "$suelos")"
      [ -n "$suelo" ] || { echo "  ✘ $proyecto no declara suelo en $suelos" >&2; return 1; }
      _dotnet_test_mtp "$csproj" "$suelo" < /dev/null || return 1
    done
  done
}

gate_coverage() {       # cobertura de líneas de Domain + Application, umbral 80 % (coverage-dotnet.sh, D-007)
  sin_solucion && return 0
  local sln
  for sln in "${SOLUCIONES[@]}"; do
    bash scripts/coverage-dotnet.sh "$(dirname "$sln")" --ci || return 1
  done
}

# Proyectos cuyas pruebas escuchan ActivitySource/Meter compartidos (XmsTelemetry) mientras otras pruebas, en paralelo, emiten
# al mismo origen. Una carrera ahí es intermitente: un solo verde no la descarta, N repeticiones sí la delatan.
PROYECTOS_OBSERVABILIDAD=(Unimar.Xms.Adapters.Lgw.Test Unimar.Xms.Adapters.Lgw.Ort06.Test Unimar.Xms.Application.Test)

gate_estabilidad() {    # N repeticiones con la paralelización por defecto; cualquier rojo falla (sin reintentos que lo escondan)
  sin_solucion && return 0
  local n="${XMS_ESTABILIDAD_N:-10}" i proyecto csproj
  [ "$n" -ge 10 ] 2>/dev/null || { echo "  ✘ XMS_ESTABILIDAD_N debe ser un entero ≥ 10 (es $n)." >&2; return 1; }
  for proyecto in "${PROYECTOS_OBSERVABILIDAD[@]}"; do
    csproj="$(find src/apps -name "$proyecto.csproj" -not -path '*/obj/*' | head -1)"
    [ -n "$csproj" ] || { echo "  ✘ no encuentro $proyecto.csproj" >&2; return 1; }
    for i in $(seq 1 "$n"); do
      printf '  %s: repetición %s/%s\n' "$proyecto" "$i" "$n"
      DOTNET_CLI_UI_LANGUAGE=en env -u TESTINGPLATFORM_EXITCODE_IGNORE \
        dotnet test --project "$csproj" $MSBUILD_SIN_GANCHOS < /dev/null > /dev/null \
        || { echo "  ✘ $proyecto falló en la repetición $i/$n: hay una carrera entre pruebas en paralelo." >&2; return 1; }
    done
  done
}

# E2E real: infraestructura (Kafka, SQL Server, observabilidad) + Migrator + host + simulador de LOGAWARE, sin dobles.
# Sin bypass por variable de entorno: el E2E es la puerta de merge (el CI de GitHub no corre). Lo único que lo omite es el
# filtro de rutas de `prepush` (e2e_alcance), que se anuncia en la salida; el gate `e2e` y el modo `full` corren siempre.
# La instancia se resuelve ANTES que lib-esperas.sh, que la reutiliza (exportada) y la heredan los E2E, el simulador y dev-infra.sh.
# shellcheck source=dev-infra/lib-instancia.sh
source "$ROOT/scripts/dev-infra/lib-instancia.sh"
xms_instancia_resolver --derivar "$ROOT" || exit 2
# shellcheck source=dev-infra/lib-esperas.sh
source "$ROOT/scripts/dev-infra/lib-esperas.sh"
TOPE_E2E_S="${XMS_E2E_TOPE_S:-1200}"   # tope global POR E2E (20 min por omisión): un E2E colgado falla, no cuelga el push (D-053)
PUERTOS_E2E=("$XMS_E2E_PUERTO" "$LGW_SIM_PORT")   # los de la instancia: 5199 y 18080 en la predeterminada

puerto_ocupado() { # puerto_ocupado <puerto>: 0 si algo escucha en él
  if command -v lsof >/dev/null; then lsof -nP -iTCP:"$1" -sTCP:LISTEN >/dev/null 2>&1
  else (exec 3<>"/dev/tcp/127.0.0.1/$1") 2>/dev/null; fi
}

e2e_limpiar() { # deja la máquina como estaba: sin contenedores del dev-infra, sin simulador, sin host colgado
  bash scripts/dev-infra/simulador-logaware.sh down >/dev/null 2>&1 || true
  # La instancia derivada del worktree es solo del pre-push: se borra con sus volúmenes (reset) para no dejar datos huérfanos por
  # worktree. La predeterminada, o una elegida a mano, conserva sus datos como siempre (down).
  case "$XMS_DEV_INFRA_ORIGEN" in
    derivado*) bash scripts/dev-infra/dev-infra.sh reset >/dev/null 2>&1 || true ;;
    *) bash scripts/dev-infra/dev-infra.sh down >/dev/null 2>&1 || true ;;
  esac
}

e2e_puertos_libres() { # <contexto>: falla si el puerto del host del E2E o el del simulador (5199 y 18080 sin id) siguen ocupados
  local p ocupado=0
  for p in "${PUERTOS_E2E[@]}"; do
    if puerto_ocupado "$p"; then echo "  ✘ el puerto $p está ocupado $1." >&2; ocupado=1; fi
  done
  return $ocupado
}

gate_e2e() {            # los dos E2E reales; cualquier fallo falla el gate y la infraestructura se limpia SIEMPRE
  if ! command -v docker >/dev/null || ! docker info >/dev/null 2>&1; then
    echo "  ✘ Docker NO está disponible: el E2E no puede correr y NO se omite en silencio (SD-05)." >&2
    echo "    Arranca Docker Desktop (o el daemon) y repite el push. Los E2E son la puerta de merge del repositorio." >&2
    return 1
  fi
  xms_instancia_resumen | sed 's/^/  /'
  e2e_puertos_libres "antes de empezar (¿un E2E anterior colgado o otro proceso?)" || {
    echo "    Libera el puerto o define XMS_E2E_PUERTO / LGW_SIM_PORT." >&2
    [ -n "$XMS_DEV_INFRA_ID" ] && echo "    Si lo ocupa otra instancia en el mismo bloque de puertos (ranura $(xms_ranura "$XMS_DEV_INFRA_ID")), elige otro XMS_DEV_INFRA_ID." >&2
    return 1; }
  local rc=0 script
  for script in e2e-eco.sh e2e-lgw-ort06.sh; do
    printf '  ── %s\n' "$script"
    local rc_e2e=0
    con_tope "$TOPE_E2E_S" bash "scripts/dev-infra/$script" || rc_e2e=$?
    if [ "$rc_e2e" -eq 124 ]; then
      echo "  ✘ E2E excedió el tiempo: $script pasó de ${TOPE_E2E_S} s (XMS_E2E_TOPE_S) y se detuvo." >&2
      echo "  --- docker ps -a ---" >&2; docker ps -a --format 'table {{.Names}}\t{{.Status}}' >&2 || true
      echo "  --- salud de SQL Server y kafka-init ---" >&2
      docker inspect -f "$XMS_CONTENEDOR_SQL: estado={{.State.Status}} salud={{if .State.Health}}{{.State.Health.Status}}{{end}}" "$XMS_CONTENEDOR_SQL" >&2 2>&1 || true
      docker inspect -f "$XMS_CONTENEDOR_KAFKA_INIT: estado={{.State.Status}} salida={{.State.ExitCode}}" "$XMS_CONTENEDOR_KAFKA_INIT" >&2 2>&1 || true
      rc=1; break
    elif [ "$rc_e2e" -ne 0 ]; then
      echo "  ✘ $script FALLÓ (código $rc_e2e: 3 = SQL Server no sano, 4 = kafka-init, 5 = servicio o testigo sin respuesta a tiempo, 1 = verificaciones)." >&2
      rc=1; break
    fi
  done
  e2e_limpiar
  e2e_puertos_libres "tras limpiar (quedó un proceso del E2E colgado)" || rc=1
  return $rc
}

# Rutas cuyo cambio puede alterar lo que el E2E ejercita: código, infraestructura local del E2E, las puertas y la toolchain.
# Todo lo demás (docs, reporting, gobernanza) no cambia el comportamiento del producto.
E2E_RUTAS_RE='^(src/|scripts/dev-infra/|scripts/verify-local\.sh$|scripts/coverage-dotnet\.sh$|\.husky/|global\.json$|Directory\.|nuget\.config$|NuGet\.Config$)'

gate_e2e_si_aplica() {  # solo en `prepush`: el rango empujado es `HEAD --not --remotes` (la carga exacta del push)
  local archivos
  if ! archivos="$(git log --name-only --format= HEAD --not --remotes 2>/dev/null)" || [ -z "$archivos" ]; then
    echo "  no se pudo acotar el rango del push (o está vacío): por seguridad el E2E corre."
    gate_e2e; return
  fi
  if printf '%s\n' "$archivos" | grep -qE "$E2E_RUTAS_RE"; then
    echo "  el push toca código o infraestructura local: el E2E corre."
    gate_e2e; return
  fi
  echo "  ⚠ E2E OMITIDO por el filtro de rutas: el push solo toca archivos ajenos a src/, scripts/dev-infra/ y las puertas."
  echo "    Se omite porque el cambio no puede alterar el comportamiento; para forzarlo: bash scripts/verify-local.sh e2e"
}

# Pruebas de los scripts de espera, de la instancia y de la puerta de dependencias (shim de docker, curl y dotnet; sin Docker, sin red;
# la instancia usa además `docker compose config`, que no arranca nada): corren en `fast`, `prepush`, `full` y `scripts`.
gate_pruebas_scripts() {
  local rc=0
  bash scripts/dev-infra/pruebas/pruebas-esperas.sh || rc=1
  bash scripts/dev-infra/pruebas/pruebas-instancia.sh || rc=1
  bash scripts/dev-infra/pruebas/pruebas-dependencias.sh || rc=1
  return $rc
}

# ── Orquestación ─────────────────────────────────────────────────────────────
MODE="${1:-full}"
case "$MODE" in
  fast)
    run "pruebas de scripts (esperas, instancia y dependencias)" gate_pruebas_scripts
    run "solución completa"         gate_solucion_completa
    run "build .NET"                gate_build
    ;;
  prepush|full)
    run "secretos (árbol completo)" gate_secrets_full
    run "pruebas de scripts (esperas, instancia y dependencias)" gate_pruebas_scripts
    run "solución completa"         gate_solucion_completa
    run "dependencias/vulnerab."    gate_deps
    run "build .NET"                gate_build
    run "pruebas .NET"              gate_tests_dotnet
    run "coverage (≥ 80 %)"         gate_coverage
    # El E2E (Docker, minutos) va al final: los gates baratos fallan primero.
    if [ "$MODE" = full ]; then run "E2E real (eco + LGW-ORT-06)" gate_e2e
    else run "E2E real (eco + LGW-ORT-06)" gate_e2e_si_aplica; fi
    ;;
  secrets)      run "secretos" gate_secrets_full ;;
  deps)         run "dependencias" gate_deps ;;
  scripts)      run "pruebas de scripts (esperas, instancia y dependencias)" gate_pruebas_scripts ;;
  solucion)     run "solución completa" gate_solucion_completa ;;
  build)        run "build .NET" gate_build ;;
  tests-dotnet) run "pruebas .NET" gate_tests_dotnet ;;
  coverage)     run "coverage" gate_coverage ;;
  e2e)          run "E2E real (eco + LGW-ORT-06)" gate_e2e ;;
  estabilidad)  run "estabilidad de observabilidad (N repeticiones)" gate_estabilidad ;;
  instancia)    xms_instancia_resumen; exit 0 ;;
  *) echo "modo desconocido: $MODE (fast|prepush|full|secrets|deps|scripts|solucion|build|tests-dotnet|coverage|e2e|estabilidad|instancia)"; exit 2 ;;
esac

if [ "$FAILED" -ne 0 ]; then
  printf '\n\033[31m✗ Gates locales con fallos.\033[0m\n'; exit 1
fi
printf '\n\033[32m✔ Todos los gates locales pasaron.\033[0m\n'

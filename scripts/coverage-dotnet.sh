#!/usr/bin/env bash
# =============================================================================
# coverage-dotnet.sh — cobertura de la capa de negocio (Domain + Application) de una app .NET.
#
# Misma convención que unimar-unilog y unimar-ums: coverlet CLI (instrumentación estática, compatible con
# macOS/arm64) + ReportGenerator para el informe combinado. Sirve a toda app de src/apps
# con una solución <Prefijo>.slnx y proyectos <Prefijo>.Domain(.Test) y <Prefijo>.Application(.Test).
#
# Uso:
#   scripts/coverage-dotnet.sh src/apps/<app>         Ejecuta pruebas y genera el informe HTML
#   scripts/coverage-dotnet.sh src/apps/<app> --ci    Igual, y falla si la cobertura de líneas < UMBRAL (80 %)
#
# Herramientas: src/dotnet-tools.json (dotnet tool restore). Salida: src/apps/<app>/coverage/report/index.html
# =============================================================================
set -euo pipefail

[ $# -ge 1 ] || { echo "uso: $0 <dir-de-la-app> [--ci]" >&2; exit 2; }
APP_DIR="$(cd "$1" && pwd)"
shift
SLN="$(find "$APP_DIR" -maxdepth 1 -name '*.slnx' | head -1)"
[ -n "$SLN" ] || { echo "✘ sin solución .slnx en $APP_DIR" >&2; exit 1; }
PREFIJO="$(basename "$SLN" .slnx)"   # p. ej. Unimar.Xms
COVERAGE_DIR="$APP_DIR/coverage"
REPORT_DIR="$COVERAGE_DIR/report"
# Umbral de cobertura de líneas: 80 %. Es el valor de unimar-unilog, declarado aquí como decisión local propuesta (D-007).
UMBRAL=80
CI_MODE=false
for arg in "$@"; do [[ "$arg" == "--ci" ]] && CI_MODE=true; done

cd "$APP_DIR"   # dotnet tool run busca el manifiesto hacia arriba: src/dotnet-tools.json
dotnet tool restore >/dev/null
rm -rf "$COVERAGE_DIR" && mkdir -p "$COVERAGE_DIR"

cubrir() { # cubrir <Proyecto.Test> <salida> <include...>
  local proyecto="$1" salida="$2"; shift 2
  local csproj="$APP_DIR/$proyecto/$proyecto.csproj"
  local dll="$APP_DIR/$proyecto/bin/Release/net10.0/$proyecto.dll"
  local includes=(--exclude "[$PREFIJO.*.Test]*" --exclude "[$PREFIJO.*.IntegrationTest]*")
  for i in "$@"; do includes+=(--include "$i"); done
  dotnet build "$csproj" --configuration Release --nologo -v q
  dotnet tool run coverlet "$dll" \
    --target dotnet \
    --targetargs "test --project \"$csproj\" --configuration Release --no-build" \
    --format cobertura \
    --output "$COVERAGE_DIR/$salida.cobertura.xml" \
    "${includes[@]}" \
    --verbosity Minimal
}

if [ -f "$APP_DIR/$PREFIJO.Domain.Test/$PREFIJO.Domain.Test.csproj" ]; then
  # Capas en proyectos: <Prefijo>.Domain y <Prefijo>.Application, cada una con su proyecto de prueba.
  cubrir "$PREFIJO.Domain.Test"      domain      "[$PREFIJO.Domain]*"
  cubrir "$PREFIJO.Application.Test" application "[$PREFIJO.Domain]*" "[$PREFIJO.Application]*"
  REPORTES="$COVERAGE_DIR/domain.cobertura.xml;$COVERAGE_DIR/application.cobertura.xml"
  FILTROS=("-assemblyfilters:+$PREFIJO.Domain;+$PREFIJO.Application")
  # Adaptadores (Incremento 2): cada <Prefijo>.Adapters.*.Test mide los proyectos de adaptador y sus piezas comunes
  # (<Prefijo>.Adapters.*), que entran al informe combinado y a una puerta propia del mismo umbral.
  REPORTES_ADAPTADORES=""
  while IFS= read -r csproj_adaptador; do
    proyecto_adaptador="$(basename "$csproj_adaptador" .csproj)"
    cubrir "$proyecto_adaptador" "adaptador-$proyecto_adaptador" "[$PREFIJO.Adapters.*]*"
    REPORTES_ADAPTADORES="${REPORTES_ADAPTADORES:+$REPORTES_ADAPTADORES;}$COVERAGE_DIR/adaptador-$proyecto_adaptador.cobertura.xml"
  done < <(find "$APP_DIR" -mindepth 2 -maxdepth 2 -name "$PREFIJO.Adapters.*.Test.csproj" | sort)
  if [ -n "$REPORTES_ADAPTADORES" ]; then
    REPORTES="$REPORTES;$REPORTES_ADAPTADORES"
    FILTROS=("-assemblyfilters:+$PREFIJO.Domain;+$PREFIJO.Application;+$PREFIJO.Adapters.*;-$PREFIJO.*.Test")
  fi
  # Herramientas de operación (D-032): las pruebas unitarias (<Prefijo>.Tools.*.Test) y la de Kafka REAL
  # (<Prefijo>.Tools.*.IntegrationTest, necesita Docker) miden su proyecto <Prefijo>.Tools.*: la lógica la cubren las unitarias y los
  # adaptadores de Kafka (lectura y publicación), solo el broker real. Entra al informe combinado y a una puerta propia del mismo umbral.
  REPORTES_HERRAMIENTAS=""
  while IFS= read -r csproj_herramienta; do
    proyecto_herramienta="$(basename "$csproj_herramienta" .csproj)"
    cubrir "$proyecto_herramienta" "herramienta-$proyecto_herramienta" "[$PREFIJO.Tools.*]*"
    REPORTES_HERRAMIENTAS="${REPORTES_HERRAMIENTAS:+$REPORTES_HERRAMIENTAS;}$COVERAGE_DIR/herramienta-$proyecto_herramienta.cobertura.xml"
  done < <(find "$APP_DIR" -mindepth 2 -maxdepth 2 -name "$PREFIJO.Tools.*Test.csproj" | sort)
  if [ -n "$REPORTES_HERRAMIENTAS" ]; then
    REPORTES="$REPORTES;$REPORTES_HERRAMIENTAS"
    FILTROS=("-assemblyfilters:+$PREFIJO.Domain;+$PREFIJO.Application;+$PREFIJO.Adapters.*;+$PREFIJO.Tools.*;-$PREFIJO.*.Test")
  fi
else
  echo "✘ $PREFIJO: no hay $PREFIJO.Domain.Test; no se sabe qué medir." >&2
  exit 1
fi

dotnet tool run reportgenerator \
  "-reports:$REPORTES" \
  "-targetdir:$REPORT_DIR" \
  "-reporttypes:Html;Cobertura" \
  "${FILTROS[@]}" \
  "-title:$PREFIJO — cobertura de la capa de negocio" >/dev/null

echo "Informe → $REPORT_DIR/index.html"

if [ -n "${REPORTES_ADAPTADORES:-}" ]; then
  dotnet tool run reportgenerator \
    "-reports:$REPORTES_ADAPTADORES" \
    "-targetdir:$COVERAGE_DIR/report-adaptadores" \
    "-reporttypes:Cobertura" \
    "-assemblyfilters:+$PREFIJO.Adapters.*;-$PREFIJO.*.Test" >/dev/null
fi

if [ -n "${REPORTES_HERRAMIENTAS:-}" ]; then
  dotnet tool run reportgenerator \
    "-reports:$REPORTES_HERRAMIENTAS" \
    "-targetdir:$COVERAGE_DIR/report-herramientas" \
    "-reporttypes:Cobertura" \
    "-assemblyfilters:+$PREFIJO.Tools.*;-$PREFIJO.*.Test" >/dev/null
fi

if $CI_MODE; then
  # `grep -m1` y no `| head -1`: con `pipefail`, `head` corta la tubería y `grep` muere por SIGPIPE (141).
  TASA=$(grep -m1 -oE 'line-rate="[0-9.]+"' "$REPORT_DIR/Cobertura.xml" | grep -oE '[0-9.]+')
  PCT=$(awk -v t="$TASA" 'BEGIN { printf "%.1f", t * 100 }')
  if awk -v p="$PCT" -v u="$UMBRAL" 'BEGIN { exit !(p < u) }'; then
    echo "✘ $PREFIJO: cobertura combinada ${PCT} % < ${UMBRAL} %." >&2
    exit 1
  fi
  echo "✔ $PREFIJO: cobertura combinada ${PCT} % ≥ ${UMBRAL} %."
  if [ -f "$COVERAGE_DIR/report-adaptadores/Cobertura.xml" ]; then
    TASA_A=$(grep -m1 -oE 'line-rate="[0-9.]+"' "$COVERAGE_DIR/report-adaptadores/Cobertura.xml" | grep -oE '[0-9.]+')
    PCT_A=$(awk -v t="$TASA_A" 'BEGIN { printf "%.1f", t * 100 }')
    if awk -v p="$PCT_A" -v u="$UMBRAL" 'BEGIN { exit !(p < u) }'; then
      echo "✘ $PREFIJO: cobertura de los adaptadores ${PCT_A} % < ${UMBRAL} %." >&2
      exit 1
    fi
    echo "✔ $PREFIJO: cobertura de los adaptadores ${PCT_A} % ≥ ${UMBRAL} %."
  fi
fi
if $CI_MODE && [ -f "$COVERAGE_DIR/report-herramientas/Cobertura.xml" ]; then
  TASA_H=$(grep -m1 -oE 'line-rate="[0-9.]+"' "$COVERAGE_DIR/report-herramientas/Cobertura.xml" | grep -oE '[0-9.]+')
  PCT_H=$(awk -v t="$TASA_H" 'BEGIN { printf "%.1f", t * 100 }')
  if awk -v p="$PCT_H" -v u="$UMBRAL" 'BEGIN { exit !(p < u) }'; then
    echo "✘ $PREFIJO: cobertura de las herramientas ${PCT_H} % < ${UMBRAL} %." >&2
    exit 1
  fi
  echo "✔ $PREFIJO: cobertura de las herramientas ${PCT_H} % ≥ ${UMBRAL} %."
fi

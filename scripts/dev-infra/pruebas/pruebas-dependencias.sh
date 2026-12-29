#!/usr/bin/env bash
# Pruebas de la puerta de dependencias (`verify-local.sh deps`) con un `dotnet` FALSO en el PATH. Sin red y sin credenciales.
# Con la consola en español la puerta buscaba un texto que dotnet no escribe y daba verde con un paquete vulnerable.
# Uso (desde la raíz): bash scripts/dev-infra/pruebas/pruebas-dependencias.sh   (o: bash scripts/verify-local.sh scripts)
set -uo pipefail
RAIZ="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
TMP="$(mktemp -d -t xms-pruebas-deps.XXXXXX)"
trap 'rm -rf "$TMP"' EXIT
mkdir -p "$TMP/bin"
FALLOS=0

# ── Shim: responde como dotnet 10, en texto traducido o en JSON según se le pida ─────────────────────────────────────────────────────
cat >"$TMP/bin/dotnet" <<'SHIM'
#!/usr/bin/env bash
case " $* " in *" --format json "*) json=1 ;; *) json=0 ;; esac
sin='{ "version": 1, "projects": [
  { "path": "C:/x/Limpio.csproj" } ] }'
con='{
  "version": 1,
  "projects": [
    {
      "path": "C:/x/Limpio.csproj"
    },
    {
      "path": "C:/x/Afectado.csproj",
      "frameworks": [
        {
          "framework": "net10.0",
          "transitivePackages": [
            {
              "id": "YamlDotNet",
              "resolvedVersion": "13.0.1",
              "vulnerabilities": [
                {
                  "severity": "High",
                  "advisoryurl": "https://github.com/advisories/GHSA-r5w3-c3gf-w53h"
                }
              ]
            }
          ]
        }
      ]
    }
  ]
}'
problema='{ "version": 1, "problems": [ { "project": "C:/x/Limpio.csproj", "level": "error", "text": "No se encontró el archivo de recursos" } ],
  "projects": [ { "path": "C:/x/Limpio.csproj" } ] }'
case "$FAKE_CASO:$json" in
  limpio:1) echo "$sin" ;;
  limpio:0) echo 'El proyecto dado "Limpio" no tiene paquetes vulnerables según los orígenes actuales.' ;;
  vulnerable:1) echo "$con" ;;
  vulnerable:0)
    if [ "${DOTNET_CLI_UI_LANGUAGE:-es}" = en ]; then echo 'Project "Afectado" has the following vulnerable packages'
    else echo 'El proyecto "Afectado" tiene los paquetes vulnerables siguientes'; fi ;;
  problema:*) echo "$problema" ;;
  mudo:*) ;;
  caido:*) echo "error: 401 (Unauthorized)"; exit 1 ;;
esac
SHIM
chmod +x "$TMP/bin/dotnet"

# caso <descripción> <código esperado> <texto esperado> <caso del shim> <idioma>
caso() {
  local salida rc
  salida="$(PATH="$TMP/bin:$PATH" FAKE_CASO="$4" DOTNET_CLI_UI_LANGUAGE="$5" NuGetPackageSourceCredentials_unimar=falsa \
    bash "$RAIZ/scripts/verify-local.sh" deps 2>&1)"; rc=$?
  if [ "$rc" -eq "$2" ] && grep -qF -- "$3" <<<"$salida"; then
    echo "  [OK] $1 (código $rc)"
  else
    echo "  [X]  $1: esperado código $2 y «$3»; hubo código $rc"; sed 's/^/        /' <<<"$salida"; FALLOS=$((FALLOS + 1))
  fi
}

echo "verify-local.sh deps"
AVISO="Afectado.csproj: YamlDotNet 13.0.1 (High) https://github.com/advisories/GHSA-r5w3-c3gf-w53h"
caso "un paquete vulnerable bloquea con la consola en español y dice cuál es" 1 "$AVISO" vulnerable es
caso "un paquete vulnerable bloquea con la consola en inglés y dice cuál es" 1 "$AVISO" vulnerable en
caso "sin paquetes vulnerables pasa" 0 "sin paquetes vulnerables" limpio es
caso "un proyecto que dotnet no pudo revisar bloquea" 1 "no pudo revisar" problema es
caso "una salida vacía bloquea" 1 "no pudo revisar" mudo es
caso "un fallo de dotnet (401 del feed) bloquea" 1 "401" caido es

if [ "$FALLOS" -eq 0 ]; then echo "Pruebas de la puerta de dependencias: todo en verde."
else echo "Pruebas de la puerta de dependencias: $FALLOS fallida(s)."; exit 1; fi

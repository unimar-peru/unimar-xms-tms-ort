#!/usr/bin/env bash
# Infraestructura local de XMS: Kafka + SQL Server + OTel Collector + Tempo + Loki + Prometheus + Grafana.
# Uso (desde la raíz): bash scripts/dev-infra/dev-infra.sh up|down|status|logs [servicio]|reset|instancia
# Actúa SOLO sobre su instancia (XMS_DEV_INFRA_ID, D-054): sin id, la predeterminada `xms-dev` de siempre.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
# shellcheck source=lib-instancia.sh
source ./lib-instancia.sh
xms_instancia_resolver
C=(docker compose -f docker-compose.yml)
# shellcheck source=lib-esperas.sh
source ./lib-esperas.sh

# La contraseña de `sa` se genera al azar la primera vez y vive en scripts/dev-infra/.env (ignorado por git, S-43): nunca en el repositorio.
# SQL Server fija la clave de `sa` al inicializar su volumen (el de la instancia: compartido entre los worktrees que usan la misma, p. ej.
# la predeterminada `xms-dev`): si el volumen o el contenedor ya existen y no hay clave en .env, generar una nueva garantiza «Login failed»;
# y si hay clave pero no abre sesión, también. Se detecta ANTES de levantar y se aborta con la instrucción de `reset`; NUNCA se borra nada
# solo (D-053).
sql_preexistente() { docker volume inspect "$XMS_VOLUMEN_SQL" >/dev/null 2>&1 || docker inspect "$XMS_CONTENEDOR_SQL" >/dev/null 2>&1; }

clave_vigente() { [ -n "${XMS_SQL_SA_PASSWORD:-}" ] && printf '%s' "$XMS_SQL_SA_PASSWORD" || { grep -s '^XMS_SQL_SA_PASSWORD=' .env | cut -d= -f2-; }; }

verificar_clave_sql() {
  if [ -z "${XMS_SQL_SA_PASSWORD:-}" ] && ! grep -qs '^XMS_SQL_SA_PASSWORD=' .env && sql_preexistente; then
    echo "  ✘ Hay datos de SQL Server de una ejecución anterior (volumen o contenedor $XMS_DEV_PREFIJO-*) y este worktree no tiene clave en scripts/dev-infra/.env." >&2
    _aviso_reset; return 3
  fi
  [ "$(docker inspect -f '{{.State.Status}}' "$XMS_CONTENEDOR_SQL" 2>/dev/null)" = "running" ] || return 0
  local salida
  salida="$(docker exec "$XMS_CONTENEDOR_SQL" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$(clave_vigente)" -Q 'SELECT 1' 2>&1)" && return 0
  if printf '%s' "$salida" | grep -qi 'Login failed'; then
    echo "  ✘ SQL Server ya está en marcha y la clave de scripts/dev-infra/.env no abre sesión." >&2; _aviso_reset; return 3
  fi
  return 0   # otro error (arrancando, sin sqlcmd): no es una clave distinta; esperar_sql lo juzgará con su tope
}

asegurar_clave_sql() {
  if [ -z "${XMS_SQL_SA_PASSWORD:-}" ] && ! grep -qs '^XMS_SQL_SA_PASSWORD=' .env; then
    printf 'XMS_SQL_SA_PASSWORD=Xms-%s-aA1!\n' "$(head -c 64 /dev/urandom | od -An -tx1 | tr -d ' \n' | cut -c1-24)" >> .env
    chmod 600 .env
  fi
}

case "${1:-}" in
  up)
    verificar_clave_sql || exit $?
    asegurar_clave_sql
    "${C[@]}" up -d
    P="$(xms_prefijo_comando)"
    xms_instancia_resumen
    cat <<TXT
Listo:
  Kafka (host)  $XMS_KAFKA_BOOTSTRAP
  OTLP          $XMS_OTLP_GRPC_URL (gRPC) · $XMS_OTLP_HTTP_PORT (HTTP)   Tempo http://localhost:$XMS_TEMPO_PORT
  Grafana       http://localhost:$XMS_GRAFANA_PORT (admin/admin, o GRAFANA_ADMIN_*)
  Prometheus    http://localhost:$XMS_PROMETHEUS_PORT  Loki http://localhost:$XMS_LOKI_PORT
SQL Server    localhost:$XMS_SQL_PORT (sa; la clave está en scripts/dev-infra/.env)
Siguiente:    ${P}bash scripts/dev-infra/migrar-local.sh   (esquema)  ·  ${P}bash scripts/dev-infra/e2e-eco.sh   (eco de extremo a extremo)
TXT
    ;;
  down) "${C[@]}" down ;;
  status) "${C[@]}" ps -a ;;
  logs) shift; "${C[@]}" logs -f --tail=100 "$@" ;;
  reset) "${C[@]}" down -v ;;   # borra los datos de Kafka, SQL Server, Loki, Tempo, Prometheus y Grafana DE ESTA INSTANCIA
  instancia) xms_instancia_resumen ;;
  *) echo "Uso: bash scripts/dev-infra/dev-infra.sh up|down|status|logs [servicio]|reset|instancia" >&2; exit 1 ;;
esac

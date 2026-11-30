#!/usr/bin/env bash
# Aplica el esquema de XMS al SQL Server de dev-infra con el Migrator oficial (el mismo paso de despliegue).
# Uso (desde la raíz): bash scripts/dev-infra/migrar-local.sh [migrate|status]
# Contra el SQL Server de la instancia (XMS_DEV_INFRA_ID, D-054; sin id, la predeterminada en el puerto 1433).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
ENV_FILE="scripts/dev-infra/.env"
[ -f "$ENV_FILE" ] || { echo "Falta $ENV_FILE: ejecuta antes bash scripts/dev-infra/dev-infra.sh up" >&2; exit 1; }
# shellcheck source=lib-esperas.sh
source scripts/dev-infra/lib-esperas.sh   # carga también lib-instancia.sh y resuelve la instancia
# Sin SQL sano falla aquí, con causa y paso a seguir, y no con un error de login tardío del Migrator.
esperar_sql
PASS="$(grep '^XMS_SQL_SA_PASSWORD=' "$ENV_FILE" | cut -d= -f2-)"
ConnectionStrings__Xms="$(xms_cadena_sql "$PASS")"
export ConnectionStrings__Xms
exec dotnet run --project src/apps/xms-api/Unimar.Xms.Migrator -- "${1:-migrate}"

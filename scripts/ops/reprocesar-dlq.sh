#!/usr/bin/env bash
# Repite en su topic de origen las órdenes de la cola de errores de un adaptador (dlq.xms-<código>), con la MISMA clave y TODAS las
# cabeceras (ce_*, traceparent, baggage, transactionId) más la marca xms-replay (D-032). Envoltorio fino de la herramienta
# src/apps/xms-api/Unimar.Xms.Tools.DlqReplay: toda la lógica, los filtros y las validaciones viven allí.
#
# Por omisión SIMULA (--dry-run): lista lo que se repetiría sin publicar nada. Solo --ejecutar publica, y exige algún filtro.
#
# Uso (desde la raíz):  bash scripts/ops/reprocesar-dlq.sh --adaptador LGW-ORT-06 [filtros] [--ejecutar]
#                       bash scripts/ops/reprocesar-dlq.sh --ayuda
#
# La conexión a Kafka llega SOLO por entorno, nunca por argumento ni por archivo del repositorio (S-43):
#   Messaging__Kafka__BootstrapServers   (obligatoria)
#   Messaging__Kafka__SecurityProtocol   (Ssl por omisión; Plaintext exige Messaging__Kafka__AllowPlaintext=true, solo local)
#   Messaging__Kafka__SslCaLocation / SslCertificateLocation / SslKeyLocation / SslKeyPassword
# Contra el entorno local de scripts/dev-infra (9092 en la instancia predeterminada; con XMS_DEV_INFRA_ID, el puerto de Kafka que
# imprime `bash scripts/dev-infra/dev-infra.sh instancia`):
#   Messaging__Kafka__BootstrapServers=localhost:9092 Messaging__Kafka__SecurityProtocol=Plaintext Messaging__Kafka__AllowPlaintext=true \
#     bash scripts/ops/reprocesar-dlq.sh --adaptador ECO-TST-00
#
# Requisito: dotnet (SDK 10) y acceso al feed NuGet `unimar` para compilar la primera vez (ver src/NuGet.Config).
# Códigos de salida: 0 correcto, 1 uso incorrecto, 2 sin conexión, 3 fallo al leer o publicar.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
PROYECTO="src/apps/xms-api/Unimar.Xms.Tools.DlqReplay"

dotnet build "$PROYECTO" --configuration Release --nologo -v q >&2
exec dotnet run --no-build --no-launch-profile --configuration Release --project "$PROYECTO" -- "$@"

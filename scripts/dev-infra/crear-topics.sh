#!/usr/bin/env bash
# Crea (idempotente) los topics declarados en topics.txt.
set -euo pipefail
KT=/opt/kafka/bin/kafka-topics.sh
while IFS='|' read -r nombre particiones politica retencion; do
  [[ -z "${nombre// }" || "$nombre" == \#* ]] && continue
  cfg=(--config "cleanup.policy=$politica")
  [[ "$politica" == delete && -n "${retencion:-}" ]] && cfg+=(--config "retention.ms=$retencion")
  $KT --bootstrap-server "$BOOTSTRAP" --create --if-not-exists \
      --topic "$nombre" --partitions "$particiones" --replication-factor 1 "${cfg[@]}"
done < /topics.txt
$KT --bootstrap-server "$BOOTSTRAP" --list

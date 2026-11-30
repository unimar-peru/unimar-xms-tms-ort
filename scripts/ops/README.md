# scripts/ops — herramientas de operación de XMS

Herramientas que usa **operación de TI** sobre un entorno desplegado. No son parte del servicio `xms-api` ni del entorno de pruebas de [`dev-infra`](../dev-infra/README.md): cada una envuelve un proyecto de `src/apps/xms-api` donde vive la lógica y sus pruebas.

## `reprocesar-dlq.sh` — repetir órdenes de la cola de errores

Repite en su topic de origen (`sil.solicitud.evento`) las órdenes de `dlq.xms-<código>` con la **misma clave** y **todas las cabeceras** (`ce_*`, `traceparent`, `baggage` con el `transactionId`), más la marca `xms-replay` (ejecución, hora UTC y posición de origen). Decisión [D-032](../../DECISIONS.md#decisiones-locales); procedimiento y cuándo repetir en el [runbook](../../docs/05-entrega/runbook-xms-lgw-ort06.es.md) (4.2.1). Envuelve `Unimar.Xms.Tools.DlqReplay`.

```bash
# Simulacro (por omisión): lista lo que se repetiría, sin publicar nada
bash scripts/ops/reprocesar-dlq.sh --adaptador LGW-ORT-06 --erp-codigo ERP-123
# Ejecución real: exige --ejecutar y al menos un filtro
bash scripts/ops/reprocesar-dlq.sh --adaptador LGW-ORT-06 --erp-codigo ERP-123 --ejecutar
bash scripts/ops/reprocesar-dlq.sh --ayuda
```

| Opción | Efecto |
| :--- | :--- |
| `--adaptador <CÓDIGO>` | Obligatoria; un adaptador por ejecución, validado con `AdapterCode`. La cola de errores sale del código, no se escribe |
| `--orden`, `--erp-codigo` | Filtros por id de orden (la clave) y por `erpCodigo` del cuerpo; repetibles |
| `--desde-offset`, `--hasta-offset` | Rango de posiciones de la cola de errores, ambos extremos incluidos |
| `--desde`, `--hasta` | Rango de hora UTC (ISO 8601) según la marca del registro en la cola de errores |
| `--ejecutar` / `--dry-run` | Publica de verdad / simulacro (lo que ocurre por omisión); se excluyen |
| `--tope <n>` | Máximo de mensajes que repite la ejecución: 10 por omisión, 1000 como techo |
| `--registro <ruta>` | JSONL de lo repetido (por omisión `reprocesar-dlq-<ejecución>.jsonl`, solo con `--ejecutar`; ignorado por git) |

**Qué garantiza:** no borra ni modifica la cola de errores (la lee sin grupo de consumo del adaptador ni confirmar posiciones); publica mensaje a mensaje esperando la confirmación del bróker (`acks=all`, productor idempotente), así que conserva el orden por clave, y se detiene en el primero que no se confirma. Omite y cuenta por motivo lo que no se puede repetir con garantías (sin clave o cuerpo, veneno, `orderId` distinto de la clave, topic de origen ausente o ajeno). El registro lleva `orden`, `erpCodigo`, `transactionId` y posiciones: nunca el cuerpo, datos personales ni secretos.

**Conexión, solo por entorno** (las mismas variables que la API; nunca por argumento ni en el repositorio, S-43):

| Variable | Valor |
| :--- | :--- |
| `Messaging__Kafka__BootstrapServers` | Obligatoria |
| `Messaging__Kafka__SecurityProtocol` | `Ssl` por omisión; `Plaintext` exige `Messaging__Kafka__AllowPlaintext=true` (solo local) |
| `Messaging__Kafka__SslCaLocation`, `...SslCertificateLocation`, `...SslKeyLocation`, `...SslKeyPassword` | Certificados y clave por referencia al almacén de secretos del entorno |

Contra el entorno local de `dev-infra`: `Messaging__Kafka__BootstrapServers=localhost:9092 Messaging__Kafka__SecurityProtocol=Plaintext Messaging__Kafka__AllowPlaintext=true bash scripts/ops/reprocesar-dlq.sh ...` (9092 en la instancia predeterminada; con `XMS_DEV_INFRA_ID`, el puerto de Kafka que imprime `dev-infra.sh instancia`).

Salida: `0` correcto (también un simulacro o sin nada que repetir), `1` uso incorrecto, `2` sin conexión, `3` fallo al leer o publicar. Requiere `dotnet` (SDK 10) y acceso al feed NuGet `unimar` para compilar la primera vez.

**Pruebas:** unitarias (`Unimar.Xms.Tools.DlqReplay.Test`), con Kafka real (`Unimar.Xms.Tools.DlqReplay.IntegrationTest`: clave y cabeceras preservadas, `xms-replay`, simulacro sin publicar, tope, orden por clave y veneno) y de extremo a extremo con el simulador de LOGAWARE (`ReproceseDeLaColaDeErroresDeExtremoAExtremoTest` en `Unimar.Xms.Presentation.IntegrationTest`: la orden cae a la cola de errores, se restablece LOGAWARE, se repite y queda aplicada una sola vez).

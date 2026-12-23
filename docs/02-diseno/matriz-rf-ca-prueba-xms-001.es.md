# Matriz RF → CA → prueba de XMS (`LGW-ORT-06`)

> **Artefacto:** Matriz de trazabilidad de pruebas (documento de diseño)
> **Identificador:** `MTX-XMS-001`
> **Fase:** 2 — Diseño y Arquitectura
> **Alcance:** local
> **Estado:** Borrador
> **Versión:** 0.1.9
> **Plantilla canónica:** sin plantilla canónica
> **Deriva de:** [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md) y [plan de implementación](./plan-implementacion-xms-001.es.md) (Incremento 2, salida «matriz RF → CA → prueba»)

---

## Resumen ejecutivo

Cada uno de los 15 requisitos (RF-XMS) y de los 25 criterios de aceptación (CA-XMS) del PRD tiene **al menos una prueba que corre en el pre-push**. Las pruebas se prueban en cuatro niveles:

| Nivel | Qué prueba | Proyecto | Con qué |
| :--- | :--- | :--- | :--- |
| **Unitaria** | Una regla o una pieza sola (especificaciones, homologador, traductor, gestor de sesión, clasificador) | `Unimar.Xms.Adapters.Common.Test`, `Unimar.Xms.Adapters.Lgw.Test`, `Unimar.Xms.Adapters.Lgw.Ort06.Test`, `Unimar.Xms.Application.Test`, `Unimar.Xms.Domain.Test` | Dobles y reloj manual |
| **De contrato** | El cuerpo de ORT-06 contra el «Ejemplo de solicitud» del PDF v3 y contra su tabla de obligatorios, largos y formatos | `Unimar.Xms.Adapters.Lgw.Ort06.Test` (`TranslatorAndContractTest`) y `Unimar.Xms.Simulators.Logaware.Test` | Contrato ejecutable del simulador (`OrtContract`) |
| **Adaptador completo** | La tubería real de `LGW-ORT-06` contra el simulador por HTTP real, con el estado que el «tercero» deja | `Unimar.Xms.Adapters.Lgw.Ort06.Test` (`PipelineWithSimulatorTest`) | Simulador en proceso y reloj compartido |
| **De extremo a extremo** | Kafka, SQL Server y el host de XMS reales, con el simulador | `Unimar.Xms.Presentation.IntegrationTest` (`LogawareDeExtremoAExtremoTest`) y `Unimar.Xms.Infrastructure.IntegrationTest` | Testcontainers; sin Docker se saltan con el motivo |

**Estado de cierre: «100 % contra simulador, cierre condicional».** Las pruebas prueban la consistencia del adaptador consigo mismo y con el PDF v3; **no** prueban nada contra el sandbox real ni contra el Swagger de LogAware (D-005): la compuerta sigue pendiente (ver [§ Compuerta pendiente](#compuerta-pendiente-contraste-con-logaware)).

Los nombres de abajo son los de la clase y el método de prueba; `E2E` es `LogawareDeExtremoAExtremoTest`, `PIPE` es `PipelineWithSimulatorTest` y `ECO` es `EcoDeExtremoAExtremoTest` (la base del Incremento 1).

## Matriz CA → prueba

| CA-XMS | Prueba principal | Pruebas que la refuerzan |
| :--- | :--- | :--- |
| 001 | `E2E.Una_orden_de_SIL_llega_por_el_bus_se_envia_a_LOGAWARE_y_el_acuse_vuelve_con_el_numero_de_ORT_el_erpCodigo_y_el_localizador` (la orden entra solo por Kafka) | `ECO.Una_orden_nueva_se_correlaciona_y_publica_el_acuse_con_el_codigo_del_adaptador_y_el_localizador_adoptado`; `HealthEndpointsTest` (el host solo expone salud: no hay entrada directa de SIL) |
| 002 | `E2E.La_reentrega_con_el_mismo_ce_id_crea_una_sola_orden_en_LOGAWARE` | `PIPE.Un_reintento_del_mismo_mensaje_no_duplica_la_orden_en_LOGAWARE`; `ECO.La_reentrega_con_el_mismo_ce_id_no_repite_el_efecto_ni_el_acuse` |
| 003 | `E2E.Una_version_menor_a_la_aplicada_se_descarta_sin_llamar_a_LOGAWARE` | `OrderCorrelationTest` (Domain); `ECO.Una_version_igual_o_menor_a_la_aplicada_se_descarta_sin_acuse` |
| 004 | `RucAndValidatorTest.Cada_falta_rechaza_con_su_codigo_sin_llamar_a_nadie` (41 faltas) | `PIPE.Un_dato_obligatorio_vacio_no_llama_a_LOGAWARE_ni_inicia_sesion`; `E2E.Lo_que_no_cumple_se_rechaza_antes_de_llamar_y_el_rechazo_dice_el_motivo` (cantidad cero); `ValidationAndPrecheckStepsTest.Una_validacion_fallida_rechaza_sin_homologar_verificar_ni_llamar`; `E2E.Una_validacion_con_varios_fallos_los_publica_todos_a_la_vez_con_origen_y_conserva_codigo_y_motivo` (origen `xms-validation`, errores con campo, `reasonCode` y `reason` conservados); `RucAndValidatorTest.El_rechazo_lista_todas_las_faltas_juntas_y_no_solo_la_primera`; `PIPE.Una_validacion_o_una_homologacion_fallida_declara_su_origen`; `ValidationAndPrecheckStepsTest.Una_validacion_con_varios_errores_los_lleva_todos_en_el_rechazo`; `XmsMessagingTest.El_rechazo_se_serializa_con_origen_errores_y_los_campos_de_siempre` (contrato JSON); `RejectionOriginTest`; `SpecificationTest.El_resumen_conserva_cada_hallazgo_con_su_campo_y_el_orden` |
| 005 | `PIPE.Un_RUC_valido_que_no_existe_en_LOGAWARE_se_rechaza_por_CLI_01_sin_llamar_a_ORT_06` | `PIPE.Un_RUC_con_digito_verificador_invalido_no_llama_a_ninguna_API`; `RucAndValidatorTest.El_RUC_exige_once_digitos_y_digito_verificador`; `CustomerDirectoryTest`; `E2E.Lo_que_no_cumple...` (RUC inválido y RUC inexistente) |
| 006 | `HomologatorTest.Sin_equivalencia_la_orden_no_se_envia_y_el_rechazo_dice_cual_falta` (cinco catálogos) | `HomologatorTest.Un_lugar_no_proyectado_desde_MDM_no_se_envia`; `HomologatorTest.Todas_las_faltas_de_equivalencia_se_listan_juntas`; `E2E.Un_codigo_sin_equivalencia_dice_cual_falta_en_el_rechazo`; `HomologacionSqlServerTest.Lo_dado_de_baja_lo_de_otro_adaptador_el_otro_catalogo_y_otras_mayusculas_no_tienen_equivalencia`; `HomologatorTest.Todas_las_faltas_de_equivalencia_se_listan_juntas` (tres errores con su campo); `E2E.Lo_que_no_cumple_se_rechaza_antes_de_llamar...` (origen `xms-homologation`) |
| 007 | `E2E.El_nombre_y_la_direccion_de_cada_lugar_llegan_a_LOGAWARE_exactamente_iguales_a_las_semillas_en_cada_envio` | `HomologatorTest.El_nombre_y_la_direccion_de_un_lugar_llegan_exactamente_iguales_en_cada_envio`; `HomologacionSqlServerTest.Los_lugares_vigentes_vuelven_con_nombre_y_direccion_exactos_y_los_dados_de_baja_no`; `HomologatorTest.Un_valor_homologado_que_no_cabe_en_LOGAWARE_se_rechaza_y_nunca_se_trunca` |
| 008 | `TranslatorAndContractTest.El_alta_lleva_el_erpCodigo_de_la_solicitud_y_nunca_numero_de_contenedor_ni_precintos` | `E2E.Una_orden_de_SIL_llega_por_el_bus...` (LOGAWARE la recibe una sola vez); `TranslatorAndContractTest.El_cuerpo_traducido_cumple_los_obligatorios_largos_y_formatos_de_ORT_06` |
| 009 | `E2E.Un_cambio_se_reenvia_completo_con_la_misma_clave_y_LOGAWARE_actualiza_sin_crear_otra` | `TranslatorAndContractTest.Reenviar_la_misma_orden_produce_exactamente_el_mismo_cuerpo_con_la_misma_clave`; `TranslatorAndContractTest.Un_cambio_en_SIL_viaja_completo_con_la_misma_clave`; `PIPE.Reenviar_la_misma_clave_actualiza_la_orden_y_no_crea_otra` |
| 010 | `E2E.La_anulacion_llega_a_LOGAWARE_como_C_de_la_misma_orden_con_su_motivo` | `TranslatorAndContractTest.La_anulacion_C_lleva_la_clave_el_cliente_y_el_motivo_en_notas`; `PIPE.La_anulacion_C_llega_a_la_misma_orden_y_la_anula` |
| 011 | `PIPE.Con_el_token_vencido_en_el_servidor_XMS_se_autentica_de_nuevo_y_la_orden_se_envia_sin_que_nadie_lo_note` | `PIPE.Con_el_reloj_comprimido_la_sesion_se_renueva_antes_de_vencer_a_los_15_minutos`; `SessionTokenProviderTests.La_sesion_se_renueva_a_los_RenewAfter` (shell `Sessions`, D-047); `E2E.Con_el_token_vencido_en_LOGAWARE_XMS_se_autentica_de_nuevo_una_vez_y_la_orden_se_envia` |
| 012 | `PIPE.Varias_ordenes_a_la_vez_con_la_sesion_por_renovar_hacen_un_solo_inicio_de_sesion` | `ApiClientTest.Varias_llamadas_a_la_vez_con_el_token_vencido_hacen_un_solo_inicio_de_sesion_de_recuperacion`; `SessionTokenProviderTests.N_llamadas_concurrentes_hacen_un_solo_inicio_de_sesion` (shell `Sessions`) |
| 013 | `ApiClientTest.Con_el_token_vencido_se_autentica_de_nuevo_una_vez_y_repite_con_el_mismo_erpCodigo_sin_duplicar` | `ApiClientTest.Si_el_error_de_autenticacion_persiste_tras_volver_a_autenticarse_es_falla_tecnica_con_un_solo_reintento`; `ApiClientTest.Si_LOGAWARE_avisa_de_la_sesion_invalida_solo_con_texto_tambien_se_recupera`; `PIPE.Si_el_token_vence_antes_de_la_renovacion_proactiva_la_recuperacion_reactiva_lo_cubre` |
| 014 | `PIPE.Un_reintento_del_mismo_mensaje_no_duplica_la_orden_en_LOGAWARE` | `LogawareSimulatorTest.Reenviar_el_mismo_erpCodigo_actualiza_y_no_crea_otra_orden`; `E2E.La_reentrega_con_el_mismo_ce_id...` |
| 015 | `E2E.Una_orden_de_SIL_llega_por_el_bus...` (acuse con n.° de ORT, `erpCodigo` y localizador) | `OrderProcessorTest.Una_orden_nueva_abre_la_correlacion_la_acepta_y_deja_el_acuse_en_el_outbox` |
| 016 | `E2E.Una_aceptacion_sin_numero_de_ORT_se_publica_igual_con_ORT_nula_y_se_cuenta` | `PIPE.Una_aceptacion_sin_numero_de_ORT_se_acepta_igual_y_deja_constancia`; `PIPE.Una_aceptacion_isSuccess_sin_numero_publica_ORT_nula`; `GatewayNumberTest.Una_aceptacion_isSuccess_sin_numero_es_aceptacion_con_ORT_nula`; `GatewayNumberTest.El_numero_se_lee_de_ortNumero_en_la_raiz`; `OrderMovementLogTest.Una_aceptacion_de_la_que_no_se_conoce_el_numero_avisa_y_se_cuenta`; `OrderMovementLogTest.Un_reenvio_aceptado_sin_repetir_el_numero_ya_conocido_no_avisa_ni_se_cuenta`; `OrderProcessorTest.Una_aceptacion_sin_numero_de_ORT_se_correlaciona_y_se_publica_igual_con_el_numero_vacio`; `OrderCorrelationTest.Una_aceptacion_sin_numero_cuenta_y_conserva_el_numero_que_ya_habia` |
| 017 | `E2E.Un_rechazo_de_negocio_de_LOGAWARE_se_publica_con_sus_errores_y_no_se_reintenta` | `E2E.Un_cambio_sobre_una_orden_ya_planificada_se_rechaza_sin_reintento`; `PIPE.Un_cambio_o_una_anulacion_sobre_una_orden_ya_planificada_se_rechaza_con_su_codigo_y_sin_reintento`; `ReplyReaderTest` (clasificación por código y por texto); `PIPE.Un_rechazo_de_negocio_de_LOGAWARE_vuelve_con_sus_errores_y_no_se_reintenta` (origen `provider`, `errores[]` traducidos); `E2E.Un_rechazo_de_negocio_de_LOGAWARE...` (cuerpo publicado con `origin` y `errors[]`); `ECO.Un_rechazo_se_publica_como_rechazada...` (el eco declara `provider`) |
| 018 | `E2E.Una_falla_tecnica_que_se_recupera_sigue_normal_con_la_misma_clave` | `PIPE.Una_falla_tecnica_que_se_recupera_acepta_en_el_siguiente_intento_con_la_misma_clave`; `PIPE.Una_falla_5xx_es_indisponibilidad_de_infraestructura`; `PIPE.Un_tiempo_agotado_es_indisponibilidad` |
| 019 | `E2E.Con_LOGAWARE_caido_el_circuito_se_abre_la_orden_va_a_la_DLQ_con_alerta_y_el_flujo_se_retoma_cuando_responde` | `AdapterCircuitBreakerTest` (Infrastructure); `ECO.Con_el_tercero_caido_el_circuito_se_abre_y_la_orden_va_a_la_DLQ_como_fallo_de_infraestructura` |
| 020 | `E2E.Una_respuesta_que_no_se_puede_interpretar_se_reintenta_en_sitio_y_agotado_el_techo_va_a_la_DLQ` | `E2E.Con_LOGAWARE_caido...` (DLQ con su clave); `ECO.Un_fallo_de_la_orden_se_reintenta_en_sitio_y_agotado_el_techo_va_a_la_DLQ`; alerta `XmsDlqConMensajes` en `scripts/dev-infra/prometheus/alertas-xms.yml` |
| 021 | `E2E.Una_orden_de_SIL_llega_por_el_bus...` (fila de correlación con localizador, `erpCodigo`, n.° de ORT y código del adaptador) | `CorrelacionSqlServerTest.Una_correlacion_aceptada_vuelve_con_todos_sus_valores` |
| 022 | `E2E.El_rastro_de_la_orden_se_filtra_por_codigo_familia_y_sistema_y_no_lleva_credenciales_ni_tokens` | `PIPE.La_traza_lleva_el_adaptador_y_las_llamadas_internas_LO_01_y_CLI_01_filtrables_por_prefijo` |
| 023 | `E2E.Una_orden_de_SIL_llega_por_el_bus...` (el localizador se adopta, no se regenera y vuelve con el acuse) | `ECO.Una_orden_nueva_se_correlaciona_y_publica_el_acuse_con_el_codigo_del_adaptador_y_el_localizador_adoptado` |
| 024 | `E2E.Una_respuesta_que_no_se_puede_interpretar...` (una sola línea de error, con `stage` y `probableCause`) | `StageEnricherTest`; `PIPE.Un_fallo_deja_la_etapa_en_la_excepcion_para_la_unica_linea_de_error_del_borde`; `ValidationAndPrecheckStepsTest.Un_fallo_deja_la_etapa_donde_ocurrio_para_la_linea_de_error_del_borde` |
| 025 | `PIPE.El_enlace_con_la_orden_es_el_erpCodigo_y_el_numero_de_ORT_y_nunca_el_transactionId` | `E2E.Una_orden_de_SIL_llega_por_el_bus...` (el cuerpo que recibe LOGAWARE no lleva el localizador) |

## Matriz RF → CA

| RF-XMS | CA-XMS | Paso del plan | Pruebas |
| :--- | :--- | :--- | :--- |
| 001 Consumir eventos de SIL | 001, 002 | Incremento 1 y 2c | CA 001 y 002 |
| 002 Descartar versión menor | 003 | Incremento 1 | CA 003 |
| 003 Validar antes de llamar | 004, 005 | 2a | CA 004 y 005 |
| 004 Homologar ubicaciones y catálogos | 006, 007 | 2a | CA 006 y 007 |
| 005 Traducir alta y reenvío | 008, 009 | 2b | CA 008 y 009 |
| 006 Traducir anulación | 010 | 2b | CA 010 |
| 007 Autenticarse con LO-01 | 011, 012, 013 | 2c | CA 011, 012 y 013 |
| 008 Llamar sin duplicar | 002, 014, 025 | 2c | CA 002, 014 y 025 |
| 009 Publicar acuse | 015, 016 | 2d | CA 015 y 016 |
| 010 Publicar rechazo | 017 | 2d | CA 017 |
| 011 Reintentar con espera creciente | 013, 018 | 2d | CA 013 y 018 |
| 012 Circuit breaker | 019 | 2d | CA 019 |
| 013 Cola de errores con alerta | 020 | 2d | CA 020 |
| 014 Correlacionar cada orden | 021, 022 | 2d | CA 021 y 022 |
| 015 Seguir cada operación de extremo a extremo | 022, 023, 024, 025 | 2d | CA 022, 023, 024 y 025 |

## Reglas de diseño y seguridad con su prueba

| Regla | Prueba |
| :--- | :--- |
| El núcleo no contiene ningún tipo de LOGAWARE (plan) | `CapasTest.El_nucleo_no_contiene_ningun_tipo_ni_espacio_de_nombres_de_LOGAWARE` |
| Un adaptador solo depende de Application o de la pieza común de su sistema; las piezas comunes dependen en cadena hacia Application | `CapasTest.Un_adaptador_depende_de_un_solo_proyecto_Application_o_la_pieza_comun_de_su_sistema_y_ninguna_capa_interna_lo_conoce`; `CapasTest.Las_piezas_comunes_dependen_en_cadena_hacia_Application_y_ninguna_capa_interna_las_conoce` |
| Los adaptadores no traen EF, Kafka, ASP.NET, Polly ni Serilog | `CapasTest.Los_adaptadores_y_sus_piezas_comunes_no_traen_tecnologia_de_infraestructura` |
| El simulador no entra al producto (no cuelga de ninguna capa y solo lo usan pruebas) | `CapasTest.El_simulador_de_LOGAWARE_no_depende_de_ninguna_capa_y_solo_lo_usan_las_pruebas` |
| Todo adaptador registrado tiene su fila y su código sale del nombre del proyecto (D-006) | `AdaptadoresRegistradosTest` |
| Sin secretos en logs, trazas ni mensajes de error (S-34, S-43, RNF-XMS-07) | `PIPE.Ni_el_token_ni_las_credenciales_aparecen_en_los_registros_ni_en_los_mensajes_de_error`; `E2E.El_rastro_de_la_orden...`; `TransportAndAuthTest` (mensajes sin token ni credencial) |
| Credenciales solo por referencia (`env:`, `file:`), nunca por valor | `OptionsAndSecretsTest`; `ConfiguracionDeLogawareTest.Las_credenciales_del_archivo_son_referencias_y_nunca_valores`; `ConfiguracionDeLogawareTest.Ningun_archivo_de_configuracion_que_viaja_contiene_una_credencial_en_claro` |
| El adaptador está apagado por omisión y falla al encenderse con una configuración inválida | `ModuleTest` |
| Las llamadas a LOGAWARE se limitan con el limitador de la shell `Resilience` (GCRA, D-045), uno por adaptador: la ráfaga no supera el límite, la llamada espera su turno en orden, el tope de espera falla como indisponibilidad transitoria sin tocar el circuito, y un 429 pausa con `Retry-After` en segundos o fecha (D-033; valores propuestos, por confirmar con LogAware, SP-XMS-10) | `RateLimiterTest` (ráfaga, ventanas, orden, tope, pausa, cancelación, opciones y métricas con reloj controlado); `RateLimitedTransportTest` (la espera no es muestra del circuito ni consume el plazo HTTP, `Retry-After`); `ConfiguracionDeLogawareTest` (JSON y YAML); `E2E.LogawareLimitador...Una_rafaga_de_sesenta_ordenes...` y `...Un_429_con_Retry_After_pausa_a_todos_los_llamadores...` (ritmo medido en el simulador); `LogawareSimulatorTest` (escenario `429`) |
| Una orden hace hasta 4 llamadas y tiene un tope de tiempo total: el plazo del manejador cubre el menor entre `OrderTimeout` y (`MaxWait` + `CallTimeout`) × llamadas por orden, al vencer el tope la orden falla como indisponibilidad reintentable sin dejar el manejador vencido, y el host no arranca con valores incoherentes (D-035; `OrderTimeout` de 90 s es propuesta, por medir) | `HandlerTimeoutPolicyTest` (producto, mínimo, borde, mensaje); `OrderDeadlineTest` (reloj manual) y `OrderPipelineDeadlineTest`; `AdapterSettingsTest` (`OrderTimeout` > 0); `ModuleTest` y `EchoAdapterTest` (llamadas por orden); `HandlerTimeoutGuardTest`; `ConfiguracionDePlazosTest`; `PIPE.Con_el_tercero_lento_la_orden_vence_por_su_tope_total...`; E2E `e2e-lgw-ort06.sh` (caso `LENTA`, sin vencimiento del manejador) |
| Cada adaptador consume en UN solo proceso a la vez: quien no toma el candado de líder (`sp_getapplock`, sesión, conexión dedicada) espera sin consumir y reintenta; si el líder cae o pierde el candado deja de consumir en un latido (4 s como máximo) y la espera asume tras el relevo; sin Kafka el consumo sigue inerte y sin candado; el indicador `leadership.held` y el contador `leadership.acquire.attempts` de la shell llevan el recurso `xms:leader:<código>` (D-036, D-046, D-048; los intervalos de 10 s, 2 s y 2 s son propuesta, por medir; P-04 sigue abierto, por eso solo un líder) | las de la elección y del candado de la shell `Leadership` (28 con reloj controlado: toma, espera, relevo, pérdida, readquisición, fallos, parada, métricas; D-046); `AdapterSettingsTest` (valores y validación de `Leader`) y `AdapterNamingTest` (recurso por adaptador); `LeaderGatedConsumersTest` (inerte sin Kafka y sin candado, no arranca consumidor con el candado ocupado, retira el anfitrión del bloque, un grupo por adaptador, un servicio nuevo por mandato, opciones de la elección por adaptador, elección dispuesta y fuera de la métrica `leadership.held` al parar); `HandlerTimeoutGuardTest` (el guardián va antes que el consumo); `DosReplicasDeExtremoAExtremoTest` (Kafka y SQL Server reales con dos hosts: un solo miembro en el grupo y relevo sin acuses duplicados); E2E `e2e-lgw-ort06.sh` (paso 8: dos procesos y `kill -9` de la líder) |
| Las citas son instantes con zona: sin offset (`Z` o `±hh:mm`) o solo con fecha se rechazan con el campo y nunca se leen en la zona del servidor (D-038); el resultado no depende de `TZ` | `CitasConZonaTest` (corre igual con `TZ=UTC` y `TZ=Pacific/Auckland`) |
| Peso y volumen estimados (por cantidad) caben en NUMERIC(12,2) y (8,2); los códigos de SIL tienen tope de 64 y un rechazo cita como máximo 64 caracteres del valor (D-038) | `EstimadosAcotadosTest`; `CodigosDeSilAcotadosTest` |
| Con adaptadores encendidos y sin Kafka el host no arranca (salvo `Xms:AllowInertConsumer`, que advierte); las opciones inválidas, `http` fuera de loopback y las rutas no relativas fallan al arrancar con su clave (D-038) | `KafkaRequiredGuardTest`; `ArranqueYDisponibilidadTest`; `AdapterSettingsTest`; `OpcionesDeOrt06Test`; `OptionsAndSecretsTest` |
| `GET /health/ready` comprueba la base y, si hay Kafka, su metadata (caché de 12 s), responde 503 con el nombre de lo que falla y no mira a LOGAWARE ni al líder (D-038) | `ReadinessCheckerTest`; `ReadinessProbesTest`; `ArranqueYDisponibilidadTest`; `ECO.Con_la_base_y_Kafka_reales_arriba_la_sonda_de_disponibilidad_responde_200` |
| Una redirección del tercero (307, 308, 302) no reenvía el token ni las credenciales a otro host (D-038) | `RedireccionesTest` |
| Los esquemas de homologación no tienen claves foráneas (UMS-087) | `ModeloTest.Las_tablas_de_homologacion_viven_en_su_propio_esquema_sin_claves_foraneas`; `MigracionTest.Ninguna_clave_foranea_cruza_de_esquema` |
| Cada campo enviado a ORT-06 existe en el esquema del Swagger y están sus obligatorios | `TranslatorAndContractTest.Todo_campo_enviado_existe_en_el_esquema_del_Swagger_y_estan_sus_obligatorios`; `CamposDeLaVersionActualizadaTest.Todo_campo_que_se_envia_con_todo_lo_nuevo_existe_en_el_esquema_del_Swagger` |
| ORT-06 recibe una orden plana (sin `cabecera`) con `cargas`, `localRecojos`, `lugarEntregas`, `planes` y `localRecojoLongitud` | `TranslatorAndContractTest.El_cuerpo_de_ORT_06_es_un_objeto_plano_sin_cabecera`; `GatewayNumberTest.La_orden_va_por_POST_a_TransportOrder_06_bajo_el_prefijo_de_la_URL_base` |
| Las rutas conservan el prefijo de la URL base (`/test-api`) | `OptionsAndSecretsTest.Las_rutas_conservan_el_prefijo_de_la_URL_base`; `CustomerDirectoryTest.CLI_01_va_por_GET_con_el_identificador_en_el_cuerpo_y_conserva_el_prefijo_de_la_URL_base` |
| LO-01 real: `PUT` a su URL absoluta con `UserName`, `Password` y `CompanyCode`; vigencia del `exp` del JWT; enfriamiento tras un rechazo de credenciales (la cuenta se bloquea por intentos) | `TransportAndAuthTest.El_login_va_por_PUT_a_su_URL_absoluta_y_no_a_la_URL_base`; `TransportAndAuthTest.La_vigencia_del_token_sale_del_exp_del_JWT`; `TransportAndAuthTest.Un_login_con_Successful_falso_es_rechazo_y_suspende_los_inicios_durante_el_enfriamiento`; `TransportAndAuthTest.Un_5xx_del_login_no_activa_el_enfriamiento`; `OptionsAndSecretsTest.Configuracion_con_BaseUrl_local_y_LoginUrl_remota_es_invalida`; `OptionsAndSecretsTest.CompanyCodeRef_debe_ser_referencia` |
| Sobre real `{errors, data, isSuccess}`: 2xx con `isSuccess` falso es rechazo de negocio; 2xx sin `isSuccess`, sin clasificar | `ReplyReaderTest.Un_200_con_isSuccess_falso_es_rechazo_de_negocio_con_sus_errors`; `ReplyReaderTest.Un_200_sin_isSuccess_queda_sin_clasificar` |
| CLI-01 por `GET` con `identificador`: `data` vacía = no existe, `data` objeto o lista, solo cuenta el mismo identificador; PRO-01 por `GET` sin cuerpo filtra por `identificador`; un 404 es indisponibilidad | `CustomerDirectoryTest.CLI_01_con_data_vacia_significa_que_el_cliente_no_existe`; `CustomerDirectoryTest.CLI_01_tolera_data_como_objeto_o_lista`; `CustomerDirectoryTest.CLI_01_no_da_por_existente_un_elemento_con_otro_identificador`; `CarrierDirectoryTest.PRO_01_va_por_GET_sin_cuerpo_y_filtra_por_identificador` |
| Guarda de `Uat` y `Production` con LOGAWARE encendido: `LoginUrl` presente y no local; `CompanyCodeRef` como referencia | `ManagedEnvironmentGuardTest.LOGAWARE_encendido_sin_LoginUrl_se_rechaza`; `ManagedEnvironmentGuardTest.LoginUrl_apuntando_a_la_propia_maquina_o_a_un_simulador_se_rechaza`; `ManagedEnvironmentGuardTest.Sin_CompanyCodeRef_o_con_el_valor_en_claro_se_rechaza`; `ManagedEnvironmentGuardTest.El_host_real_de_Uat_y_Production_con_LoginUrl_local_no_arranca` |
| XMS arma siempre dos tramos (D-052): el 1 lleva «Contenedor {ISO} Vacio», el 2 «Contenedor {ISO} Lleno», una línea por tipo y clase de contenedor, y `cargas[]` es la suma por nombre de los tramos (D-069) | `TranslatorAndContractTest.La_plantilla_de_exportacion_FCL_arma_dos_recojos_dos_entregas_y_dos_tramos`; `TranslatorAndContractTest.La_cabecera_lleva_la_carga_vacia_del_tramo_1_y_la_llena_del_tramo_2_por_tipo_de_contenedor`; `CargaPorTramoTest.Lo_repartido_en_los_tramos_suma_el_total_de_cada_carga`; `CargaPorTramoTest.Dos_lineas_del_mismo_tipo_viajan_como_una_sola_carga_sumada` |
| El lleno pesa lo declarado o lo estimado por tipo y el vacío, el `EmptyWeightKg` del tipo o, si no está configurado, lo mismo que el lleno; un tipo sin ficha se rechaza antes de llamar a LOGAWARE (R-05, D-070) | `CargaPorTramoTest.El_peso_declarado_en_la_orden_es_el_del_lleno_y_el_vacio_usa_el_configurado_o_ese_mismo`; `CargaPorTramoTest.Un_tipo_sin_ficha_se_rechaza_antes_de_llamar_a_LOGAWARE_por_peso_y_por_volumen`; `ConfiguracionDeLogawareTest.El_archivo_trae_por_contenedor_la_tara_y_la_carga_maxima_que_dio_el_negocio` |
| De «Datos adicionales» viajan solo la aduana (`dato01`), por puerto de embarque, y el régimen (`dato02`), por tipo de operación, con los códigos de la configuración; los demás se activan por configuración (R-10) | `AduanaYRegimenTest.Una_exportacion_lleva_solo_la_aduana_del_puerto_de_embarque_con_su_cero_y_el_regimen_40`; `AduanaYRegimenTest.Un_expediente_de_la_sede_Callao_que_embarca_por_Paita_lleva_la_aduana_de_Paita`; `AduanaYRegimenTest.El_puerto_se_busca_sin_distinguir_mayusculas_y_un_lugar_propio_usa_la_aduana_de_su_puerto`; `TranslatorAndContractTest.Por_omision_solo_viajan_la_aduana_y_el_regimen`; `TranslatorAndContractTest.Otro_dato_adicional_se_activa_solo_con_la_configuracion_y_se_puede_no_enviar_ninguno`; `ConfiguracionDeLogawareTest.El_archivo_trae_la_aduana_de_los_dos_puertos_de_embarque_y_el_regimen_de_la_exportacion`; `ConfiguracionDeLogawareTest.El_archivo_envia_la_aduana_y_el_regimen_una_sola_vez_y_el_entorno_puede_anadir_otro_dato`; `E2E.Una_orden_de_SIL_llega_por_el_bus...` (el cuerpo que recibe el simulador) |
| Un puerto sin aduana o una operación sin régimen configurados se rechazan antes de llamar a LOGAWARE, solo si ese dato se envía; con esas opciones inválidas o vacías XMS no arranca | `AduanaYRegimenTest.Un_puerto_sin_aduana_configurada_se_rechaza_antes_de_llamar_a_LOGAWARE_nombrando_el_puerto`; `AduanaYRegimenTest.Una_operacion_sin_regimen_configurado_se_rechaza_antes_de_llamar_a_LOGAWARE`; `AduanaYRegimenTest.Un_puerto_sin_aduana_no_rechaza_la_orden_si_la_aduana_no_se_envia`; `RucAndValidatorTest.Cada_falta_rechaza_con_su_codigo_sin_llamar_a_nadie`; `OpcionesDeOrt06Test` |
| El simulador rechaza, como LOGAWARE, la orden cuya carga repartida en los tramos no suma `cargas[]` | `ContratoDeLaVersionActualizadaTest.Lo_repartido_que_no_suma_el_total_de_la_carga_se_rechaza_con_el_mensaje_de_LOGAWARE`; `ContratoDeLaVersionActualizadaTest.Las_dos_formas_que_LOGAWARE_acepto_en_UNITST_se_aceptan` |
| La plantilla de tramos la elige la Factory y se exige exactamente una: sin plantilla, rechazo previo que nombra el tipo; con dos, falla de configuración; cada plantilla tiene su regla y su registro; validación y Factory coinciden (D-052) | `RouteTemplateSelectionTest` |
| Campos de la v0.2: transportista, temperatura solo con refrigeración, presupuesto como lista con indicadores de texto (vacío si no hay valor), `dctoRef`; `paquetes[]` y lo «No soportado» no se envían | `CamposDeLaVersionActualizadaTest` (`El_presupuesto_configurado_viaja_como_lista_con_solo_lo_configurado`) |
| El contrato ejecutable (esquema del Swagger incrustado en el simulador) acepta el ejemplo UNITST y rechaza campos desconocidos, obligatorios ausentes, tipos, largos y máximos; el simulador sirve las APIs bajo `/test-api`, el login en la raíz y exige `CompanyCode` | `ContratoDeLaVersionActualizadaTest.El_simulador_rechaza_un_campo_que_no_existe_en_el_Swagger` y demás (en `Simulators.Logaware.Test`); `LogawareSimulatorTest.El_simulador_sirve_las_APIs_bajo_test_api_y_el_login_en_la_raiz`; `LogawareSimulatorTest.El_login_del_simulador_exige_CompanyCode_y_responde_200_con_Successful_falso` |

## Resultado medido de la verificación local

Medido con `bash scripts/verify-local.sh prepush` (secretos, solución completa, dependencias, build con analizadores como error, pruebas y cobertura) sobre la rama del incremento; ninguna prueba se saltó, así que las de Docker corrieron.

| Proyecto de prueba | Pruebas |
| :--- | ---: |
| `Unimar.Xms.Domain.Test` | 105 |
| `Unimar.Xms.Application.Test` | 228 |
| `Unimar.Xms.Infrastructure.Test` | 111 |
| `Unimar.Xms.Infrastructure.IntegrationTest` (SQL Server real; incluye 8 del candado de líder) | 34 |
| `Unimar.Xms.Adapters.Common.Test` | 7 |
| `Unimar.Xms.Adapters.Lgw.Test` | 253 |
| `Unimar.Xms.Adapters.Lgw.Ort06.Test` | 329 |
| `Unimar.Xms.Adapters.Eco.Tst00.Test` | 21 |
| `Unimar.Xms.Simulators.Logaware.Test` | 70 |
| `Unimar.Xms.Migrator.Test` | 15 |
| `Unimar.Xms.Presentation.IntegrationTest` (incluye los de extremo a extremo de `LGW-ORT-06` y 1 de dos réplicas, con Kafka y SQL Server reales) | 244 |

El recuento de `Adapters.Lgw.Ort06.Test` es el medido el 2026-12-23, con el proyecto por separado. Los de `Simulators.Logaware.Test` y `Presentation.IntegrationTest` son los medidos el 2026-11-23 tras la v0.2 de ORT-06 (D-052), cada proyecto por separado y con Docker en marcha; el resto de filas y la cobertura son los del último `prepush` completo.

Cobertura de líneas: **98,0 %** combinada (Domain, Application y adaptadores) y **98,9 %** solo sobre los adaptadores, frente al mínimo del 80 % ([D-007](../../DECISIONS.md#decisiones-locales) y [D-025](../../DECISIONS.md#decisiones-locales)). El desglose por proyecto está en el informe de `coverage-dotnet.sh`. No se mide el simulador, `Infrastructure` ni `Presentation`, como hasta hoy. El E2E local con `dev-infra` (`scripts/dev-infra/e2e-lgw-ort06.sh`) también quedó en verde con sus 33 comprobaciones (incluye el caso `LIMITE`: 429 con `Retry-After` y, en el paso 8, dos procesos con `kill -9` de la líder).

## Compuerta pendiente: contraste con LogAware

Lo que **no** queda verificado y por qué (no es un fallo: es lo que el simulador no puede demostrar):

| Pendiente | Qué haría falta | Dónde está marcado como propuesta |
| :--- | :--- | :--- |
| ~~Las rutas de LO-01 y CLI-01, el cuerpo de inicio de sesión y el campo del token~~ | **Cerrado el 2026-12-18** con el Swagger de test-api y una prueba en vivo de solo lectura (contrato 0.10.0) | — |
| El umbral y la forma del bloqueo de la cuenta en LO-01, y qué responde LOGAWARE con un token vencido (401 sin cuerpo según el Swagger) | La aclaración de LogAware; no se prueba contra la cuenta real para no bloquearla | `LogawareSessionOptions.RejectedLoginCooldown`, `LogawareErrorCatalog`, simulador (`LockAfterFailedLogins`) |
| Si ORT-06 devuelve siempre el número de ORT, también al reenviar y al anular (en UNITST llegó en la raíz al aceptar un alta, como `ortNumero`, y XMS lo lee de ahí; el Swagger documenta solo `isSuccess`) y su catálogo de errores (B-08, B-15) | La aclaración de LogAware | `LogawareReplyReader`, `Ort06ErrorRules`, `Ort06Gateway` |
| Las posiciones `dato03` a `dato19` de «Datos adicionales», hoy apagadas (B-01, G-070), si la anulación «C» exige la cabecera completa, los códigos ERP de tipo y categoría de carga (nulos en UNITST) y si los lugares se reconocen por nombre | La aclaración de LogAware | `AdditionalDataMapper`, `CancelTranslation`, semilla UNITST, `ExportFclTemplate` |
| La forma de `data` en los eventos de SIL | El modelo de datos de SIL (B-04) | `SilOrderData` |
| El límite real de llamadas de LOGAWARE, si responde 429 y si envía `Retry-After` (segundos o fecha) | La respuesta de LogAware (SP-XMS-10) | `LogawareRateLimitOptions` (valores propuestos), escenario `429` del simulador |

Mientras no se cierre, el adaptador queda **«100 % contra simulador, cierre condicional»** ([D-005](../../DECISIONS.md#decisiones-locales)).

## Verificación de este documento

`validate-docs`, `validate-ubicacion-artefactos`, `validate-cadena-artefactos`, `validate-criterios` y markdownlint con la configuración del repositorio; enlaces relativos resueltos. Que cada nombre de prueba de la matriz exista se comprueba al leerla contra el código: ninguna casilla cita una prueba que no esté en el repositorio.

## Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Borrador inicial: matriz CA → prueba y RF → CA del Incremento 2, reglas de diseño y seguridad con su prueba, y compuerta pendiente del contraste con LogAware |
| 0.1.1 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Límite de llamadas a LOGAWARE (D-033): regla con sus pruebas, recuentos medidos y SP-XMS-10 como pendiente de LogAware |
| 0.1.2 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Presupuesto de llamadas por orden y tope de tiempo total (D-035): regla con sus pruebas y recuentos medidos |
| 0.1.3 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Candado de líder por adaptador (D-036): regla con sus pruebas (unitarias, SQL Server real, dos hosts y dos procesos) y recuentos medidos |
| 0.1.4 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Bordes que fallan cerrado (D-038): reglas con sus pruebas, recuentos medidos y las pruebas de extremo a extremo de `LGW-ORT-06` del host que se saltaban en silencio por un plazo de manejador incoherente con D-035 ahora corren |
| 0.1.9 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | Aduana y régimen de ORT-06 (R-10): dos reglas con sus pruebas, faltas de CA-XMS-004 y recuento medido de `Adapters.Lgw.Ort06.Test` (329); el pendiente de «Datos adicionales» se limita a las posiciones apagadas (D-072) |
| 0.1.8 | 2026-12-22 | Redacción técnica, con el agente `unimar-tech-writer` | CA-XMS-016 con las pruebas de la lectura de `ortNumero` y del aviso al cerrar la orden (dos cambian de nombre y se añaden dos); pendiente del número de ORT actualizado. Los recuentos medidos no cambian en esta versión |
| 0.1.7 | 2026-12-22 | Redacción técnica, con el agente `unimar-tech-writer` | Carga por tramo (vacío y lleno), peso del vacío y regla de la suma en el simulador, con sus pruebas; pendiente del número de ORT actualizado. Los recuentos medidos no cambian en esta versión |
| 0.1.6 | 2026-12-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Contrato real de LOGAWARE (Swagger y prueba en vivo): reglas nuevas con sus pruebas (orden plana, esquema del Swagger, prefijo de la URL base, LO-01 real con enfriamiento, sobre `isSuccess`, CLI-01 y PRO-01 por `GET`, aceptación sin número, guarda con `LoginUrl` y `CompanyCodeRef`) y pendientes del contraste actualizados |
| 0.1.5 | 2026-11-23 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Reglas de la v0.2 de ORT-06 con sus pruebas: dos tramos y carga común, selección de la plantilla por Factory, campos nuevos y contrato contra el ejemplo actualizado (D-052) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>

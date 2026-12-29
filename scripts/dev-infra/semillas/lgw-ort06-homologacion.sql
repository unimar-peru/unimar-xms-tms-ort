-- Semillas de homologación de LGW-ORT-06 (Incremento 2, D-011): equivalencias SIL -> LOGAWARE de XMS y proyección de lugares de MDM.
-- DATOS DE EJEMPLO FICTICIOS: los nombres, direcciones y coordenadas no son los de ningún local real. Los valores reales los cargan el
-- negocio (equivalencias) y MDM (lugares). Idempotente: se puede ejecutar las veces que haga falta. Lo usan scripts/dev-infra y las
-- pruebas de extremo a extremo (una sola fuente de semillas).
--
-- El tipo de carga es el producto de SIL y la categoría, su tipo de producto. En esos dos catálogos la equivalencia es opcional: sin fila
-- vigente viajan el código y el nombre de SIL. Las órdenes de ejemplo llevan el producto PALTA-HASS, que a propósito no tiene fila aquí.
--
-- Casos que cubren (cada uno ejerce una rama del homologador):
--   AGRO, PESQUERO, GENERAL / EXPO / CONTENEDOR / CALLAO, PAITA                       -> equivalencias normales de cada catálogo
--   SECA, REFRIGERADA                                                                 -> tipo de carga; solo las usan las pruebas de la tabla (SIL no envía esos códigos)
--   OBSOLETA (inactiva)                                                               -> la fila existe pero no cuenta
--   LARGA (nombre de más de 20 caracteres)                                            -> rechazo ort06.contract.length (no se trunca)
--   DEP-CALLAO-01 y DEP-PAITA-01 son depósitos temporales (recojo del tramo 1; PLA-* es el lugar de llenado y TER-* el puerto con su institución portuaria)
--   DEP-BAJA-01 (inactivo)                                                            -> lugar no proyectado
--   PLA-AGRO-01 sin código ERP                                                        -> el código ERP del lugar es opcional (ORT-06 v0.2 no lo envía: «No soportado»)
SET NOCOUNT ON;
DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

MERGE [xms_homologation].[Equivalences] AS target
USING (VALUES
    ('LGW-ORT-06', 'CargoType',     'SECA',        'TC-SECA',    'Carga seca',        1),
    ('LGW-ORT-06', 'CargoType',     'REFRIGERADA', 'TC-REEFER',  'Refrigerada',       1),
    ('LGW-ORT-06', 'CargoType',     'OBSOLETA',    'TC-OBS',     'Obsoleta',          0),
    ('LGW-ORT-06', 'CargoCategory', 'AGRO',        'CAT-AGRO',   'Agroindustrial',    1),
    ('LGW-ORT-06', 'CargoCategory', 'PESQUERO',    'CAT-PESCA',  'Pesquero',          1),
    ('LGW-ORT-06', 'CargoCategory', 'GENERAL',     'CAT-GEN',    'Carga general',     1),
    ('LGW-ORT-06', 'CargoCategory', 'LARGA',       'CAT-LARGA',  'Categoria con un nombre de mas de veinte caracteres', 1),
    -- Tipo de servicio y unidad: los valores del seguimiento v0.2 de ORT-06 (F-014 y F-045), no ficticios.
    ('LGW-ORT-06', 'ServiceType',   'EXPO',        'EXPO',       'EXPO',              1),
    ('LGW-ORT-06', 'Unit',          'CONTENEDOR',  'CNT',        'CNT',               1),
    ('LGW-ORT-06', 'Unit',          'CONTAINER',   'CNT',        'CNT',               1),
    -- D-056: códigos de la foto de ServiceOrderSent de SIL (ejemplo del AsyncAPI 0.8.0): categoría = productType, unidad = unitCode.
    ('LGW-ORT-06', 'CargoCategory', 'FRUTA',       'CAT-AGRO',   'Agroindustrial',    1),
    ('LGW-ORT-06', 'Unit',          'CNT',         'CNT',        'CNT',               1),
    ('LGW-ORT-06', 'CostCenter',    'CALLAO',      'CC-CALLAO',  'CC Callao',         1),
    ('LGW-ORT-06', 'CostCenter',    'PAITA',       'CC-PAITA',   'CC Paita',          1)
) AS source (AdapterCode, Kind, SilCode, TargetCode, TargetName, Active)
ON target.AdapterCode = source.AdapterCode AND target.Kind = source.Kind AND target.SilCode = source.SilCode
WHEN MATCHED THEN
    UPDATE SET TargetCode = source.TargetCode, TargetName = source.TargetName, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (Id, AdapterCode, Kind, SilCode, TargetCode, TargetName, Active, UpdatedAt)
    VALUES (NEWID(), source.AdapterCode, source.Kind, source.SilCode, source.TargetCode, source.TargetName, source.Active, @now);

MERGE [xms_homologation].[Locations] AS target
USING (VALUES
    ('DEP-CALLAO-01', 'DEPOSITO TEMPORAL CALLAO',     N'Av. Prueba 100, Callao',                      '070101', '-12.0501', '-77.1402', 'DEP01', 1),
    ('PLA-AGRO-01',   'PLANTA AGRO SUR',            N'Km 12 Panamericana Sur, Lurín',               '150119', '-12.2801', '-76.8801', NULL,    1),
    ('TER-APM-01',    'TERMINAL APM CALLAO',        N'Av. Contralmirante Mora 1000, Callao',        '070101', '-12.0401', '-77.1501', 'TER01', 1),
    ('DEP-PAITA-01',  'DEPOSITO TEMPORAL PAITA',      N'Zona industrial de prueba s/n, Paita',        '200501', '-5.0901',  '-81.1101', 'DEP02', 1),
    ('PLA-PIURA-01',  'PLANTA PIURA NORTE',         N'Carretera de prueba km 5, Piura',             '200101', '-5.1801',  '-80.6301', NULL,    1),
    ('TER-PAITA-01',  'TERMINAL PAITA',             N'Muelle de prueba s/n, Paita',                 '200501', '-5.0801',  '-81.1201', 'TER02', 1),
    -- D-056: los lugares del ejemplo del AsyncAPI 0.8.0 de SIL (dirección del depósito, lugar de llenado e institución portuaria).
    ('DEP-000012-01', 'DEPOSITO VENTANILLA',        N'Av. Néstor Gambetta 1265, Ventanilla',        '070106', '-11.9501', '-77.1301', 'DEP03', 1),
    ('LL-0007',       'PLANTA CHICLAYO',            N'Carretera de prueba km 7, Chiclayo',          '140101', '-6.7714',  '-79.8409', NULL,    1),
    ('PECLL-DPWORLD', 'DP WORLD CALLAO',            N'Av. Manco Cápac s/n, Callao',                 '070101', '-12.0451', '-77.1451', 'TER03', 1),
    ('DEP-BAJA-01',   'DEPOSITO DADO DE BAJA',      N'Calle de prueba 1, Callao',                   '070101', '0',        '0',        NULL,    0)
) AS source (PlaceCode, Name, Address, Ubigeo, Latitude, Longitude, ErpCode, Active)
ON target.PlaceCode = source.PlaceCode
WHEN MATCHED THEN
    UPDATE SET Name = source.Name, Address = source.Address, Ubigeo = source.Ubigeo, Latitude = source.Latitude,
               Longitude = source.Longitude, ErpCode = source.ErpCode, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (PlaceCode, Name, Address, Ubigeo, Latitude, Longitude, ErpCode, Active, UpdatedAt)
    VALUES (source.PlaceCode, source.Name, source.Address, source.Ubigeo, source.Latitude, source.Longitude, source.ErpCode, source.Active, @now);

-- D-061: mapeo de cliente y de transportista SIL -> LOGAWARE, una tabla por mapeo en el esquema del adaptador. La llave es el código
-- SIL si el evento lo trae y, si no, el RUC de SIL (SilTaxId); con fila vigente viaja su TargetDocument. La fila del cliente es opcional: sin ella
-- viaja su RUC de SIL. La del transportista es obligatoria. Casos que cubren:
--   CLI-0001 / TRA-0001 (código y RUC)                         -> el documento sale del mapeo por código
--   CLI-000245 (ejemplo del AsyncAPI 0.8.0, RUC 20512345678)   -> el RUC de SIL no es el de LOGAWARE: viaja 20512345671
--   RUC 20601234565 sin código (cliente y transportista)       -> respaldo por RUC de SIL
--   TRA-0002 (solo código)                                     -> fila sin RUC de SIL
--   CLI-BAJA / TRA-BAJA (inactivas)                            -> como si no hubiera fila: el cliente viaja con su RUC de SIL (sin RUC,
--                                                                 rechazo); el transportista, rechazo ort06.homologation.missing
--   CLI-RUCMALO (RUC mapeado con dígito verificador inválido)  -> rechazo ort06.customer.ruc.invalid (origen xms-homologation)
--   CLI-NOLGW / TRA-NOLGW (documento que LOGAWARE no conoce)   -> rechazo ort06.customer.not_found (CLI-01) / ort06.carrier.not_found (PRO-01)
-- La comparación es por la llave de la fila: el código si lo tiene; si no, el RUC de SIL.
MERGE [xms_lgw_ort06].[Sil_Logaware_Clientes] AS target
USING (VALUES
    ('CLI-0001',    '20100412447', '20100412447', 'ERP-CLI-0001', 'CLIENTE DE PRUEBA SAC',        1),
    ('CLI-000245',  '20512345678', '20512345671', 'ERP-CLI-0245', 'AGROEXPORT DEL NORTE SAC',     1),
    (NULL,          '20601234565', '20512345671', NULL,           'CLIENTE SOLO RUC SAC',         1),
    ('CLI-NOLGW',   '20100000009', '20100000009', NULL,           'CLIENTE QUE LOGAWARE NO TIENE', 1),
    ('CLI-RUCMALO', '20100412448', '20100412448', NULL,           'CLIENTE CON RUC MAL MAPEADO',  1),
    ('CLI-BAJA',    NULL,          '20100412447', NULL,           'CLIENTE DADO DE BAJA',         0)
) AS source (SilCode, SilTaxId, TargetDocument, TargetErpCode, TargetName, Active)
ON (source.SilCode IS NOT NULL AND target.SilCode = source.SilCode)
   OR (source.SilCode IS NULL AND target.SilCode IS NULL AND target.SilTaxId = source.SilTaxId)
WHEN MATCHED THEN
    UPDATE SET SilTaxId = source.SilTaxId, TargetDocument = source.TargetDocument, TargetErpCode = source.TargetErpCode,
               TargetName = source.TargetName, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (SilCode, SilTaxId, TargetDocument, TargetErpCode, TargetName, Active, UpdatedAt)
    VALUES (source.SilCode, source.SilTaxId, source.TargetDocument, source.TargetErpCode, source.TargetName, source.Active, @now);

MERGE [xms_lgw_ort06].[Sil_Logaware_Transportistas] AS target
USING (VALUES
    ('TRA-0001',  '20512345671', '20512345671', 'ERP-TRA-0001', 'TRANSPORTES DE PRUEBA SAC',          1),
    ('TRA-0002',  NULL,          '20601234565', NULL,           'TRANSPORTES SOLO CODIGO SAC',        1),
    (NULL,        '20601234565', '20601234565', NULL,           'TRANSPORTES SOLO RUC SAC',           1),
    ('TRA-NOLGW', '20600000005', '20600000005', NULL,           'TRANSPORTISTA QUE LOGAWARE NO TIENE', 1),
    ('TRA-BAJA',  NULL,          '20512345671', NULL,           'TRANSPORTISTA DADO DE BAJA',         0)
) AS source (SilCode, SilTaxId, TargetDocument, TargetErpCode, TargetName, Active)
ON (source.SilCode IS NOT NULL AND target.SilCode = source.SilCode)
   OR (source.SilCode IS NULL AND target.SilCode IS NULL AND target.SilTaxId = source.SilTaxId)
WHEN MATCHED THEN
    UPDATE SET SilTaxId = source.SilTaxId, TargetDocument = source.TargetDocument, TargetErpCode = source.TargetErpCode,
               TargetName = source.TargetName, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (SilCode, SilTaxId, TargetDocument, TargetErpCode, TargetName, Active, UpdatedAt)
    VALUES (source.SilCode, source.SilTaxId, source.TargetDocument, source.TargetErpCode, source.TargetName, source.Active, @now);

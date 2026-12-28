-- DATOS DE PRUEBAS DEL ENTORNO UNITST DE LOGAWARE (test-api). NO SON DATOS DE PRODUCCIÓN NI SE CARGAN EN UAT/PRODUCCIÓN.
-- Homologación de LGW-ORT-06 contra los maestros que tiene la compañía UNITST en LOGAWARE, tal como los devolvió la prueba en vivo
-- de solo lectura del 2026-12-18 (centros de costo, tipos de carga, unidades, clientes y proveedores). Se carga DESPUÉS de
-- lgw-ort06-homologacion.sql (que sigue siendo la única fuente de las pruebas automáticas) y sobrescribe, para los códigos de SIL de
-- ese archivo, el destino ficticio por el de UNITST. Idempotente. Si se vuelve a cargar la otra semilla, hay que repetir esta después.
--
-- Tipo y categoría de carga: no llevan equivalencia. Viajan el producto y el tipo de producto de SIL con su código y su nombre, y
-- LOGAWARE crea en UNITST los que no conoce (orden aceptada el 2026-12-23). Solo hace falta una fila si el código de SIL pasa de 20
-- caracteres o si LOGAWARE ya tiene ese nombre con otro código. Por eso esta semilla da de baja, sin borrarlas, las filas que
-- mandaban «General» y las ficticias de lgw-ort06-homologacion.sql: mientras están vigentes, pisan el valor de SIL.
--
-- Pendiente con LOGAWARE (no se inventa):
--   - Lugares: LOGAWARE tiene locales DPW y PLANTA CHINCHA para el cliente; si los reconoce por nombre o por código es pregunta
--     abierta, así que aquí no se proyectan esos lugares (la proyección sigue saliendo de MDM). Solo se siembra a mano, de forma
--     PROVISIONAL, el terminal portuario de Paita (ver al final).
-- Ejecutar con sqlcmd -I (QUOTED_IDENTIFIER activo): las tablas de mapeo y de lugares tienen índices filtrados.
SET NOCOUNT ON;
DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

MERGE [xms_homologation].[Equivalences] AS target
USING (VALUES
    -- Centro de costo: UNITST tiene uno solo, «Operaciones» (código OPE).
    ('LGW-ORT-06', 'CostCenter',    'CALLAO',      'OPE',           'Operaciones', 1),
    ('LGW-ORT-06', 'CostCenter',    'PAITA',       'OPE',           'Operaciones', 1),
    -- Tipo de servicio: el código del tipo de operación (F-014 del seguimiento v0.2). LOGAWARE lo crea si no existe.
    ('LGW-ORT-06', 'ServiceType',   'EXPO',        'EXPO',          'EXPO',        1),
    -- Unidad de cantidad: CNT (F-045 del seguimiento v0.2). UNITST tenía Paleta, Bolsa, Unidades, Bulto y Caja; LOGAWARE crea la que falta.
    ('LGW-ORT-06', 'Unit',          'CONTENEDOR',  'CNT',           'CNT',         1),
    ('LGW-ORT-06', 'Unit',          'CNT',         'CNT',           'CNT',         1),
    ('LGW-ORT-06', 'Unit',          'CONTAINER',   'CNT',           'CNT',         1)
) AS source (AdapterCode, Kind, SilCode, TargetCode, TargetName, Active)
ON target.AdapterCode = source.AdapterCode AND target.Kind = source.Kind AND target.SilCode = source.SilCode
WHEN MATCHED THEN
    UPDATE SET TargetCode = source.TargetCode, TargetName = source.TargetName, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (Id, AdapterCode, Kind, SilCode, TargetCode, TargetName, Active, UpdatedAt)
    VALUES (NEWID(), source.AdapterCode, source.Kind, source.SilCode, source.TargetCode, source.TargetName, source.Active, @now);

-- Tipo y categoría de carga (ver arriba): se dan de baja, por su destino, las filas hacia «General» y las ficticias. Una equivalencia
-- registrada con otro destino no se toca.
UPDATE [xms_homologation].[Equivalences]
SET Active = 0, UpdatedAt = @now
WHERE AdapterCode = 'LGW-ORT-06' AND Kind IN ('CargoType', 'CargoCategory') AND Active = 1
  AND (TargetName = 'General'
       OR TargetCode IN ('GENERAL', 'POR-CONFIRMAR', 'TC-SECA', 'TC-REEFER', 'TC-OBS', 'CAT-AGRO', 'CAT-PESCA', 'CAT-GEN', 'CAT-LARGA'));

-- Cliente: el RUC de SIL viaja sin mapeo y la fila solo hace falta si LOGAWARE lo tiene con otro documento. CLI-0001 y CLI-000245 son
-- ficticios y llevaban a AGROINDUSTRIAS AIB dos RUC ajenos: se dan de baja para que ninguna orden de esos clientes salga a su nombre.
MERGE [xms_lgw_ort06].[Sil_Logaware_Clientes] AS target
USING (VALUES
    ('CLI-0001',           '20100412447', '20104420282', '20104420282', 'AGROINDUSTRIAS AIB S.A', 0),
    ('CLI-000245',         '20512345678', '20104420282', '20104420282', 'AGROINDUSTRIAS AIB S.A', 0),
    ('AGROINDUSTRIAS_AIB', '20104420282', '20104420282', '20104420282', 'AGROINDUSTRIAS AIB S.A', 1)
) AS source (SilCode, SilTaxId, TargetDocument, TargetErpCode, TargetName, Active)
ON target.SilCode = source.SilCode
WHEN MATCHED THEN
    UPDATE SET SilTaxId = source.SilTaxId, TargetDocument = source.TargetDocument, TargetErpCode = source.TargetErpCode,
               TargetName = source.TargetName, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (SilCode, SilTaxId, TargetDocument, TargetErpCode, TargetName, Active, UpdatedAt)
    VALUES (source.SilCode, source.SilTaxId, source.TargetDocument, source.TargetErpCode, source.TargetName, source.Active, @now);

-- Transportista: UNITST tiene N TRANS S.A.C. (20601258481) y LOGISTICA HERELSA S.A.C. (20609452693); TRA-0001 va al primero.
MERGE [xms_lgw_ort06].[Sil_Logaware_Transportistas] AS target
USING (VALUES
    ('TRA-0001', '20512345671', '20601258481', '20601258481', 'N TRANS S.A.C.', 1)
) AS source (SilCode, SilTaxId, TargetDocument, TargetErpCode, TargetName, Active)
ON target.SilCode = source.SilCode
WHEN MATCHED THEN
    UPDATE SET SilTaxId = source.SilTaxId, TargetDocument = source.TargetDocument, TargetErpCode = source.TargetErpCode,
               TargetName = source.TargetName, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (SilCode, SilTaxId, TargetDocument, TargetErpCode, TargetName, Active, UpdatedAt)
    VALUES (source.SilCode, source.SilTaxId, source.TargetDocument, source.TargetErpCode, source.TargetName, source.Active, @now);

-- PROVISIONAL: terminal portuario de Paita. XMS no proyecta las instalaciones portuarias de MDM (solo consume mdm.party.state:
-- depósitos, sus establecimientos y lugares de llenado); hasta resolver ese gap, el terminal se siembra a mano. Coordenadas de prueba.
MERGE [xms_homologation].[Locations] AS target
USING (VALUES
    ('PEPAI-TERMINALES-POR', 'TERMINALES PORTUARIOS EUROANDINOS PAITA', N'Muelle s/n, Paita', '200501', '-5.0801', '-81.1201', NULL, 1)
) AS source (PlaceCode, Name, Address, Ubigeo, Latitude, Longitude, ErpCode, Active)
ON target.PlaceCode = source.PlaceCode
WHEN MATCHED THEN
    UPDATE SET Name = source.Name, Address = source.Address, Ubigeo = source.Ubigeo, Latitude = source.Latitude,
               Longitude = source.Longitude, ErpCode = source.ErpCode, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (PlaceCode, Name, Address, Ubigeo, Latitude, Longitude, ErpCode, Active, UpdatedAt)
    VALUES (source.PlaceCode, source.Name, source.Address, source.Ubigeo, source.Latitude, source.Longitude, source.ErpCode, source.Active, @now);

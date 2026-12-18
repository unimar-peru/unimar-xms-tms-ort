-- DATOS DE PRUEBAS DEL ENTORNO UNITST DE LOGAWARE (test-api). NO SON DATOS DE PRODUCCIÓN NI SE CARGAN EN UAT/PRODUCCIÓN.
-- Homologación de LGW-ORT-06 contra los maestros que tiene la compañía UNITST en LOGAWARE, tal como los devolvió la prueba en vivo
-- de solo lectura del 2026-12-18 (centros de costo, tipos de carga, unidades, clientes y proveedores). Se carga DESPUÉS de
-- lgw-ort06-homologacion.sql (que sigue siendo la única fuente de las pruebas automáticas) y sobrescribe, para los códigos de SIL de
-- ese archivo, el destino ficticio por el de UNITST. Idempotente.
--
-- Pendiente con LOGAWARE (no se inventa):
--   - Tipo y categoría de carga: en UNITST solo existe «General» y su código ERP viene NULO, pero ORT-06 exige
--     tipoCargaCodigoERP y categoriaCargaCodigoERP. Se carga «POR-CONFIRMAR» como código hasta que LOGAWARE diga qué enviar.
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
    -- Tipo y categoría de carga: «General», con el código ERP pendiente (ver arriba).
    ('LGW-ORT-06', 'CargoType',     'SECA',        'POR-CONFIRMAR', 'General',     1),
    ('LGW-ORT-06', 'CargoType',     'REFRIGERADA', 'POR-CONFIRMAR', 'General',     1),
    ('LGW-ORT-06', 'CargoCategory', 'AGRO',        'POR-CONFIRMAR', 'General',     1),
    ('LGW-ORT-06', 'CargoCategory', 'GENERAL',     'POR-CONFIRMAR', 'General',     1),
    ('LGW-ORT-06', 'CargoCategory', 'FRUTA',       'POR-CONFIRMAR', 'General',     1),
    -- Unidad de cantidad: UNITST tiene Paleta, Bolsa, Unidades, Bulto y Caja (sin «Contenedor»).
    ('LGW-ORT-06', 'Unit',          'CONTENEDOR',  'Unidades',      'Unidades',    1),
    ('LGW-ORT-06', 'Unit',          'CNT',         'Unidades',      'Unidades',    1)
) AS source (AdapterCode, Kind, SilCode, TargetCode, TargetName, Active)
ON target.AdapterCode = source.AdapterCode AND target.Kind = source.Kind AND target.SilCode = source.SilCode
WHEN MATCHED THEN
    UPDATE SET TargetCode = source.TargetCode, TargetName = source.TargetName, Active = source.Active, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (Id, AdapterCode, Kind, SilCode, TargetCode, TargetName, Active, UpdatedAt)
    VALUES (NEWID(), source.AdapterCode, source.Kind, source.SilCode, source.TargetCode, source.TargetName, source.Active, @now);

-- Cliente: el único de UNITST es AGROINDUSTRIAS AIB S.A (RUC 20104420282). Se mapean a él los clientes SIL de las semillas que
-- se aceptan (CLI-0001 y CLI-000245) y AGROINDUSTRIAS_AIB, el código del cliente en el MDM de QA: con ese mapeo, la orden de
-- servicio OS-00004-01-01 pasó a ACCEPTED contra el simulador en la suite local el 2026-12-18.
MERGE [xms_lgw_ort06].[Sil_Logaware_Clientes] AS target
USING (VALUES
    ('CLI-0001',           '20100412447', '20104420282', '20104420282', 'AGROINDUSTRIAS AIB S.A', 1),
    ('CLI-000245',         '20512345678', '20104420282', '20104420282', 'AGROINDUSTRIAS AIB S.A', 1),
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

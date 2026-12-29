-- HOMOLOGACIÓN OFICIAL DE LGW-ORT-06 (SIL -> LOGAWARE) para QA, UAT y PRODUCCIÓN. La carga Unimar.Xms.Migrator con el subcomando «seed».
-- Sin estas filas XMS rechaza toda orden con ort06.homologation.missing. Este archivo manda: repetir la carga deja las filas como aquí y no
-- cambia nada si ya lo están, así que un valor se corrige aquí y no a mano en la base. Las semillas de scripts/dev-infra/semillas son ficticias y
-- no se cargan en estos entornos.
--
-- De dónde sale cada valor:
--   Unit         CONTAINER es la unidad de MDM que lleva SIL; CONTENEDOR, la que pone XMS si la orden no trae unidad; CNT, el código de LOGAWARE
--                (F-045 del seguimiento v0.2 de ORT-06).
--   ServiceType  El tipo de operación de SIL (F-014). Hoy solo EXPO tiene plantilla de tramos.
--   CostCenter   La sede del expediente. Todas van a OPE «Operaciones», el único centro de costo de esta fase en pruebas y en producción
--                (área usuaria, 2026-12-28). CALLAO y PIURA son las sedes oficiales de las empresas del grupo en MDM (sedes-grupo.csv de
--                unimar-scm); PAITA es la que usa QA. Una sede nueva en MDM necesita su fila.
--
-- Lo que NO lleva a propósito: producto y tipo de producto (viajan con el código y el nombre de SIL), clientes (viaja su RUC de SIL) ni
-- depósitos y lugares de llenado (llegan de MDM por mdm.party.state).
--
-- Para ejecutarlo a mano con sqlcmd hace falta -I (QUOTED_IDENTIFIER activo). Sin llaves en este archivo: EF las toma por parámetros.
SET XACT_ABORT ON;
DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

MERGE [xms_homologation].[Equivalences] WITH (HOLDLOCK) AS target
USING (VALUES
    ('LGW-ORT-06', 'Unit',        'CONTAINER',  'CNT',  'CNT'),
    ('LGW-ORT-06', 'Unit',        'CONTENEDOR', 'CNT',  'CNT'),
    ('LGW-ORT-06', 'Unit',        'CNT',        'CNT',  'CNT'),
    ('LGW-ORT-06', 'ServiceType', 'EXPO',       'EXPO', 'EXPO'),
    ('LGW-ORT-06', 'CostCenter',  'CALLAO',     'OPE',  'Operaciones'),
    ('LGW-ORT-06', 'CostCenter',  'PAITA',      'OPE',  'Operaciones'),
    ('LGW-ORT-06', 'CostCenter',  'PIURA',      'OPE',  'Operaciones')
) AS source (AdapterCode, Kind, SilCode, TargetCode, TargetName)
ON target.AdapterCode = source.AdapterCode AND target.Kind = source.Kind AND target.SilCode = source.SilCode
WHEN MATCHED AND (target.TargetCode <> source.TargetCode OR target.TargetName <> source.TargetName OR target.Active = 0) THEN
    UPDATE SET TargetCode = source.TargetCode, TargetName = source.TargetName, Active = 1, UpdatedAt = @now
WHEN NOT MATCHED THEN
    INSERT (Id, AdapterCode, Kind, SilCode, TargetCode, TargetName, Active, UpdatedAt)
    VALUES (NEWID(), source.AdapterCode, source.Kind, source.SilCode, source.TargetCode, source.TargetName, 1, @now);

-- TERMINALES PORTUARIOS: PENDIENTE DE SUS DATOS REALES. MDM no publica la dirección de las instituciones portuarias (G-052), así que van a mano;
-- sin su fila, la orden que embarca por ese terminal se rechaza. Para cargar uno: quitar los guiones del bloque, dejar solo las filas con datos
-- confirmados y sustituir lo que va entre <>. Nada aquí es un valor de ejemplo. Latitud y longitud: '0' si no se tienen. UBIGEO: seis dígitos.
--
-- MERGE [xms_homologation].[Locations] WITH (HOLDLOCK) AS target
-- USING (VALUES
--     ('PEPAI-TERMINALES-POR', N'<nombre>', N'<dirección>', '<ubigeo>', '<latitud>', '<longitud>'),
--     ('PECLL-DP-WORLD-CALLA', N'<nombre>', N'<dirección>', '<ubigeo>', '<latitud>', '<longitud>'),
--     ('PECLL-APM-TERMINALS',  N'<nombre>', N'<dirección>', '<ubigeo>', '<latitud>', '<longitud>'),
--     ('PECHY-COSCO-SHIPPING', N'<nombre>', N'<dirección>', '<ubigeo>', '<latitud>', '<longitud>')
-- ) AS source (PlaceCode, Name, Address, Ubigeo, Latitude, Longitude)
-- ON target.PlaceCode = source.PlaceCode
-- WHEN MATCHED AND (target.Name <> source.Name OR target.Address <> source.Address OR target.Ubigeo <> source.Ubigeo
--                   OR target.Latitude <> source.Latitude OR target.Longitude <> source.Longitude OR target.Active = 0) THEN
--     UPDATE SET Name = source.Name, Address = source.Address, Ubigeo = source.Ubigeo, Latitude = source.Latitude,
--                Longitude = source.Longitude, Active = 1, UpdatedAt = @now
-- WHEN NOT MATCHED THEN
--     INSERT (PlaceCode, Name, Address, Ubigeo, Latitude, Longitude, ErpCode, Active, UpdatedAt)
--     VALUES (source.PlaceCode, source.Name, source.Address, source.Ubigeo, source.Latitude, source.Longitude, NULL, 1, @now);

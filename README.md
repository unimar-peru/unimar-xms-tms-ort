# unimar-xms

<div align="center">

![Unimar](https://img.shields.io/badge/Unimar_Arch-003c6b?style=for-the-badge)
![Perfil](https://img.shields.io/badge/Perfil-single--product-8e44ad?style=for-the-badge)
![Producto](https://img.shields.io/badge/Producto-XMS-003c6b?style=for-the-badge)
![Estado](https://img.shields.io/badge/Estado-Activo-256c27?style=for-the-badge)
![Satélite](https://img.shields.io/badge/Sat%C3%A9lite-S--16-042139?style=for-the-badge)
![License](https://img.shields.io/badge/License-MIT-informational?style=for-the-badge)

<br/>

**Broker e integrador de sistemas de la suite Unimar**<br/>
Satélite de [`unimar_arch`](https://github.com/unimar-peru/unimar_arch): consume el estándar corporativo, versionado, desde el plugin `unimar-core`. No lo copia.

> _Operador Logístico Aduanero desde 1978_

</div>

XMS es la única vía de la suite hacia sistemas externos (ERP/SAP, SUNAT, VUCE/SENASA, GPS, navieras y otros), tras una capa anticorrupción ([ADR-0097](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0097-integracion-entre-sistemas-suite-eventos-xms.es.md)). Es **un** sistema desplegable (un Bounded Context); navegación plana `README → Producto → PRDs`.

| Identidad | |
| :--- | :--- |
| Tipo de repositorio (ADR-0069) | `producto` |
| Perfil | `single-product` |
| Producto / Sistema | **XMS** — Broker e integrador de sistemas |
| Identidad de sigla | `sistema.yaml` → `sigla: XMS`, `estado_sigla: Ratificada` |
| Raíz de fuente (ADR-0107) | `src/` |
| Owner | Unimar S.A. |

---

## Flujo SDLC

Abre la fase en la que trabajas. Cada una declara su **meta**, sus documentos y sus **hubs** (índices de área).

> **Numeración canon `unimar_arch`:** las fases van de **1 a 5** (Mapeo SDLC–Artefactos). **No existe «Fase 0».**

<details>
<summary><strong>Fase 1 — Concepción y Descubrimiento</strong> · producto y requisitos</summary>

<br/>

> **Meta:** fijar el _qué_ y el _para quién_ del sistema.

| Documento | Descripción | Tipo |
| :--- | :--- | :--- |
| [Visión de producto y arquitectura](./docs/01-concepcion/vision-producto-xms.es.md) | XMS como Integration Broker: alcance, principios, capacidades, calidad y hoja de ruta; solo ORT-06 está definido | Visión |
| [PRD-XMS-001 — Adaptador de LOGAWARE por ORT-06](./docs/01-concepcion/prd-xms-001.es.md) | Requisitos de producto: 15 RF, 25 CA, reglas, calidad y riesgos; solo EXPO y solo la ida | PRD |
| [Hub de Gobernanza](./docs/01-concepcion/README.md) | Producto, requisitos y backlog | Hub |
| [Historias US-XMS-001 a 015](./docs/01-concepcion/historia-usuario-xms-001.es.md) | Una por requisito del PRD, de [US-XMS-001](./docs/01-concepcion/historia-usuario-xms-001.es.md) a [US-XMS-015](./docs/01-concepcion/historia-usuario-xms-015.es.md) | Historia |
| [Backlog ágil](./docs/01-concepcion/backlog-agil-xms-001.es.md) | Orden de construcción en cuatro sprints propuestos, sin fechas | Backlog |
| [Visión conceptual (imagen)](./docs/01-concepcion/anexos/vision-conceptual-xms.svg) | XMS entre los sistemas externos y la suite SCM; lo punteado es visión objetivo | Diagrama |
| [Integración SIL a LOGAWARE por ORT-06 (imagen)](./docs/01-concepcion/anexos/integracion-sil-logaware-ort06.svg) | Recorrido de la orden de punta a punta con su transactionId | Diagrama |

</details>

<details>
<summary><strong>Fase 2 — Diseño y Arquitectura</strong> · el cómo estructural</summary>

<br/>

> **Meta:** fijar el _cómo_ estructural, trazado a decisiones (ADRs).

| Documento | Descripción | Tipo |
| :--- | :--- | :--- |
| [Hub de Arquitectura](./docs/02-diseno/README.md) | Cómo el sistema adopta o especializa la línea base | Hub |
| [Índice de ADR locales](./docs/02-diseno/README.md) | Decisiones `ADR-XMS-NNN` | Decisión |
| [Blueprint de producto BP-XMS-001](./docs/02-diseno/blueprint-xms-001.es.md) | Diseño de solución del adaptador `LGW-ORT-06`: vistas, tubería, modelo de datos, contratos y secuencias | Blueprint |
| [Historia funcional FS-XMS-001](./docs/02-diseno/historia-funcional-xms-001.es.md) | Comportamiento funcional de `LGW-ORT-06`: flujo principal, excepciones, estados y escenarios de aceptación | Historia funcional |
| [Plan de implementación](./docs/02-diseno/plan-implementacion-xms-001.es.md) | Base del broker y primer adaptador `LGW-ORT-06` en tres incrementos progresivos | Plan |
| [Catálogo de adaptadores](./docs/02-diseno/catalogo-adaptadores-xms.es.md) | Código `SIS`, `SIS-FAM`, `SIS-FAM-NN` para identificar adaptadores solos o agrupados | Catálogo |

</details>

<details>
<summary><strong>Fase 3 — Construcción</strong> · código gobernado</summary>

<br/>

> **Meta:** materializar el diseño en código gobernado.

| Documento | Descripción | Tipo |
| :--- | :--- | :--- |
| Código (`src/`) | Runtime del sistema, bajo la raíz de fuente | Código |
| [Hub de Construcción](./docs/03-construccion/README.md) | Historias técnicas y planes | Hub |
| [Backlog / Roadmap](./docs/01-concepcion/backlog-agil-xms-001.es.md) | Prioridades del MVP | Backlog |

</details>

<details>
<summary><strong>Fase 4 — Validación y QA</strong> · la promesa se comprueba</summary>

<br/>

> **Meta:** comprobar que el sistema cumple lo prometido.

| Documento | Descripción | Tipo |
| :--- | :--- | :--- |
| [Objetivos de calidad y SLO](./docs/04-validacion/README.md) | Confiabilidad y latencia | Calidad |
| [Resultados de pruebas](./docs/04-validacion/reporte-resumen-pruebas-xms-001.es.md) | Evidencia por capa | Pruebas |
| [Hub de QA](./docs/04-validacion/README.md) | Planes, cobertura y criterios de salida | Hub |

</details>

<details>
<summary><strong>Fase 5 — Entrega y Operaciones</strong> · lo que ya corre</summary>

<br/>

> **Meta:** operar el servicio y sostener su superficie de integración.

| Documento | Descripción | Tipo |
| :--- | :--- | :--- |
| [Deployment Architecture](./docs/05-entrega/README.md) | Topología de despliegue | Hub |
| [Runbooks](./docs/05-entrega/README.md) | Recuperación paso a paso | Runbook |
| [Proceso de release](./docs/05-entrega/notas-lanzamiento-xms-001.es.md) | Entrega y versionado | Release |

</details>

---

## Cómo colaborar

<details>
<summary><strong>Arranque rápido</strong> · del clon al primer commit válido</summary>

<br/>

Este repositorio no lleva el estándar dentro. Lo obtiene del plugin `unimar-core`, que se instala una vez y se comparte entre satélites.

1. **Instala el plugin del estándar** (marketplace de Unimar):

   ```bash
   claude plugin marketplace add unimar-peru/unimar-marketplace
   claude plugin install unimar-core@unimar
   ```

2. **Localiza la versión instalada y activa el hook** (una vez por clon; git no lo activa solo, por diseño):

   ```bash
   # La copia instalada la declara el cliente en installed_plugins.json: se lee
   # de ahí, no del número mayor del caché, que nunca se recoge (ADR-0169 §2.6).
   UNIMAR_CORE=$(node -e '
     const { resolve } = require("path");
     const registro = process.env.HOME + "/.claude/plugins/installed_plugins.json";
     let entradas = [];
     try { entradas = require(registro).plugins?.["unimar-core@unimar"] ?? []; } catch {}
     const aqui = process.cwd();
     const entrada = entradas.find((e) => e.projectPath && resolve(e.projectPath) === aqui)
       ?? entradas.find((e) => e.scope === "user")
       ?? entradas[0];
     if (!entrada?.installPath) {
       console.error("unimar-core no está instalado; ejecuta: claude plugin enable unimar-core@unimar");
       process.exit(1);
     }
     console.log(entrada.installPath);
   ')
   node "$UNIMAR_CORE/scripts/install-hooks.mjs"
   ```

3. **Valida la gobernanza** antes de tu primer commit:

   ```bash
   # Con Claude Code, el barrido completo en un paso:
   #   /unimar-core:validar-gobernanza
   node "$UNIMAR_CORE/scripts/validate-estructura-satelite.mjs"
   node "$UNIMAR_CORE/scripts/validate-satellite-base.mjs"
   ```

4. **Build y pruebas del runtime:**

   ```bash
   dotnet build src/
   dotnet test src/
   ```

</details>

<details>
<summary><strong>Reglas que gobiernan tu cambio</strong> · gobernanza viva del satélite</summary>

<br/>

| Documento | Qué gobierna |
| :--- | :--- |
| [CLAUDE.md](./CLAUDE.md) | Reglas del núcleo Unimar, redactadas para este satélite |
| [CONTRIBUTING.md](./CONTRIBUTING.md) | Proceso de contribución y cómo proponer cambios al núcleo |
| [AGENTS.md](./AGENTS.md) | Convenciones para agentes que operen aquí |
| [DECISIONS.md](./DECISIONS.md) | Triaje de herencia y decisiones locales |
| [GAPS.md](./GAPS.md) | Registro único de hallazgos (S-20) |
| [MADUREZ.md](./MADUREZ.md) | Medición de madurez TOGAF ACMM (S-19) |

**Quality & Security:** los gates locales (S-23, ADR-0106) son inevadibles en el pre-commit: gitleaks, auditoría de dependencias, coverage con umbral, commitlint y los validadores del estándar.

</details>

<details>
<summary><strong>Proponer un cambio al estándar</strong> · el camino de vuelta al núcleo</summary>

<br/>

Lo que este repositorio no puede decidir por su cuenta —una regla, un validador, una plantilla, un ADR de núcleo— se propone en [`unimar_arch`](https://github.com/unimar-peru/unimar_arch) por PR. El estándar baja versionado en el plugin; nunca se parchea en local.

El detalle del flujo, con roles y categorías de cambio, está en [CONTRIBUTING.md](./CONTRIBUTING.md), sección «Contribuir al núcleo».

</details>

---

## Preguntas y respuestas

<details>
<summary><strong>¿Dónde va cada cosa en este repositorio?</strong></summary>

<br/>

```text
src/                 raíz de fuente (ADR-0107) — todo el código bajo src/
  (por crear)        el sistema XMS
docs/                artefactos SDLC (PRDs, planes, reportes)
reference/           corpus propio (ADRs locales, blueprints, deployment)
DECISIONS.md  GAPS.md  MADUREZ.md  CLAUDE.md  CONTRIBUTING.md  AGENTS.md
```

</details>

<details>
<summary><strong>¿Por qué no hay <code>.harness/</code> aquí?</strong></summary>

<br/>

Porque el satélite **consume** el estándar, no lo aloja (S-16). Reglas, scripts y subagentes llegan por el plugin `unimar-core`, así que todos los satélites ejecutan exactamente la misma versión y esa versión es su identidad ([ADR-0062](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0062-estandar-distribuido-como-plugin-versionado.es.md)). Un hook `PreToolUse` deniega la escritura en `.harness/` y el CI la rechaza.

</details>

<details>
<summary><strong>¿Cómo actualizo el estándar a una versión nueva?</strong></summary>

<br/>

```bash
claude plugin update unimar-core@unimar
# La copia instalada la declara el cliente en installed_plugins.json: se lee
# de ahí, no del número mayor del caché, que nunca se recoge (ADR-0169 §2.6).
UNIMAR_CORE=$(node -e '
  const { resolve } = require("path");
  const registro = process.env.HOME + "/.claude/plugins/installed_plugins.json";
  let entradas = [];
  try { entradas = require(registro).plugins?.["unimar-core@unimar"] ?? []; } catch {}
  const aqui = process.cwd();
  const entrada = entradas.find((e) => e.projectPath && resolve(e.projectPath) === aqui)
    ?? entradas.find((e) => e.scope === "user")
    ?? entradas[0];
  if (!entrada?.installPath) {
    console.error("unimar-core no está instalado; ejecuta: claude plugin enable unimar-core@unimar");
    process.exit(1);
  }
  console.log(entrada.installPath);
')
node "$UNIMAR_CORE/scripts/validate-estructura-satelite.mjs"
```

Si la versión nueva añade reglas, el triaje correspondiente se registra en [DECISIONS.md](./DECISIONS.md) con su operación `Adopt` / `Extend` / `Override` / `N/A`.

</details>

<details>
<summary><strong>El pre-commit me bloqueó. ¿Qué hago?</strong></summary>

<br/>

Léelo: los validadores nombran el archivo y la regla. No se saltan con `--no-verify` — un gate evadido es un gate roto, y el CI lo vuelve a encontrar. Si crees que el validador se equivoca, eso **es** un hallazgo: regístralo en [GAPS.md](./GAPS.md) y propón el arreglo en `unimar_arch`.

</details>

<details>
<summary><strong>Encontré algo que no puedo arreglar ahora. ¿Dónde lo registro?</strong></summary>

<br/>

En [GAPS.md](./GAPS.md), con su dimensión de madurez, criticidad y complejidad (SD-07). Con Claude Code: `/unimar-core:unimar-gap`. La evidencia precede a la afirmación (SD-05): si no puedes enlazar la prueba, el hallazgo se registra como pendiente en vez de darse por resuelto.

</details>

<details>
<summary><strong>Necesito una decisión técnica que no tiene ADR. ¿La decido aquí?</strong></summary>

<br/>

No. Toda decisión técnica referencia un ADR **aceptado** de `unimar_arch`; si no existe, se crea allí primero (S-06). Lo que sí vive aquí son los ADR **locales** (`ADR-XMS-NNN`): decisiones propias del sistema que no alteran el estándar.

</details>

---

<div align="center">

**© Unimar S.A.** · RUC 20100412447 · Operador Logístico Aduanero desde 1978<br/>
Estándar: [Unimar Arch](https://github.com/unimar-peru/unimar_arch) · Plugin: `unimar-core`

</div>

# UAI.ZeroVP – ToDo API (.NET 10) s read-only MCP serverem

[![CI](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/UAI-VUT-Brno/0VP-26-27Z-StudentsGroup-Team-2/actions/workflows/ci.yml?query=branch%3Amain)

REST API pro správu úkolů (ToDo) v .NET 10, rozdělené do tří vrstev (`DTO ← Data ← API`).
Úkoly se ukládají do JSON souboru a aplikace běží ve více instancích lokálně i v Dockeru.
Pro AI asistenty nabízí read-only MCP server.
Součástí repozitáře je i agentní workflow `/issue-to-pr`, které z GitHub issue vytvoří pull request.

## Dokumentace

| Dokument | Obsah |
|---|---|
| [`SOUL.md`](SOUL.md) | „Ústava“ pro AI agenty v repozitáři – role, vrstvení, konvence C#/.NET 10, standardy testů a review |
| [`docs/mcp.md`](docs/mcp.md) | MCP server `/mcp` – nástroje, schémata, chybové stavy, připojení klientů, MCP Inspector |
| [`docs/openapi.json`](docs/openapi.json) | Ověřený snapshot specifikace OpenAPI 3.1 (export z `/openapi/v1.json`) |
| [`docs/benchmark-report.md`](docs/benchmark-report.md) | Technická zpráva: srovnání `/issue-to-pr` a interaktivního GitHub Copilota |
| [`docs/issue-to-pr.md`](docs/issue-to-pr.md) | Vyhodnocení workflow `/issue-to-pr` a automatického C# revieweru |
| [`WORKLOG.md`](WORKLOG.md) | Evidence práce týmu, PR a code review |
| [`tests/load-tests/README.md`](tests/load-tests/README.md) | Zátěžové testy v k6 |

## Struktura repozitáře

```text
UAI.ZeroVP.sln                      solution – sestavuje se vždy z kořene
SOUL.md                             pravidla pro AI agenty (konvence, vrstvení, review)
WORKLOG.md                          evidence práce týmu
Dockerfile                          vícefázový build kontejneru
compose.yaml                        Docker Compose – dvě instance API se sdíleným svazkem
.github/
├─ workflows/ci.yml                 CI: restore → bezpečnostní sken → build → test
└─ prompts/                         slash příkazy pro GitHub Copilot (VS Code)
.agents/skills.json                 registrace skillů pro Antigravity
skills/
├─ csharp-reviewer/                 automatické read-only review PR proti SOUL.md (SKILL.md, agents/, prompts/)
└─ issue-to-pr/                     workflow /issue-to-pr (SKILL.md, agents/, prompts/, rules/, scripts/)
src/
├─ UAI.ZeroVP.DTO/                  kontrakt API (DTO, výčet TodoPriority)
│  ├─ Requests/                     vstupní DTO (Create/Update/RepeatTodoItemRequest)
│  ├─ Responses/                    výstupní DTO (TodoItemDto, InstanceInfoDto)
│  └─ Enums/                        výčet TodoPriority
├─ UAI.ZeroVP.Data/                 entita, ITodoRepository, paměťové úložiště + JSON perzistence
│  ├─ Abstractions/                 ITodoRepository, výčet TodoStatus
│  ├─ Entities/                     neměnný record TodoItem
│  ├─ InMemory/                     InMemoryTodoRepository, InMemoryTodoOptions, TodoStorageHostedService
│  └─ DependencyInjection/          registrace AddInMemoryTodoData
└─ UAI.ZeroVP.API/                  Program.cs (služby, pipeline, Serilog)
   ├─ Controllers/                  TodosController, InfoController
   ├─ Mapping/                      TodoMapper, převod ?isCompleted na TodoStatus?
   ├─ Mcp/                          read-only MCP nástroje TodoMcpTools
   ├─ Middleware/                   ResponseTimeMiddleware
   └─ Runtime/                      ApplicationRuntimeInfo (verze API, čas startu)
tests/
├─ UAI.ZeroVP.UnitTests/            xUnit + Moq – unit a integrační testy (254 testů)
│  ├─ Controllers/                  testy kontrolerů
│  ├─ Data/                         repozitář a JSON perzistence
│  ├─ Mapping/                      TodoMapper, validace DTO, úkoly uživatele
│  ├─ Mcp/                          MCP nástroje a integrační testy /mcp
│  ├─ Middleware/                   ResponseTimeMiddleware
│  ├─ Runtime/                      ApplicationRuntimeInfo
│  └─ Fixtures/                     sdílený McpTestFixture
└─ load-tests/                      zátěžové testy k6
docs/
├─ mcp.md                           dokumentace MCP serveru
├─ openapi.json                     snapshot specifikace OpenAPI
├─ benchmark-report.md              srovnávací technická zpráva
├─ issue-to-pr.md                   vyhodnocení /issue-to-pr a C# revieweru
└─ benchmark/transcripts/           záznamy běhů agentů
```

## Architektura (3 vrstvy)

```mermaid
flowchart LR
    DTO["UAI.ZeroVP.DTO<br/>kontrakt API"]
    Data["UAI.ZeroVP.Data<br/>entita + úložiště"]
    API["UAI.ZeroVP.API<br/>REST + MCP"]
    Tests["UAI.ZeroVP.UnitTests"]
    Data --> DTO
    API --> Data
    API --> DTO
    Tests --> API
    Tests --> Data
```

Šipka znamená „odkazuje na“. Reference vedou jedním směrem: **DTO ← Data ← API ← UnitTests** (testy odkazují i přímo na Data).

| Projekt | Typ | Obsah | Závislosti |
|---|---|---|---|
| `UAI.ZeroVP.DTO` | Class library | Kontrakt API – `TodoItemDto`, `CreateTodoItemRequest`, `RepeatTodoItemRequest`, `UpdateTodoItemRequest`, `InstanceInfoDto`, výčet `TodoPriority`; validace přes DataAnnotations | žádné |
| `UAI.ZeroVP.Data` | Class library | Entita `TodoItem`, rozhraní `ITodoRepository`, implementace `InMemoryTodoRepository`, perzistence `TodoStorageHostedService`, registrace do DI | `DTO` |
| `UAI.ZeroVP.API` | ASP.NET Core Web API | `TodosController`, `InfoController`, `TodoMapper` (entita ↔ DTO), `ResponseTimeMiddleware`, MCP nástroje `TodoMcpTools`, konfigurace pipeline | `DTO`, `Data` |

Kontrolery i MCP nástroje znají jen rozhraní `ITodoRepository`. Výměna úložiště
(např. za databázi) se jich proto nedotkne. Chybové odpovědi mají jednotný tvar
`ProblemDetails` / `ValidationProblemDetails` (RFC 9457).

## Úložiště dat a perzistence

Úložiště `InMemoryTodoRepository` drží úkoly v operační paměti (`Dictionary` chráněný zámkem `SemaphoreSlim`) a navíc je
umí **trvale ukládat do JSON souboru**, takže úkoly přežijí restart aplikace i kontejneru.

* **Cesta k souboru** (`appsettings.json`):
  ```jsonc
  "Todo": {
    "SeedSampleData": true,
    "StorageFilePath": "data/todos.json"
  }
  ```
  V kontejneru se cesta přepisuje proměnnou prostředí `Todo__StorageFilePath=/app/data/todos.json`.
  Když je `StorageFilePath` nastavené na `null` (např. v testech), repozitář pracuje jen v paměti.
* **Start** (`TodoStorageHostedService.StartAsync` → `InitializeAsync`, ještě před prvním požadavkem):
  * Nejdřív se ověří, že do adresáře se souborem jde zapisovat. Když ne (např. špatná práva svazku),
    aplikace vůbec nenastartuje a do logu zapíše původní výjimku (`UnauthorizedAccessException` nebo `IOException`).
  * Platný soubor → načtou se z něj uložené úkoly. Ukázková data se nepřidávají.
  * Soubor chybí → začíná se načisto, vloží se 18 ukázkových úkolů (pokud `SeedSampleData: true`)
    a hned se zapíše výchozí soubor.
  * Poškozený nebo neplatný soubor (neplatný JSON, prázdné `Id`/`UserId`, duplicitní `Id`) → aplikace
    při startu spadne na výjimce `JsonException` (Fail-Fast) a poškozený soubor nepřepíše.
* **Okamžitý zápis (write-through):** každá změna (`POST`, `PUT`, `DELETE`, `complete`, `repeat`) se zapíše
  do souboru ještě před odpovědí. Nejdřív se zapíše dočasný soubor `todos.json.tmp` a ten pak nahradí
  původní, takže soubor nikdy nezůstane rozepsaný. Data se tak neztratí ani při tvrdém ukončení procesu
  (`kill -9`, pád kontejneru).
* **Více instancí nad jedním souborem** (`api-1` a `api-2` v Docker Compose): každá operace si vezme
  zámek `todos.json.lock` (soubor otevřený výhradně, `FileShare.None`), načte aktuální stav souboru
  a teprve pak čte nebo zapisuje. Instance proto vidí změny té druhé hned a nepřepisují si je.
  Když zámek drží druhá instance, operace chvíli počká (nejvýš 10 s).
* **Vypnutí:** `TodoStorageHostedService.StopAsync` zapíše jen úkoly, které se nepodařilo uložit za běhu
  (např. když někdo soubor za běhu smazal). Běžně je vše uložené a soubor se nepřepisuje.

## Logování

Za rozhraním `ILogger<T>` je **Serilog**. `Program.cs` volá `builder.Host.UseSerilog()`, takže všechny
`ILogger<T>` v aplikaci (kontrolery, repozitář, `TodoStorageHostedService`, middleware) i logy ASP.NET Core
jdou přes Serilog. Ten zapisuje:

* **do konzole** – v Dockeru je vidí `docker compose logs`,
* **do souboru** `app-YYYYMMDD.log` (každý den nový soubor) ve složce s daty aplikace:
  * Windows: `%LOCALAPPDATA%\UAI.ZeroVP\logs` (např. `C:\Users\<uživatel>\AppData\Local\UAI.ZeroVP\logs`),
  * Linux a kontejner: `~/.local/share/UAI.ZeroVP/logs` (v kontejneru tedy uvnitř kontejneru, ne na sdíleném svazku),
  * když složku nejde určit, složka `logs` vedle aplikace.

Loguje se od úrovně `Information`, u `Microsoft.AspNetCore` až od `Warning`. Každý HTTP požadavek
zapíše jeden řádek přes `UseSerilogRequestLogging`.

## Spuštění

### Jedna instance

```bash
dotnet run --project src/UAI.ZeroVP.API
```

API naslouchá na `http://localhost:5258`. Kořen `/` přesměruje na Swagger UI
(nebo na seznam úkolů, pokud je Swagger vypnutý).

### Více instancí souběžně na localhostu

Pro souběžný běh bez kolize portů jsou v `launchSettings.json` připravené dva profily.
Každý příkaz spusťte ve vlastním terminálu:

```bash
# 1. instance – http://localhost:5258, InstanceId = instance-1
dotnet run --project src/UAI.ZeroVP.API --launch-profile instance-1

# 2. instance – http://localhost:5259, InstanceId = instance-2
dotnet run --project src/UAI.ZeroVP.API --launch-profile instance-2
```

Obě instance používají stejný soubor `data/todos.json`. V odpovědi na `GET /api/info` se
liší hodnotou `instanceId`.

### Docker a Docker Compose

* **`Dockerfile`** (vícefázový):
  * build v `mcr.microsoft.com/dotnet/sdk:10.0`; `dotnet restore` nad projektovými soubory proběhne před kopírováním zdrojáků, takže se vrstva s balíčky cachuje,
  * běh v odlehčeném `mcr.microsoft.com/dotnet/aspnet:10.0` pod neprivilegovaným uživatelem `USER $APP_UID`,
  * `HEALTHCHECK` volá `curl http://localhost:8080/health`.
* **`compose.yaml`** spustí dvě repliky API:

  ```bash
  docker compose up --build
  ```

  | Služba | Adresa na hostiteli | `InstanceId` |
  |---|---|---|
  | `api-1` | `http://localhost:5258` (`/swagger`) | `api-1` |
  | `api-2` | `http://localhost:5259` (`/swagger`) | `api-2` |

  Obě repliky sdílejí pojmenovaný svazek `todo-data:/app/data` se souborem `todos.json`.
  Běží v prostředí `Production`, Swagger je zapnutý přes `Swagger__Enabled=true` a `/mcp` je výchozím nastavením vypnuté (`Mcp__Enabled=false`; pro lokální testování lze přepnout na `true`).

Sestavení samotného image: `docker build -t zerovp .` (vždy z kořene repozitáře).

## Endpointy

| Metoda | Cesta | Popis |
|---|---|---|
| `GET` | `/api/todos` | Seznam úkolů; volitelné filtry `?isCompleted=true\|false` a `?userId=...` (`200 OK`) |
| `GET` | `/api/todos/{id}` | Detail úkolu (`200 OK`, nebo `404` + `ProblemDetails`, pokud neexistuje) |
| `POST` | `/api/todos` | Založení úkolu → `201 Created` + hlavička `Location` (`400` + `ValidationProblemDetails`) |
| `POST` | `/api/todos/repeat` | Založení týdenní řady úkolů → `201 Created` (`400` + `ValidationProblemDetails`) |
| `PUT` | `/api/todos/{id}` | Úplná aktualizace úkolu → `200 OK` (nalezen a upraven), `404` + `ProblemDetails` (nic k úpravě), `400` + `ValidationProblemDetails` |
| `POST` | `/api/todos/{id}/complete` | Označení úkolu za dokončený → `200 OK` (nalezen a dokončen), `404` + `ProblemDetails` (neexistuje) |
| `DELETE` | `/api/todos/{id}` | Smazání úkolu → `204 No Content` (nalezen a smazán), `404` + `ProblemDetails` (nic ke smazání) |
| `GET` | `/api/info` | Informace o instanci (`instanceId`, `machineName`, prostředí, `version` z `Api:Version`, `uptime`, počet úkolů) |
| `GET` | `/health` | Kontrola zdraví (text `Healthy`) – volá ji `HEALTHCHECK` v Dockerfile; ve specifikaci OpenAPI není |
| `GET` | `/swagger` | Swagger UI |
| `GET` | `/openapi/v1.json` | Specifikace OpenAPI (verze z `Api:Version`, výchozí `v1`) |
| `POST` | `/mcp` | Read-only MCP server pro AI asistenty (zapnuto jen při `Mcp:Enabled = true`) – viz [`docs/mcp.md`](docs/mcp.md) |

Všechny akce `/api/todos` a `/api/info` navíc při neočekávané chybě serveru vrací `500` + `ProblemDetails` (RFC 9457).

Připravené požadavky k odzkoušení jsou v souboru [`src/UAI.ZeroVP.API/UAI.ZeroVP.API.http`](src/UAI.ZeroVP.API/UAI.ZeroVP.API.http).

### Identifikace uživatele a filtr „Moje úkoly“ (`?userId=...`)

Každý úkol musí mít vlastníka `userId` (např. uživatelské jméno nebo e-mail):
* **DTO a validace:** pole `userId` je povinné v `TodoItemDto`, `CreateTodoItemRequest`, `RepeatTodoItemRequest` a `UpdateTodoItemRequest` (`[Required]`, `1–200` znaků přes `[StringLength(200, MinimumLength = 1)]`). Chybějící nebo prázdné `userId` vrátí `400 ValidationProblemDetails`.
* **Normalizace a fail-fast načítání:** okrajové mezery se při mapování ořežou (`Trim()`). Každý záznam v `todos.json` musí mít neprázdné `userId` – při načtení neúplného nebo poškozeného souboru aplikace vyhodí `JsonException` (Fail-Fast) a soubor neupravuje.
* **Filtrování:** `GET /api/todos?userId=jan.novak` vrátí jen úkoly daného uživatele. Filtr jde kombinovat s `?isCompleted=false`. Bez `userId` (nebo s prázdným) se vrátí úkoly všech uživatelů.

### Termín splnění (`dueAtUtc`)

`POST /api/todos` (`CreateTodoItemRequest`) i `PUT /api/todos/{id}` (`UpdateTodoItemRequest`) přijímají volitelné pole
`dueAtUtc` (DateTimeOffset, např. `"2026-12-20T09:00:00Z"`):
* **Převod na UTC:** hodnota s jiným posunem (např. `+01:00`) se uloží jako stejný okamžik v UTC.
* **`POST`:** bez `dueAtUtc` (nebo s `null`) úkol termín nemá.
* **`PUT`:** jde o úplnou aktualizaci, takže `dueAtUtc: null` nebo chybějící pole existující termín **smaže**.
  Pokud chcete termín zachovat, pošlete ho v těle znovu.

### Týdenní opakování úkolů (`POST /api/todos/repeat`)

Jednou atomickou operací založí první úkol a zadaný počet dalších týdenních opakování.

**Tělo požadavku (`RepeatTodoItemRequest`):**
- `title` (string, povinný, 1–200 znaků): název úkolu.
- `description` (string, volitelný, max 1000 znaků): popis úkolu.
- `priority` (`Low` | `Normal` | `High`, výchozí `Normal`): priorita úkolu.
- `firstDueAtUtc` (DateTimeOffset, povinný): datum a čas prvního výskytu v UTC.
- `repeatCount` (int, povinný, 1–52): počet dalších týdenních opakování po prvním termínu.
- `userId` (string, povinný, 1–200 znaků): vlastník úkolů přiřazený všem vytvořeným výskytům.

Například `repeatCount: 3` vytvoří **4 samostatné úkoly** s termíny `firstDueAtUtc`, +7, +14 a +21 dní.
Odpověď `201 Created` obsahuje seznam vytvořených `TodoItemDto`, každý s vlastním `id` a `dueAtUtc`.
Při neplatném vstupu vrátí API `400 Bad Request` a nevytvoří žádný úkol.
Úkoly zakládané přes `POST /api/todos` zůstávají zpětně kompatibilní: `dueAtUtc` je volitelné a bez něj je `null`.

> **Rozsah:** jednotlivé výskyty jsou na sobě nezávislé běžné úkoly, nejde o trvalé pravidlo opakování.
> Dokončení nebo smazání jednoho výskytu ostatní neovlivní.

### Rychlý test

```bash
# Všechny úkoly
curl http://localhost:5258/api/todos

# Otevřené úkoly konkrétního uživatele
curl "http://localhost:5258/api/todos?userId=jan.novak&isCompleted=false"

# Založení úkolu
curl -X POST http://localhost:5258/api/todos \
  -H "Content-Type: application/json" \
  -d '{"title":"Napsat Dockerfile","priority":"High","userId":"jan.novak"}'

# Týdenní řada (první výskyt + 3 opakování = 4 úkoly)
curl -X POST http://localhost:5258/api/todos/repeat \
  -H "Content-Type: application/json" \
  -d '{"title":"Týdenní status","priority":"High","firstDueAtUtc":"2026-10-26T09:00:00Z","repeatCount":3,"userId":"jan.novak"}'

# Informace o instanci
curl http://localhost:5258/api/info
```

## Swagger / OpenAPI

Specifikaci OpenAPI 3.1 generuje vestavěná knihovna .NET 10 (`Microsoft.AspNetCore.OpenApi`)
a vystavuje ji na `/openapi/v1.json`. Balíček `Swashbuckle.AspNetCore.SwaggerUI` k ní přidává jen
interaktivní rozhraní na `/swagger`; druhý generátor dokumentu se nepoužívá.

* Popisy operací, parametrů a vlastností (včetně ukázkových hodnot) pocházejí z XML komentářů.
  Všechny tři projekty proto mají zapnuté `<GenerateDocumentationFile>`.
* Výčty jsou ve specifikaci i v odpovědích řetězce (`"Low"`, `"Normal"`, `"High"`).
* Chybové odpovědi jsou popsané jako `ProblemDetails` (`404`, `500`) a `ValidationProblemDetails` (`400`).
* Ověřený snapshot specifikace je uložen v [`docs/openapi.json`](docs/openapi.json). Po změně API ho přegenerujte:

  ```bash
  dotnet run --project src/UAI.ZeroVP.API                                   # terminál 1
  curl -s http://localhost:5258/openapi/v1.json -o docs/openapi.json        # terminál 2, až API naběhne
  ```

  Na Windows mají zdrojáky v pracovní kopii konce řádků CRLF, takže víceřádkové popisy z XML komentářů
  obsahují `\r\n`. Ve snapshotu je nahraďte za `\n`, ať nezávisí na tom, kde se generoval.

Swagger je zapnutý v prostředí Development a vypnutý v Production. Přepíná se nastavením nebo proměnnou prostředí:

```jsonc
// appsettings.json
"Swagger": { "Enabled": true }
```

```bash
ASPNETCORE_ENVIRONMENT=Production Swagger__Enabled=true dotnet UAI.ZeroVP.API.dll
```

## MCP server (`/mcp`)

Aplikace vystavuje read-only server podle standardu **Model Context Protocol** na `http://localhost:5258/mcp`
(balíček `ModelContextProtocol.AspNetCore`, transport Streamable HTTP). Nabízí dva nástroje,
`list_todos` (filtry `isCompleted`, `userId`) a `get_todo` (`id`). Nemá žádné zápisové operace, resources ani prompts.

> [!WARNING]
> Endpoint `/mcp` je **bez autentizace** a je určený jen pro lokální vývoj a výuku. Nevystavujte ho do veřejné sítě.
> V prostředí `Production` (`appsettings.json`) je proto výchozím nastavením **vypnutý** (`Mcp:Enabled = false`, vrací `404`), v `Development` (`appsettings.Development.json`) je zapnutý (`Mcp:Enabled = true`). V kontejneru ho lze zapnout proměnnou prostředí `Mcp__Enabled=true`.

Podrobnosti najdete v **[`docs/mcp.md`](docs/mcp.md)**: schémata nástrojů, chybové stavy, MCP Inspector,
nastavení VS Code/GitHub Copilot a Antigravity a poznámka ke škálování.

## Testy

### Unit a integrační testy

Projekt `tests/UAI.ZeroVP.UnitTests` (xUnit, Moq) obsahuje **254 testů**: repozitář, JSON perzistenci,
mapování, kontrolery, middleware, MCP nástroje a integrační testy endpointu `/mcp`.

```bash
dotnet test UAI.ZeroVP.sln -c Release
```

### Ověřovací skript `verify-and-test.ps1`

Pomocný skript workflow `/issue-to-pr` běží ve Windows PowerShellu 5.1 (`powershell`, součást Windows)
i v PowerShellu 7+ (`pwsh`, Windows/macOS/Linux). Dělá tři věci:
1. kontroluje (a opravuje) UTF-8 s BOM u změněných `.cs` souborů,
2. spouští `git diff --check`,
3. spouští testy v Release a vypíše chyby kompilátoru i neúspěšné testy ve strukturované podobě.

```powershell
# Windows PowerShell 5.1
powershell -NoProfile -ExecutionPolicy Bypass -File skills/issue-to-pr/scripts/verify-and-test.ps1

# PowerShell 7+ (Windows, macOS, Linux)
pwsh skills/issue-to-pr/scripts/verify-and-test.ps1                 # vše
pwsh skills/issue-to-pr/scripts/verify-and-test.ps1 -CheckOnly      # BOM jen kontroluje, neopravuje
pwsh skills/issue-to-pr/scripts/verify-and-test.ps1 -Filter "FullyQualifiedName~Mcp"
```

Další přepínače: `-BaseRef <větev>` (výchozí `main`), `-NoBuild`, `-SkipDiffCheck`, `-SkipTests`.

### Zátěžové testy (k6)

Skript [`tests/load-tests/api-load-test.js`](tests/load-tests/api-load-test.js) zatěžuje `GET /api/todos` a `GET /api/info`
až 50 souběžnými uživateli. Podmínkou je, aby 95 % požadavků odpovědělo do 500 ms.

```bash
dotnet run -c Release --project src/UAI.ZeroVP.API --launch-profile http   # terminál 1
k6 run tests/load-tests/api-load-test.js                                     # terminál 2
```

Podrobnosti a výsledky: [`tests/load-tests/README.md`](tests/load-tests/README.md).

## Continuous Integration & DevSecOps

Workflow `CI` (`.github/workflows/ci.yml`) běží v GitHub Actions při každém pushi do `main`, `feature/**`
a `fix/**` a u každého pull requestu do `main`. Na `ubuntu-latest` s .NET `10.0.x` provede:

1. `dotnet restore` s cachováním NuGet balíčků,
2. **bezpečnostní kontrolu** zranitelných balíčků (`dotnet list ... package --vulnerable --include-transitive`); nalezená zranitelnost shodí běh,
3. `dotnet build` v Release,
4. `dotnet test` v Release – všech 254 testů.

Novější push do stejné větve zruší starší, ještě běžící běh.

Lokální reprodukce z kořene repozitáře:

```bash
dotnet restore UAI.ZeroVP.sln
dotnet list UAI.ZeroVP.sln package --vulnerable --include-transitive
dotnet build UAI.ZeroVP.sln --no-restore -c Release
dotnet test UAI.ZeroVP.sln --no-build -c Release
```

**Pull request smí být sloučen jen se zeleným `CI`.** Když běh selže, otevřete v PR u kontroly `CI`
odkaz *Details* a v jobu `build-and-test` rozbalte krok s ❌. `Security scan` znamená zranitelnost
v závislostech, `Build` chybu kompilace a `Test` neprošlý test. Chybu opravte, ověřte lokálně a pushněte do stejné větve.

## Workflow `/issue-to-pr` a AI agenti

Skill [`skills/issue-to-pr/`](skills/issue-to-pr/SKILL.md) z GitHub issue vytvoří pull request.
Specializovaní subagenti po vrstvách naplánují, implementují a otestují změnu a pak otevřou PR.
Navazující read-only skill [`skills/csharp-reviewer/`](skills/csharp-reviewer/SKILL.md) (`/csharp-reviewer`)
automaticky kontroluje otevřené PR proti [`SOUL.md`](SOUL.md) a publikuje strukturovaný review komentář.
Spouští se z Antigravity (registrace v `.agents/skills.json`), z GitHub Copilota ve VS Code
(`.github/prompts/`) nebo z Claude Code (`.claude/commands/`). Pravidla pro všechny agenty jsou v [`SOUL.md`](SOUL.md).
Výsledky měření a vyhodnocení jsou v [`docs/benchmark-report.md`](docs/benchmark-report.md)
a [`docs/issue-to-pr.md`](docs/issue-to-pr.md).

## Workflow týmu

Každá změna jde přes vlastní větev → commit → pull request do `main` → code review → merge → smazání větve.
Do `main` se přímo nepushuje. Přehled práce a review je ve [`WORKLOG.md`](WORKLOG.md).

## Poznámka ke kódování

Zdrojové soubory jsou uložené jako **UTF-8 s BOM**. Bez BOM dekóduje kompilátor C# na Windows
zdrojový kód systémovou ANSI kódovou stránkou a diakritika v řetězcích se rozbije. Pravidlo
hlídá `.editorconfig` (`charset = utf-8-bom`) a skript `verify-and-test.ps1`. Soubory Dockeru
a konfigurace používají čisté UTF-8 s řádkovými konci LF.

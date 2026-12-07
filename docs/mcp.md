# MCP Server (`/mcp`)

The `UAI.ZeroVP.API` application exposes a **read-only** [Model Context Protocol (MCP)](https://modelcontextprotocol.io) server. AI assistants such as GitHub Copilot, Antigravity/Gemini or Claude can use it to look up ToDo tasks in natural language.

| | |
|---|---|
| **Endpoint** | `http://localhost:5258/mcp` (second local instance: `http://localhost:5259/mcp`) |
| **Package** | [`ModelContextProtocol.AspNetCore`](https://www.nuget.org/packages/ModelContextProtocol.AspNetCore) `2.4.0` (official C# SDK) |
| **Transport** | Streamable HTTP (`POST /mcp`, JSON-RPC 2.0, responses as `text/event-stream`) |
| **Server name** | `UAI.ZeroVP.API` |
| **Capabilities** | `tools`, `logging` |
| **Source** | [`src/UAI.ZeroVP.API/Mcp/TodoMcpTools.cs`](../src/UAI.ZeroVP.API/Mcp/TodoMcpTools.cs), wiring in [`Program.cs`](../src/UAI.ZeroVP.API/Program.cs) |

> [!WARNING]
> **Security notice:** `/mcp` is meant **only for local development and teaching**. It has **no authentication or authorization** and reads the local task store. By default it is **enabled in `Development`** and **disabled (`404 Not Found`) in `Production`** via `Mcp:Enabled` (`appsettings.json` / `appsettings.Development.json`). Do not expose it on a public network or the internet.

---

## 1. Architecture

```mermaid
flowchart LR
    C["MCP client<br/>(Copilot, Antigravity, Inspector)"] -->|"JSON-RPC over HTTP"| M["/mcp<br/>MapMcp()"]
    M --> T["TodoMcpTools<br/>(list_todos, get_todo)"]
    R["TodosController<br/>(/api/todos)"] --> I
    T --> I["ITodoRepository<br/>(UAI.ZeroVP.Data)"]
    T --> D["TodoMapper.ToDto()<br/>→ TodoItemDto"]
```

The server lives in the API layer and follows the same rules as the REST controller:

* **Same data, same contract:** `TodoMcpTools` only knows the `ITodoRepository` interface and returns the same `TodoItemDto` objects as `GET /api/todos`. It never references `UAI.ZeroVP.Data.InMemory` directly. The MCP tools and REST API therefore always show the same data, including the JSON persistence (`Todo:StorageFilePath`).
* **Read-only by design:** both tools are registered with `[McpServerTool(ReadOnly = true)]`, so clients get the `readOnlyHint: true` annotation. The server has no tool that creates, updates, completes or deletes tasks. Writes go only through the REST API, where DataAnnotations validation and `ProblemDetails` responses apply.
* **Registration** in `Program.cs`:

  ```csharp
  builder.Services.AddMcpServer()
      .WithHttpTransport()
      .WithTools<TodoMcpTools>();
  // ...
  var mcpEnabled = app.Configuration.GetValue("Mcp:Enabled", app.Environment.IsDevelopment());
  if (mcpEnabled)
  {
      app.MapMcp("/mcp");
  }
  ```

---

## 2. Tools

The tool list below matches a live `tools/list` response from the running server.

### 2.1 `list_todos`

> Lists ToDo tasks sorted by priority and creation time. Optionally filters by completion status and by the user the task belongs to.

| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `isCompleted` | `boolean \| null` | no | `true` = only completed tasks, `false` = only open tasks; omit for all tasks. |
| `userId` | `string \| null` | no | Return only tasks of this user (e.g. `"alice"`); omit for tasks of all users. |

```json
{
  "name": "list_todos",
  "inputSchema": {
    "type": "object",
    "properties": {
      "isCompleted": { "type": ["boolean", "null"], "default": null },
      "userId":      { "type": ["string", "null"],  "default": null }
    }
  },
  "annotations": { "readOnlyHint": true }
}
```

**Result:** a JSON array of `TodoItemDto` objects (`id`, `title`, `description`, `priority` as `"Low" | "Normal" | "High"`, `isCompleted`, `createdAtUtc`, `completedAtUtc`, `dueAtUtc`, and required non-empty `userId`), returned as text content. An empty filter result is an empty array, not an error.

### 2.2 `get_todo`

> Gets the details of a single ToDo task by its ID. Returns an error if no task with this ID exists.

| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `id` | `string` (`format: uuid`) | **yes** | Unique identifier (GUID) of the task. |

```json
{
  "name": "get_todo",
  "inputSchema": {
    "type": "object",
    "properties": {
      "id": { "type": "string", "format": "uuid" }
    },
    "required": ["id"]
  },
  "annotations": { "readOnlyHint": true }
}
```

**Result:** one `TodoItemDto` object.

### 2.3 Error semantics

If no task has the given ID, `get_todo` throws `McpException`. The SDK turns it into a **tool result with `isError: true`**, not a JSON-RPC protocol error. The AI client can read the message and react to it:

```json
{
  "result": {
    "content": [
      { "type": "text", "text": "An error occurred invoking 'get_todo': Task with ID '00000000-0000-0000-0000-000000000001' was not found." }
    ],
    "isError": true
  },
  "id": 5,
  "jsonrpc": "2.0"
}
```

Calling an unknown method (see section 3) does produce a JSON-RPC error (`-32601 Method not found`).

---

## 3. Resources and prompts

The server **intentionally exposes tools only**:

| MCP feature | Exposed? | Reason |
|---|---|---|
| Tools | ✅ `list_todos`, `get_todo` | Parameterised, read-only queries are all an assistant needs to answer questions about tasks. |
| Resources | ❌ | Every task is already reachable through `get_todo`. A resource per task would duplicate it and would need to be re-listed whenever data changes. |
| Prompts | ❌ | The assistant writes its own prompts; the server stays a pure data source. |
| Write tools | ❌ | Kept out on purpose for safety. Creating or changing tasks without authentication from an LLM would be risky. Use the REST API (`POST/PUT/DELETE /api/todos`) instead. |

The server's `initialize` response advertises only `tools` and `logging`, so `resources/list` and `prompts/list` return `-32601 Method '…' is not available.`

---

## 4. Scalability note (unbounded listing)

`list_todos` returns **all matching tasks at once, without pagination**.

* **Why:** the project is a teaching application with tens of in-memory tasks (18 seeded items). One call gives the assistant a full overview and keeps the client code simple.
* **Production:** with thousands of tasks, one unbounded response could fill the assistant's context window and drive up latency and token cost. Add cursor-based pagination (or `limit` with `cursor`/`offset` parameters) and an upper bound on page size before using a design like this on real data.

The same note is in the XML `<remarks>` of `TodoMcpTools.ListTodos`.

---

## 5. Running and inspecting the server

### 5.1 Start the API

```bash
dotnet run --project src/UAI.ZeroVP.API            # http://localhost:5258/mcp
```

With Docker Compose (`docker compose up --build`), both containers run in `Production` with `Mcp__Enabled: "false"` by default (`404 Not Found` on `/mcp`). Set `Mcp__Enabled: "true"` in `compose.yaml` (or via environment override) to expose `http://localhost:5258/mcp` (`api-1`) and `http://localhost:5259/mcp` (`api-2`).

### 5.2 MCP Inspector

[MCP Inspector](https://github.com/modelcontextprotocol/inspector) is the official interactive debugging tool (requires Node.js):

```bash
npx @modelcontextprotocol/inspector
```

1. Open the URL printed in the terminal (usually `http://localhost:6274`).
2. **Transport Type:** `Streamable HTTP`. **URL:** `http://localhost:5258/mcp`. Click **Connect**.
3. **Tools → List Tools** shows `list_todos` and `get_todo` with their input schemas.
4. Run `list_todos` with `userId = alice`, copy an `id` from the result, then run `get_todo` with that ID.
5. Run `get_todo` with a random GUID to see the `isError: true` result.

### 5.3 Raw JSON-RPC with `curl`

```bash
curl -s http://localhost:5258/mcp \
  -H "Content-Type: application/json" \
  -H "Accept: application/json, text/event-stream" \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/list"}'
```

---

## 6. Client setup

All clients connect with the **HTTP** (Streamable HTTP) transport. The legacy SSE endpoint (`/mcp/sse`) is not available.

### GitHub Copilot in VS Code

Create `.vscode/mcp.json` in the workspace. Then start the server from the file or from **MCP: List Servers**, and use Copilot Chat in **Agent** mode:

```json
{
  "servers": {
    "todo-api": {
      "type": "http",
      "url": "http://localhost:5258/mcp"
    }
  }
}
```

### Antigravity (Gemini)

Open **Agent panel → … → MCP Servers → Manage MCP Servers → View raw config** and add the server to `mcp_config.json`:

```json
{
  "mcpServers": {
    "todo-api": {
      "serverUrl": "http://localhost:5258/mcp"
    }
  }
}
```

### Example questions

* *"Which open tasks does alice have, and what is their priority?"* → `list_todos` with `{"userId": "alice", "isCompleted": false}`
* *"Show me all high-priority tasks and their due dates."* → `list_todos`, then the assistant filters by `priority`
* *"Show the details of task 7f5556a2-3064-4eb5-9a0d-b52def369d2d."* → `get_todo` with `{"id": "…"}`

---

## 7. Tests

The MCP server is covered by the regular test suite (`dotnet test UAI.ZeroVP.sln -c Release`):

| File | What it verifies |
|---|---|
| [`TodoMcpToolsTests.cs`](../tests/UAI.ZeroVP.UnitTests/Mcp/TodoMcpToolsTests.cs) | Tool logic against a mocked `ITodoRepository` (filters, mapping, `McpException` for an unknown ID). |
| [`McpServerIntegrationTests.cs`](../tests/UAI.ZeroVP.UnitTests/Mcp/McpServerIntegrationTests.cs) | The real `/mcp` endpoint through an MCP client: tool discovery, published input schemas, `readOnlyHint`, tool calls and `isError` results. |
| [`McpTestFixture.cs`](../tests/UAI.ZeroVP.UnitTests/Fixtures/McpTestFixture.cs), [`McpTestFixtureTests.cs`](../tests/UAI.ZeroVP.UnitTests/Mcp/McpTestFixtureTests.cs) | A single shared in-process test host for all MCP integration tests. |

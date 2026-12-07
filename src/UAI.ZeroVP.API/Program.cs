using System.Text.Json.Serialization;
using Microsoft.OpenApi;
using UAI.ZeroVP.API.Mcp;
using UAI.ZeroVP.API.Middleware;
using UAI.ZeroVP.API.Runtime;
using UAI.ZeroVP.Data.DependencyInjection;
using UAI.ZeroVP.Data.InMemory;
using Serilog;
using Serilog.Events;

// Logy ukladame do uzivatelskych dat aplikace: C:\Users\<Username>\AppData\Local\UAI.ZeroVP\logs
// (standardni misto pro runtime data, neni potreba admin prav). Na Linuxu/v kontejneru
// to odpovida ~/.local/share/UAI.ZeroVP/logs; kdyz slozku nelze urcit, zustane vedle aplikace.
var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
var logDirectory = string.IsNullOrEmpty(localAppData)
    ? Path.Combine(AppContext.BaseDirectory, "logs")
    : Path.Combine(localAppData, "UAI.ZeroVP", "logs");

Log.Logger = new LoggerConfiguration()
    // Zaznamenává zprávy od úrovně 'Information' výše (Info, Warning, Error, Fatal).
    .MinimumLevel.Information()
    // globalne zaznamenavame zpravu od urovne 'Information', ale pro tento framework az od urovne Warning (Warning, Error, Fatal)
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    // Umožňuje automaticky připojovat k záznamům dynamická metadata
    .Enrich.FromLogContext()
    // Vypis do terminalu
    .WriteTo.Console()
    // Zapis do souboru v logDirectory
    .WriteTo.File(
        // umisteni cilove slozky
        path: Path.Combine(logDirectory, "app-.log"),
        // kazdy den o se vytvori novy soubor pro logs
        rollingInterval: RollingInterval.Day,
        // presna struktura 
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [Event: {SourceContext}] Result: {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    Log.ForContext("SourceContext", "Program").Information("Aplikace startuje");

    var builder = WebApplication.CreateBuilder(args);

    // Předání správy logování frameworku do rukou Serilogu
    builder.Host.UseSerilog();

    // --- Služby ---------------------------------------------------------------

    builder.Services.AddControllers()
        .AddJsonOptions(options =>
        {
            // Výčty posílá API jako řetězce ("High"), ne jako čísla – čitelnější v curl i ve Swaggeru.
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

    // The OpenAPI generator reads the minimal-API JSON options, not the MVC ones above,
    // so the same converter is needed here for enums to be documented as strings.
    builder.Services.ConfigureHttpJsonOptions(options =>
        options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

    // Jednotné chybové odpovědi ve formátu ProblemDetails (RFC 9457).
    builder.Services.AddProblemDetails();

    // Jednotný zdroj pravdy pro verzi API – čte se jednou a sdílí se mezi OpenAPI a /api/info.
    var apiVersion = ApplicationRuntimeInfo.ResolveApiVersion(builder.Configuration);

    // Zdroj času jako služba – kontrolery i repozitář si ho berou z DI.
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton(sp =>
        new ApplicationRuntimeInfo(sp.GetRequiredService<TimeProvider>().GetUtcNow(), apiVersion));

    // Datová vrstva: paměťové úložiště. Nastavení se čte ze sekce "Todo",
    // v kontejneru ho lze přepsat proměnnou prostředí Todo__SeedSampleData.
    builder.Services.AddInMemoryTodoData(options =>
        builder.Configuration.GetSection(InMemoryTodoOptions.SectionName).Bind(options));

    // Kontrola zdraví aplikace – později ji využije HEALTHCHECK v Dockerfile.
    builder.Services.AddHealthChecks();

    // Read-only MCP server (Model Context Protocol) over the task list – see TodoMcpTools.
    // No authentication: intended for local/development use only, do not expose publicly.
    builder.Services.AddMcpServer()
        .WithHttpTransport()
        .WithTools<TodoMcpTools>();

    // Popis API ve formátu OpenAPI. Dokument generuje vestavěná knihovna .NET 10
    // (Microsoft.AspNetCore.OpenApi) a vystavuje ho na /openapi/v1.json.
    // Swagger UI je pak jen prohlížeč tohoto dokumentu – žádný druhý generátor.
    builder.Services.AddOpenApi(options =>
    {
        options.AddDocumentTransformer((document, context, cancellationToken) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = "UAI.ZeroVP – ToDo API",
                Version = apiVersion,
                Description = "Ukázkové ToDo API (3vrstvá architektura DTO ← Data ← API). "
                            + "Úkoly se drží v paměti procesu a při každé změně se průběžně ukládají "
                            + "do sdíleného JSON souboru (Todo:StorageFilePath). "
                            + "Read-only MCP server je na /mcp (zapíná se přes Mcp:Enabled)."
            };

            return Task.CompletedTask;
        });
    });

    var app = builder.Build();

    // Eagerly initialize startup timestamp before any HTTP request is served.
    _ = app.Services.GetRequiredService<ApplicationRuntimeInfo>();

    // Swagger UI a /mcp jsou ve vývoji zapnuté; v kontejneru (prostředí Production) se dají
    // zapnout proměnnými prostředí Swagger__Enabled=true a Mcp__Enabled=true.
    var swaggerEnabled = app.Configuration.GetValue("Swagger:Enabled", app.Environment.IsDevelopment());
    var mcpEnabled = app.Configuration.GetValue("Mcp:Enabled", app.Environment.IsDevelopment());

    // --- HTTP pipeline --------------------------------------------------------

    // Měření odezvy je první v pipeline, aby zahrnulo zpracování celého požadavku.
    // Přidá hlavičku X-Response-Time-Ms a nad 500 ms zaloguje varování.
    app.UseMiddleware<ResponseTimeMiddleware>();

    // Bez přesměrování na HTTPS: v kontejneru se vystavuje pouze HTTP port
    // a TLS řeší až reverzní proxy před ním.
    app.UseExceptionHandler();
    app.UseStatusCodePages();

    // Tento řádek zachytí veškeré aktivity na API:
    app.UseSerilogRequestLogging(options =>
    {
        options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    });

    if (swaggerEnabled)
    {
        // Strojově čitelný popis API.
        app.MapOpenApi();

        // Interaktivní dokumentace nad tímto popisem – http://localhost:5258/swagger
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", $"UAI.ZeroVP – ToDo API {apiVersion}");
            options.RoutePrefix = "swagger";
            options.DocumentTitle = "UAI.ZeroVP – ToDo API";
        });
    }

    app.MapHealthChecks("/health");
    app.MapControllers();

    if (mcpEnabled)
    {
        app.MapMcp("/mcp");
    }

    // Kořen vede na Swagger, ať má "docker run" hned co ukázat.
    // Když je Swagger vypnutý, přesměruje rovnou na seznam úkolů.
    app.MapGet("/", () => Results.Redirect(swaggerEnabled ? "/swagger" : "/api/todos"))
    .ExcludeFromDescription();

    app.Run();
}
catch (Exception ex)
{
    // zaznamenani fatalni chyby pri startu
    Log.ForContext("SourceContext", "Program").Fatal(ex, "Aplikace selhala při startu");
    throw;
}
finally
{
    Log.ForContext("SourceContext", "Program").Information("Aplikace ukončena");
    Log.CloseAndFlush();
}

/// <summary>Entry point; public so integration tests can reference <c>Program</c>.</summary>
public partial class Program;

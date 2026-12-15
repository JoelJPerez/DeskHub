using DeskHub.Api.Endpoints;
using DeskHub.Api.Hosting;
using DeskHub.Api.Middleware;
using DeskHub.Application;
using DeskHub.Application.Behaviors;
using DeskHub.Infrastructure;
using DeskHub.Infrastructure.Jobs;
using Hangfire;
using Mediator;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
var isMigrateCommand = args.Contains("migrate", StringComparer.Ordinal);

if (isMigrateCommand)
{
    // El comando migrate no levanta el servidor de Hangfire.
    builder.Configuration["Hangfire:Enabled"] = "false";
}

builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

// Debe registrarse antes que el servidor de Hangfire: los hosted services arrancan en orden.
if (!isMigrateCommand && builder.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    builder.Services.AddHostedService<DatabaseMigrationHostedService>();
}

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddMediator((MediatorOptions options) =>
{
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.Assemblies = [typeof(DeskHub.Application.DependencyInjection)];
    options.PipelineBehaviors = [typeof(LoggingBehavior<,>), typeof(ValidationBehavior<,>)];
});
builder.Services.AddDeskHubApi(builder.Configuration);

var app = builder.Build();

if (isMigrateCommand)
{
    return await CliCommands.MigrateAsync(app.Services);
}

if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    app.UseForwardedHeaders();
}

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // Los errores esperados (400, 401, 404, 409, 422) no se registran como excepciones no controladas.
    SuppressDiagnosticsCallback = context => context.HttpContext.Response.StatusCode < StatusCodes.Status500InternalServerError,
});
app.UseStatusCodePages();
app.UseSerilogRequestLogging();
app.UseCors(ApiServices.CorsPolicy);

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseMiddleware<TenantResolutionMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapOpenApi();
if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference(options => options.WithTitle("DeskHub API"));
}

app.MapDeskHubHealthChecks();
app.MapPlatformEndpoints();
app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapTeamEndpoints();
app.MapTicketEndpoints();
app.MapAttachmentEndpoints();
app.MapViewEndpoints();

var dashboard = app.Services.GetRequiredService<HangfireDashboardOptions>();
if (app.Configuration.GetValue("Hangfire:Enabled", defaultValue: true) && dashboard.IsConfigured)
{
    app.MapHangfireDashboard("/ops/hangfire", new DashboardOptions
    {
        Authorization = [new HangfireDashboardAuthorization(dashboard)],
        DashboardTitle = "DeskHub · Jobs",
        DisplayStorageConnectionString = false,
    });
}

await app.RunAsync();
return 0;

using DeskHub.Application.Abstractions;
using DeskHub.Infrastructure.Identity;
using DeskHub.Infrastructure.Jobs;
using DeskHub.Infrastructure.MultiTenancy;
using DeskHub.Infrastructure.Persistence.Catalog;
using DeskHub.Infrastructure.Persistence.Interceptors;
using DeskHub.Infrastructure.Persistence.Tenants;
using Hangfire;
using Hangfire.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DeskHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<TenancyOptions>()
            .Bind(configuration.GetSection(TenancyOptions.Section))
            .Validate(o => !o.Validate().Any(), "La sección Tenancy no es válida: revise CredentialSecrets y ActiveCredentialVersion.")
            .ValidateOnStart();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.Section))
            .ValidateDataAnnotations()
            .Validate(o => o.HasStrongKey, $"Jwt:SigningKey debe tener al menos {JwtOptions.MinSigningKeyBytes} bytes.")
            .ValidateOnStart();

        AddPersistence(services);
        AddMultiTenancy(services);

        // Adjuntos: la ruta relativa se resuelve contra la raíz de la aplicación (ContentRoot).
        services.AddSingleton(sp =>
        {
            var storage = configuration.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new StorageOptions();
            var contentRoot = sp.GetService<Microsoft.Extensions.Hosting.IHostEnvironment>()?.ContentRootPath ?? AppContext.BaseDirectory;
            storage.AttachmentsPath = Path.GetFullPath(Path.Combine(contentRoot, storage.AttachmentsPath));
            return storage;
        });
        services.AddScoped<IFileStorage, Storage.LocalFileStorage>();

        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();

        AddJobs(services, configuration);
        return services;
    }

    private static void AddPersistence(IServiceCollection services)
    {
        services.AddDbContext<CatalogDbContext>((sp, options) =>
            options.UseSqlServer(sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.Catalog, CatalogDbContext.ConfigureSqlServer));
        services.AddScoped<ICatalogDbContext>(sp => sp.GetRequiredService<CatalogDbContext>());

        // La cadena de conexión depende del tenant del scope: sin tenant resuelto, no hay TenantDbContext.
        // El interceptor guarda la actividad del ticket en el mismo SaveChanges y publica los eventos después del commit.
        services.AddScoped<DomainEventInterceptor>();
        services.AddDbContext<TenantDbContext>((sp, options) =>
        {
            var tenant = sp.GetRequiredService<ITenantContext>().Tenant;
            options
                .UseSqlServer(
                    sp.GetRequiredService<TenantConnectionFactory>().CreateConnectionString(tenant),
                    // El detalle del ticket incluye comentarios y adjuntos: una consulta por colección, sin producto cartesiano.
                    sql => sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(sp.GetRequiredService<DomainEventInterceptor>());
        });
        services.AddScoped<ITenantDbContext>(sp => sp.GetRequiredService<TenantDbContext>());
    }

    private static void AddMultiTenancy(IServiceCollection services)
    {
        services.AddHybridCache();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ITenantContextSetter>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ITenantStore, TenantStore>();
        services.AddSingleton<TenantCredentials>();
        services.AddSingleton<TenantConnectionFactory>();
        services.AddSingleton<DatabaseBootstrapper>();
        services.AddScoped<TenantMigrator>();
        services.AddScoped<TenantProvisioner>();
        services.AddSingleton<TenantScopeFactory>();
    }

    private static void AddJobs(IServiceCollection services, IConfiguration configuration)
    {
        var dashboard = configuration.GetSection(HangfireDashboardOptions.Section).Get<HangfireDashboardOptions>() ?? new();
        services.AddSingleton(dashboard);
        services.AddScoped<ProvisionTenantJob>();

        // Los tests y el comando migrate corren sin servidor de Hangfire.
        if (!configuration.GetValue("Hangfire:Enabled", defaultValue: true))
        {
            return;
        }

        services.AddHangfire((sp, config) => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(
                sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.Catalog,
                new SqlServerStorageOptions
                {
                    SchemaName = DatabaseBootstrapper.HangfireSchema,

                    // El schema lo instala la identidad admin en el bootstrap; deskhub_app no tiene permisos de DDL.
                    PrepareSchemaIfNecessary = false,

                    // Evita una consulta al crear el storage, que puede ocurrir antes del bootstrap de la base de datos.
                    TryAutoDetectSchemaDependentOptions = false,
                    SqlClientFactory = Microsoft.Data.SqlClient.SqlClientFactory.Instance,
                }));

        services.AddHangfireServer(options => options.Queues = [ProvisionTenantJob.Queue, "default"]);
        services.AddScoped<ITenantProvisioningScheduler, HangfireProvisioningScheduler>();
    }
}

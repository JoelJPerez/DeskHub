using System.Globalization;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registra los validadores. Mediator (source generator) se registra en el composition root,
    /// porque el generador corre en el proyecto que llama a <c>AddMediator</c>.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Mensajes de validación siempre en español, sin importar la cultura del servidor.
        ValidatorOptions.Global.LanguageManager.Culture = CultureInfo.GetCultureInfo("es");

        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, ServiceLifetime.Scoped, includeInternalTypes: true);
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<Features.Auth.SessionIssuer>();
        services.AddScoped<Features.Tickets.TicketAccess>();
        services.AddScoped<Features.Tickets.TicketMapper>();
        services.AddScoped<Features.Tickets.RoundRobinAssigner>();
        services.AddScoped<Features.Views.SavedViewResolver>();
        return services;
    }
}

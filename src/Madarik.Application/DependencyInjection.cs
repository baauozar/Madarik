using System.Reflection;
using FluentValidation;
using Madarik.Application.Common.Behaviors;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace Madarik.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        var assembly = Assembly.GetExecutingAssembly();

        services.AddValidatorsFromAssembly(assembly);
        services.AddScoped<IClassroomAccess, ClassroomAccessService>();
        services.AddScoped<CourseCompletionService>();

        // Pipeline order: tracing and metrics (wraps everything, even validation failures) -> input sanitization -> validation -> public cache clearing
        // (the last runs only after the handler succeeds, and only for commands that carry IInvalidatesPublicCache; IPublicCacheInvalidator comes from the UI).
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(TelemetryPipelineBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(InputSanitizationPipelineBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationPipelineBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(PublicCacheInvalidationBehavior<,>));
        return services;
    }
}

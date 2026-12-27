using FileService.Core;
using FileService.Infrastructure.Postgres;
using FileService.Infrastructure.S3;
using Microsoft.AspNetCore.Mvc;

namespace FileService.Web.Configuration;

public static class Inject
{
    public static IServiceCollection ConfigureApp(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddCore(configuration)
            .AddS3(configuration)
            .AddPostgres(configuration)
            .AddSwaggerGen()
            .AddControllers();
        
        // Убрать стандартный возврат ответа ошибок от AspNetCore.
        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.SuppressModelStateInvalidFilter = true;
        });

        var healthCheckTimeout = TimeSpan.FromSeconds(2);
        services.AddHealthChecks()
            .AddCheck<S3HealthCheck>("s3-storage", timeout: healthCheckTimeout)
            .AddCheck<RedisHealthCheck>("redis", timeout: healthCheckTimeout)
            .AddNpgSql(configuration.GetConnectionString(ConnectionStringNames.DATABASE)!,
                healthQuery: "SELECT 1 FROM files.media_assets LIMIT 0",
                name: "postgres",
                timeout: healthCheckTimeout);
        
        return services;
    }
}
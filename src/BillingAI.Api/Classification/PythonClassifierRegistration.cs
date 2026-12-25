using Microsoft.Extensions.Options;

namespace BillingAI.Api.Classification;

public static class PythonClassifierRegistration
{
    public static IServiceCollection AddPythonClassifier(this IServiceCollection services)
    {
        services.AddOptions<PythonClassifierOptions>()
            .BindConfiguration("PythonClassifier")
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Typed client: the factory owns and recycles the underlying handler,
        // so we get connection pooling without holding one handler forever
        services.AddHttpClient<PythonClassifierClient>((sp, http) =>
        {
            var o = sp.GetRequiredService<IOptions<PythonClassifierOptions>>().Value;
            http.BaseAddress = new Uri(o.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(o.HttpClientTimeoutSeconds);
        });

        return services;
    }
}

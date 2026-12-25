using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace BillingAI.Api.Classification;

public enum ClassifierProvider { InProcess, Python }

public sealed class ClassificationOptions
{
    // EnumDataType rejects numbers such as 7 that the binder would otherwise cast silently
    [EnumDataType(typeof(ClassifierProvider))]
    public ClassifierProvider Provider { get; set; } = ClassifierProvider.InProcess;
}

public static class ClassifierRegistration
{
    public static IServiceCollection AddInquiryClassifier(this IServiceCollection services)
    {
        services.AddOptions<ClassificationOptions>()
            .BindConfiguration("Classification")
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Scoped, not singleton: the Python classifier holds a typed HttpClient, and a
        // singleton would keep one handler forever, defeating the factory's recycling
        services.AddScoped<IInquiryClassifier>(sp =>
            sp.GetRequiredService<IOptions<ClassificationOptions>>().Value.Provider switch
            {
                ClassifierProvider.Python =>
                    ActivatorUtilities.CreateInstance<PythonInquiryClassifier>(sp),
                _ => ActivatorUtilities.CreateInstance<InProcessClassifier>(sp)
            });

        return services;
    }
}

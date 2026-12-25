using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public static class TestApp
{
    public static HttpClient ClientWith(this WebApplicationFactory<Program> factory,
        FakeChatClient fake, Dictionary<string, string?>? config = null) =>
        factory.WithWebHostBuilder(b =>
        {
            if (config is not null)
            {
                b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(config));
            }

            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<IChatClient>();
                s.AddSingleton<IChatClient>(fake);
            });
        }).CreateClient();
}

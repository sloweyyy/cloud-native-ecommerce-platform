extern alias Gateway;

using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Authentication.IntegrationTests;

/// <summary>The gateway in front of the services: it forwards the token and caches nothing of one user.</summary>
public class GatewayAccessTests
{
    // The gateway loads the first file. The others are for Kubernetes and Helm.
    public static TheoryData<string> RouteFiles => ["Development.json", "k8s.json", "k8s-base.json", "helm.yaml"];

    [Theory]
    [MemberData(nameof(RouteFiles))]
    public void Routes_to_Basket_and_Ordering_have_no_cache(string file)
    {
        var routes = Routes(file);

        routes.Count.ShouldBeGreaterThanOrEqualTo(9);
        routes.ShouldAllBe(route => route["FileCacheOptions"] == null);
        // The admin app reads the orders of all customers here.
        routes.ShouldContain(route => (string)route["UpstreamPathTemplate"]! == "/Order" &&
                                      route["UpstreamHttpMethod"]!.AsArray().Any(method => (string)method! == "GET"));
    }

    [Theory]
    [MemberData(nameof(RouteFiles))]
    public void No_route_leads_to_Discount(string file)
    {
        File.ReadAllText($"routes/{file}").ShouldNotContain("discount", Case.Insensitive);
        // GET is public in Catalog. The other methods have their own routes.
        Routes(file, "/Catalog/Get").ShouldAllBe(route => route["UpstreamHttpMethod"]!.AsArray().Count == 1 &&
                                                          (string)route["UpstreamHttpMethod"]![0]! == "GET");
    }

    [Theory]
    [MemberData(nameof(RouteFiles))]
    public void No_route_has_a_limit_of_the_gateway(string file)
    {
        // It knows a client only by a header, so any client can choose its own count.
        Routes(file, "/").ShouldAllBe(route => route["RateLimitOptions"] == null);
        File.ReadAllText($"routes/{file}").ShouldNotContain("RateLimit");
    }

    [Fact]
    public async Task Token_reaches_the_service_and_each_user_gets_their_own_answer()
    {
        // The service answers with the header that it got.
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var service = builder.Build();
        service.MapFallback((HttpRequest request) => $"{request.Method} {request.Headers.Authorization}");
        await service.StartAsync();
        var address = new Uri(service.Urls.Single());

        await using var gateway = new WebApplicationFactory<Gateway::Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureAppConfiguration((context, configuration) =>
            {
                var changes = new Dictionary<string, string?>();
                foreach (var route in context.Configuration.GetSection("Routes").GetChildren())
                {
                    changes[$"{route.Path}:DownstreamHostAndPorts:0:Host"] = address.Host;
                    changes[$"{route.Path}:DownstreamHostAndPorts:0:Port"] = $"{address.Port}";
                }

                configuration.AddInMemoryCollection(changes);
            });
        });
        using var client = gateway.CreateClient();

        var calls = Routes("Development.json", "/").SelectMany(route => route["UpstreamHttpMethod"]!.AsArray()
            .Select(method => (Method: (string)method!, Path: ((string)route["UpstreamPathTemplate"]!)
                .Replace("{userName}", "alice").Replace("{id}", "1").Replace("{brand}", "b").Replace("{productName}", "p")))).ToList();
        calls.ShouldContain(("GET", "/Activity"));
        calls.ShouldContain(("GET", "/Basket/GetBasket/alice"));
        calls.ShouldContain(("POST", "/Catalog/CreateProduct"));
        foreach (var (method, path) in calls)
            foreach (var user in new[] { "first", "second", null })
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (user is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user);
                using var response = await client.SendAsync(request);
                (await response.Content.ReadAsStringAsync()).ShouldBe($"{method} {(user is null ? "" : $"Bearer {user}")}", path);
            }
    }

    private static List<JsonNode> Routes(string file, params string[] prefixes)
    {
        if (prefixes.Length == 0) prefixes = ["/Basket", "/Order", "/Activity"];
        var text = File.ReadAllText($"routes/{file}");
        if (file.EndsWith(".yaml")) text = text[text.IndexOf('{', text.IndexOf("ocelot.k8s.json: |", StringComparison.Ordinal))..];
        return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!
            ["Routes"]!.AsArray()
            .Where(route => prefixes
                .Any(name => ((string)route!["UpstreamPathTemplate"]!).StartsWith(name, StringComparison.OrdinalIgnoreCase)))
            .Select(route => route!).ToList();
    }
}

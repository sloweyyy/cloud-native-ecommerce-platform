extern alias Gateway;

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Authentication.IntegrationTests;

/// <summary>The real gateway with its route file.</summary>
public class GatewayCorsTests
{
    [Theory]
    [InlineData("GET", "/Basket/GetBasket/alice")]
    [InlineData("POST", "/Basket/Checkout")]
    [InlineData("PUT", "/Order")]
    [InlineData("DELETE", "/Catalog/1")]
    public async Task Preflight_lets_the_web_app_send_the_token(string method, string path)
    {
        await using var gateway = new WebApplicationFactory<Gateway::Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", "http://localhost:4200");
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");

        using var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Header(response, "Access-Control-Allow-Origin").ShouldBeOneOf("*", "http://localhost:4200");
        // A "*" in this header does not include Authorization, so the name must be there.
        Header(response, "Access-Control-Allow-Headers").Split(',').ShouldContain("authorization");
        Header(response, "Access-Control-Allow-Methods").Split(',').ShouldContain(method);
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(',', values) : "";
}

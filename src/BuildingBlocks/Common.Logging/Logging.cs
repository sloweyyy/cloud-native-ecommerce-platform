using Elastic.Ingest.Elasticsearch;
using Elastic.Ingest.Elasticsearch.DataStreams;
using Elastic.Serilog.Sinks;
using Elastic.Transport;
using Elastic.Transport.Products.Elasticsearch;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using Serilog.Exceptions;
using Serilog.Exceptions.Core;
using Serilog.Exceptions.Filters;

namespace Common.Logging;

public static class Logging
{
    public static Action<HostBuilderContext, LoggerConfiguration> ConfigureLogger =>
        (context, loggerConfiguration) =>
        {
            var env = context.HostingEnvironment;
            loggerConfiguration.MinimumLevel.Information()
                .Enrich.FromLogContext()
                .Enrich.WithProperty("ApplicationName", env.ApplicationName)
                .Enrich.WithProperty("EnvironmentName", env.EnvironmentName)
                // An EF Core DbUpdateException holds the entities that it could not save, with
                // all their values. They can contain personal data, so they are not logged.
                .Enrich.WithExceptionDetails(new DestructuringOptionsBuilder()
                    .WithDefaultDestructurers()
                    .WithFilter(new IgnorePropertyByNameExceptionFilter("Entries")))
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Warning)
                .WriteTo.Console();

            if (context.HostingEnvironment.IsDevelopment())
            {
                loggerConfiguration.MinimumLevel.Override("Catalog", LogEventLevel.Debug);
                loggerConfiguration.MinimumLevel.Override("Basket", LogEventLevel.Debug);
                loggerConfiguration.MinimumLevel.Override("Discount", LogEventLevel.Debug);
                loggerConfiguration.MinimumLevel.Override("Ordering", LogEventLevel.Debug);
            }
            //Elastic Search

            var elasticUrl = context.Configuration.GetValue<string>("ElasticConfiguration:Uri");
            if (!string.IsNullOrEmpty(elasticUrl))
                loggerConfiguration.WriteTo.Elasticsearch(ElasticsearchOptions(new Uri(elasticUrl)));
        };

    private static ElasticsearchSinkOptions<LogDocument> ElasticsearchOptions(Uri address)
    {
        var transport = new TransportConfigurationDescriptor(
                new SingleNodePool(address),
                new HttpRequestInvoker((handler, _) => new WaitForElasticsearchHandler(handler)),
                productRegistration: ElasticsearchProductRegistration.Default)
            // Elasticsearch can start later than the services. After this time the lines are dropped.
            .RequestTimeout(TimeSpan.FromMinutes(10));

        var options = new ElasticsearchSinkOptions<LogDocument>(new DistributedTransport(transport))
        {
            // Elasticsearch has a template for the names logs-*-*. So the sink creates nothing at
            // startup, and a service starts without Elasticsearch.
            DataStream = new DataStreamName("logs", "ecommerce"),
            BootstrapMethod = BootstrapMethod.None,
            // While Elasticsearch is away, lines wait in memory. These two values limit them to
            // about 15,000. A service drops later lines and does not wait.
            ConfigureChannel = channel =>
            {
                channel.BufferOptions.InboundBufferMaxSize = 10_000;
                channel.BufferOptions.ExportMaxConcurrency = 1;
            }
        };
        // The user of the process. It is easy to take it for a customer.
        options.TextFormatting.IncludeUser = false;
        options.TextFormatting.MapCustom = LogDocument.AddService;
        return options;
    }
}
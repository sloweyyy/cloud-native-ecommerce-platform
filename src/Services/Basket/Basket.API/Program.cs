using Common.Mediator;
using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using Basket.API.Extensions;
using Basket.Application.GrpcService;
using Basket.Application.Handlers;
using Basket.Core.Repositories;
using Basket.Infrastructure.Repositories;
using Common.Api;
using Common.Logging;
using Discount.Grpc.Protos;
using FluentValidation;
using MassTransit;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
//Add Cors
builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsPolicy", policy => { policy.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin(); });
});

// Serilog configuration
builder.Host.UseSerilog(Logging.ConfigureLogger);

// OpenTelemetry Configuration
builder.Services.AddOpenTelemetry()
    .WithTracing(tracerProviderBuilder =>
    {
        tracerProviderBuilder
            .AddSource("Basket.API")
            .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("Basket.API"))
            .AddAspNetCoreInstrumentation(options => options.Filter = HealthEndpoints.ShouldTrace)
            .AddGrpcClientInstrumentation()
            // The calls to Catalog. .NET writes these spans itself.
            .AddSource("System.Net.Http")
            .AddOtlpExporter(opts =>
            {
                opts.Endpoint = new Uri(builder.Configuration["Otlp:Endpoint"] ?? "http://jaeger-collector.istio-system:4317");
            });
    });

builder.Services.AddControllers();

// RFC 7807 problem details + shared exception -> status code mapping
builder.Services.AddApiProblemDetails();

// Every endpoint requires sign-in, except the health endpoints.
builder.Services.AddApiAuthentication();
builder.Services.RequireSignInByDefault();

// Add API Versioning and API Explorer for Swagger
builder.Services.AddApiVersioning(options =>
    {
        options.ReportApiVersions = true;
        options.AssumeDefaultVersionWhenUnspecified = true;
        options.DefaultApiVersion = new ApiVersion(1, 0);
    })
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    });

// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo { Title = "Basket.API", Version = "v1" });
    c.SwaggerDoc("v2", new Microsoft.OpenApi.OpenApiInfo { Title = "Basket.API", Version = "v2" });

    // A field for the access token. Swagger itself runs only in Development.
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
    });
    c.AddSecurityRequirement(document => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer", document)] = []
    });

    // Include XML comments if you have them
    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath)) c.IncludeXmlComments(xmlPath);

    // Configure Swagger to use the versioning
    c.DocInclusionPredicate((version, apiDescription) =>
    {
        if (!apiDescription.TryGetMethodInfo(out var methodInfo)) return false;

        var versions = methodInfo.DeclaringType?
            .GetCustomAttributes(true)
            .OfType<ApiVersionAttribute>()
            .SelectMany(attr => attr.Versions);

        return versions?.Any(v => $"v{v.ToString()}" == version) ?? false;
    });
});

// Mapperly mappers are accessed via static BasketMapper.Instance — no DI registration needed.

// Register Mediatr
var assemblies = new Assembly[]
{
    Assembly.GetExecutingAssembly(),
    typeof(CreateShoppingCartCommandHandler).Assembly
};
builder.Services.AddMediator(assemblies);

// FluentValidation validators (checkout requests)
builder.Services.AddValidatorsFromAssembly(typeof(CreateShoppingCartCommandHandler).Assembly);

// Redis
builder.Services.AddBasketStorage(builder.Configuration.GetValue<string>("CacheSettings:ConnectionString"));

// Application Services
builder.Services.AddBasketPricing(builder.Configuration);
builder.Services.AddCheckoutLimit(builder.Configuration);
builder.Services.AddGrpcClient<DiscountProtoService.DiscountProtoServiceClient>
    (cfg =>
    {
        cfg.Address = new Uri(builder.Configuration["GrpcSettings:DiscountUrl"]);
        // Configure gRPC client for HTTP/2 over plain HTTP
        cfg.ChannelOptionsActions.Add(options =>
        {
            options.HttpHandler = new HttpClientHandler();
        });
    });

// MassTransit-RabbitMQ Configuration
builder.Services.AddMassTransit(config =>
{
    config.UsingRabbitMq((ct, cfg) =>
    {
        // Pass the full URI (as Catalog/Ordering do) so MassTransit keeps the port and
        // virtual host and URL-decodes the credentials.
        cfg.Host(new Uri(builder.Configuration["EventBusSettings:HostAddress"] ?? "amqp://guest:guest@localhost:5672"));
    });
});

// Liveness and readiness
builder.Services.AddBasketHealthChecks();

var app = builder.Build();
app.CheckApiAuthentication();

// Must be first so it wraps every other middleware (replaces UseDeveloperExceptionPage).
app.UseApiExceptionHandler();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Basket.API v1");
        c.SwaggerEndpoint("/swagger/v2/swagger.json", "Basket.API v2");
    });
}

app.UseCors("CorsPolicy");
app.UseAuthentication();
app.UseAuthorization();
// After the sign-in check: a request without a valid token never uses the count of a customer.
app.UseRateLimiter();

app.MapControllers();
app.MapHealthEndpoints();

app.Run();
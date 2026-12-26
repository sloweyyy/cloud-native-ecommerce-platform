using Common.Mediator;
using Asp.Versioning;
using Catalog.API.Extensions;
using Catalog.Application.Handlers;
using Catalog.Core.Repositories;
using Catalog.Infrastructure.Data;
using Catalog.Infrastructure.Repositories;
using Common.Api;
using Common.Logging;
using EventBus.Messages.Common;
using MassTransit;
using MongoDB.Driver;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
//Add Cors
builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsPolicy", policy => { policy.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin(); });
});

//Serilog configuration
builder.Host.UseSerilog(Logging.ConfigureLogger);

// OpenTelemetry Configuration
builder.Services.AddOpenTelemetry()
    .WithTracing(tracerProviderBuilder =>
    {
        tracerProviderBuilder
            .AddSource("Catalog.API")
            .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("Catalog.API"))
            .AddAspNetCoreInstrumentation(options => options.Filter = HealthEndpoints.ShouldTrace)
            .AddOtlpExporter(opts =>
            {
                opts.Endpoint = new Uri(builder.Configuration["Otlp:Endpoint"] ?? "http://jaeger-collector.istio-system:4317");
            });
    });

// Without this option, an upload that is not a form returns 415 instead of 400.
builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options => options.SuppressConsumesConstraintForFormFileParameters = true);

// RFC 7807 problem details + shared exception -> status code mapping
builder.Services.AddApiProblemDetails();

// Every endpoint requires sign-in, except the health endpoints and actions with [AllowAnonymous].
builder.Services.AddApiAuthentication();
builder.Services.RequireSignInByDefault();

// Add API Versioning
builder.Services.AddApiVersioning(options =>
{
    options.ReportApiVersions = true;
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.DefaultApiVersion = new ApiVersion(1, 0);
});


// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo { Title = "Catalog.API", Version = "v1" });

    // A field for the access token. Swagger itself runs only in Development.
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
    });
    c.AddSecurityRequirement(document => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

// Mapperly mappers are accessed via static ProductMapper.Instance — no DI registration needed.

//Register Mediatr
var assemblies = new Assembly[]
{
    Assembly.GetExecutingAssembly(),
    typeof(GetAllBrandsHandler).Assembly
};
builder.Services.AddMediator(assemblies);

//Register Application Services
// MongoClient is thread-safe and pools connections: one per process.
builder.Services.AddSingleton<IMongoClient>(_ =>
    new MongoClient(builder.Configuration.GetValue<string>("DatabaseSettings:ConnectionString")));
builder.Services.AddSingleton<ICatalogContext, CatalogContext>();
builder.Services.AddSingleton<CatalogSeeder>();
builder.Services.AddScoped<IProductRepository, ProductRepository>();
builder.Services.AddScoped<IBrandRepository, ProductRepository>();
builder.Services.AddScoped<ITypesRepository, ProductRepository>();

//Register AWS S3 Configuration
builder.Services.Configure<Catalog.Infrastructure.Services.ImageSettings>(
    builder.Configuration.GetSection("ImageSettings"));

//Register AWS S3 Client with LocalStack support
var useLocalStackStr = builder.Configuration["USE_LOCALSTACK"];
// The address that this service uses. The browser gets AWS:S3:PublicBaseUrl.
var awsEndpointUrl = builder.Configuration["AWS_ENDPOINT_URL"];
if (string.IsNullOrEmpty(awsEndpointUrl))
    awsEndpointUrl = builder.Configuration["AWS:S3:ServiceUrl"];
var useLocalStack = !string.IsNullOrEmpty(useLocalStackStr) &&
                    (useLocalStackStr.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                     useLocalStackStr == "1");

builder.Services.AddOptions<Catalog.Infrastructure.Services.AwsS3Settings>()
    .Bind(builder.Configuration.GetSection("AWS:S3"))
    .Validate(s3 => string.IsNullOrEmpty(s3.PublicBaseUrl)
            ? !useLocalStack
            : Uri.TryCreate(s3.PublicBaseUrl, UriKind.Absolute, out var url) &&
              url.Scheme is "http" or "https" && url.Query == "" && url.Fragment == "" && url.UserInfo == "",
        "AWS:S3:PublicBaseUrl must be the http or https address of the bucket for the browser. LocalStack needs it.")
    .ValidateOnStart();
builder.Services.AddSingleton<Catalog.Core.Services.IImageAddresses,
    Catalog.Infrastructure.Services.ImageAddresses>();

if (useLocalStack && !string.IsNullOrEmpty(awsEndpointUrl))
{
    // Configure for LocalStack
    Console.WriteLine($"[S3 Config] Using LocalStack S3 at {awsEndpointUrl} with ForcePathStyle=true");
    var s3Config = new Amazon.S3.AmazonS3Config
    {
        ServiceURL = awsEndpointUrl,
        ForcePathStyle = true,
        AuthenticationRegion = "us-east-1",
        UseHttp = true,
        // SDK v4 lowered the default from 4 retries to 2. Keep 4.
        MaxErrorRetry = 4
    };
    builder.Services.AddSingleton<Amazon.S3.IAmazonS3>(sp =>
        new Amazon.S3.AmazonS3Client(s3Config));
}
else
{
    // Configure for real AWS
    Console.WriteLine("[S3 Config] Using AWS S3");
    var region = builder.Configuration["AWS:S3:Region"] ?? "us-east-1";
    Console.WriteLine($"[S3 Config] AWS Region: {region}");

    var regionEndpoint = Amazon.RegionEndpoint.GetBySystemName(region);
    Console.WriteLine($"[S3 Config] Region Endpoint: {regionEndpoint?.SystemName ?? "null"}");

    // Set AWS_REGION environment variable for SDK - this is critical for endpoint resolution
    Environment.SetEnvironmentVariable("AWS_REGION", region);
    Environment.SetEnvironmentVariable("AWS_DEFAULT_REGION", region);

    var s3Config = new Amazon.S3.AmazonS3Config
    {
        ServiceURL = $"https://s3.{region}.amazonaws.com",
        AuthenticationRegion = region,
        UseHttp = false,
        MaxErrorRetry = 3
    };

    builder.Services.AddSingleton<Amazon.S3.IAmazonS3>(sp =>
    {
        Console.WriteLine($"[S3 Config] Creating S3 client with ServiceURL: {s3Config.ServiceURL}");

        // Use the default credential chain (environment, IRSA, profile, instance role)
        var credentials = Amazon.Runtime.Credentials.DefaultAWSCredentialsIdentityResolver.GetCredentials();
        Console.WriteLine($"[S3 Config] Credentials type: {credentials?.GetType().Name ?? "null"}");

        var client = new Amazon.S3.AmazonS3Client(credentials, s3Config);
        Console.WriteLine($"[S3 Config] S3 client created successfully with explicit credentials");
        return client;
    });
}

//Register Image Storage Service
builder.Services.AddScoped<Catalog.Core.Services.IImageStorageService,
    Catalog.Infrastructure.Services.S3ImageStorageService>();

// Mass Transit Configuration
builder.Services.AddMassTransit(config =>
{
    config.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.Host(builder.Configuration["EventBusSettings:HostAddress"]);
    });
});

// Liveness and readiness
builder.Services.AddCatalogHealthChecks(builder.Configuration);

var app = builder.Build();
app.CheckApiAuthentication();

// Must be first so it wraps every other middleware (replaces UseDeveloperExceptionPage).
app.UseApiExceptionHandler();

// Create indexes and seed reference data once; throws (and stops the process) on failure
await app.Services.GetRequiredService<CatalogSeeder>().SeedAsync();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("CorsPolicy");
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthEndpoints();

app.Run();
// Starts the infrastructure the sample uses and the API itself, then opens the Aspire dashboard.
// Resource names follow FunctionalKit's connection string conventions, so the API needs no configuration:
// WithReference(redis) sets ConnectionStrings__redis and FunctionalKit picks Redis as the shared cache,
// WithReference(rabbitmq) sets ConnectionStrings__rabbitmq and FunctionalKit uses RabbitMQ for IMessageBus.
// The dashboard's OTLP endpoint is passed in OTEL_EXPORTER_OTLP_ENDPOINT, so traces, metrics and logs show up there.
var builder = DistributedApplication.CreateBuilder(args);

var redis = builder.AddRedis("redis");

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithManagementPlugin(); // RabbitMQ UI, linked from the dashboard

builder.AddDotnetProject("api", "../FunctionalKit.Sample.Api/FunctionalKit.Sample.Api.csproj")
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithHttpHealthCheck("/health/ready");

builder.Build().Run();

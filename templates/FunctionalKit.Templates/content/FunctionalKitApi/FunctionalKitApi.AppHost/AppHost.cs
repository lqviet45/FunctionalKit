// Local development without docker-compose: press F5 on this project and Aspire starts Postgres, Redis and
// RabbitMQ in containers, then the API, then opens the dashboard (resources, logs, traces, metrics).
//
// The API needs no connection strings of its own. Each WithReference below sets an environment variable whose
// name matches a FunctionalKit convention, and AddFunctionalKit() picks it up:
//   ConnectionStrings__Default  -> AppDbContext (Postgres)
//   ConnectionStrings__redis    -> Redis as the shared second-level cache
//   ConnectionStrings__rabbitmq -> RabbitMQ for IMessageBus
//   OTEL_EXPORTER_OTLP_*        -> traces, metrics and logs go to the dashboard
var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres")
    .WithDataVolume(); // keeps the data between runs
var database = postgres.AddDatabase("database", databaseName: "appdb");

var redis = builder.AddRedis("redis");

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithManagementPlugin(); // RabbitMQ UI, linked from the dashboard

builder.AddDotnetProject("api", "../FunctionalKitApi/FunctionalKitApi.csproj")
    .WithReference(database, connectionName: "Default").WaitFor(database)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbitmq).WaitFor(rabbitmq)
    .WithHttpHealthCheck("/health/ready");

builder.Build().Run();

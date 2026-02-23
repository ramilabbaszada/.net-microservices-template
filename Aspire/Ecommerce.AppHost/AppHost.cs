var builder = DistributedApplication.CreateBuilder(args);

// MongoDB ? Catalog
var mongo = builder.AddMongoDB("catalogdb")
                   .WithDataVolume();

// Redis ? Basket
var redis = builder.AddRedis("basketdb");

// PostgreSQL ? Discount
var postgres = builder.AddPostgres("discount-postgres")
                      .WithDataVolume();
var discountDb = postgres.AddDatabase("discountdb");

// SQL Server ? Ordering + Identity
var sqlServer = builder.AddSqlServer("sqlserver")
                       .WithDataVolume();
var orderDb = sqlServer.AddDatabase("orderdb");
var identityDb = sqlServer.AddDatabase("identitydb");

// RabbitMQ
var rabbitMq = builder.AddRabbitMQ("rabbitmq");

// Catalog
var catalog = builder.AddProject<Projects.Catalog_API>("catalog")
    .WithReference(mongo)
    .WithEnvironment("DatabaseSettings__ConnectionString", "mongodb://catalogdb:27017")
    .WithEnvironment("DatabaseSettings__DatabaseName", "CatalogDb")
    .WithEnvironment("ElasticConfiguration__Uri", "http://elasticsearch:9200")
    .WithEnvironment("Jwt__Key", "super_secure_secret_key_1234567890!@#")
    .WithEnvironment("Jwt__Issuer", "ecommerce.identity")
    .WithEnvironment("Jwt__Audience", "ecommerce.clients")
    .WithEnvironment("Jwt__DurationInMinutes", "60")
    .WithEnvironment("OTEL_SAMPLING_RATIO", "0.1");

// Discount
var discount = builder.AddProject<Projects.Discount_API>("discount")
    .WithReference(discountDb)
    .WithEnvironment("DatabaseSettings__ConnectionString", "Server=discount-postgres;Port=5432;Database=DiscountDb;User Id=admin;Password=Password@1;")
    .WithEnvironment("Kestrel__EndpointDefaults__Protocols", "Http2")
    .WithEnvironment("ElasticConfiguration__Uri", "http://elasticsearch:9200")
    .WithEnvironment("Jwt__Key", "super_secure_secret_key_1234567890!@#")
    .WithEnvironment("Jwt__Issuer", "ecommerce.identity")
    .WithEnvironment("Jwt__Audience", "ecommerce.clients")
    .WithEnvironment("Jwt__DurationInMinutes", "60")
    .WithEnvironment("OTEL_SAMPLING_RATIO", "0.1");

// Basket
var basket = builder.AddProject<Projects.Basket_API>("basket")
    .WithReference(redis)
    .WithReference(rabbitMq)
    .WithReference(discount)
    .WithEnvironment("CacheSettings__ConnectionString", "basketdb:6379")
    .WithEnvironment("GrpcSettings__DiscountUrl", "http://discount:8080")
    .WithEnvironment("EventBusSettings__HostAddress", "amqp://guest:guest@rabbitmq:5672/")
    .WithEnvironment("ElasticConfiguration__Uri", "http://elasticsearch:9200")
    .WithEnvironment("Jwt__Key", "super_secure_secret_key_1234567890!@#")
    .WithEnvironment("Jwt__Issuer", "ecommerce.identity")
    .WithEnvironment("Jwt__Audience", "ecommerce.clients")
    .WithEnvironment("Jwt__DurationInMinutes", "60")
    .WithEnvironment("OTEL_SAMPLING_RATIO", "0.1");

// Ordering
var ordering = builder.AddProject<Projects.Ordering_API>("ordering")
    .WithReference(orderDb)
    .WithReference(rabbitMq)
    .WithEnvironment("ConnectionStrings__OrderingConnectionString", "Server=orderdb;Database=OrderDb;User Id=sa;Password=StrongPassword123!;TrustServerCertificate=True;Encrypt=True;")
    .WithEnvironment("EventBusSettings__HostAddress", "amqp://guest:guest@rabbitmq:5672/")
    .WithEnvironment("ElasticConfiguration__Uri", "http://elasticsearch:9200")
    .WithEnvironment("Jwt__Key", "super_secure_secret_key_1234567890!@#")
    .WithEnvironment("Jwt__Issuer", "ecommerce.identity")
    .WithEnvironment("Jwt__Audience", "ecommerce.clients")
    .WithEnvironment("Jwt__DurationInMinutes", "60")
    .WithEnvironment("OTEL_SAMPLING_RATIO", "0.1");

// Payment
var payment = builder.AddProject<Projects.Payment>("payment")
    .WithReference(rabbitMq)
    .WithEnvironment("EventBusSettings__HostAddress", "amqp://guest:guest@rabbitmq:5672/")
    .WithEnvironment("ElasticConfiguration__Uri", "http://elasticsearch:9200")
    .WithEnvironment("Jwt__Key", "super_secure_secret_key_1234567890!@#")
    .WithEnvironment("Jwt__Issuer", "ecommerce.identity")
    .WithEnvironment("Jwt__Audience", "ecommerce.clients")
    .WithEnvironment("Jwt__DurationInMinutes", "60")
    .WithEnvironment("OTEL_SAMPLING_RATIO", "0.1");

// Identity
var identity = builder.AddProject<Projects.Identity>("identity")
    .WithReference(identityDb)
    .WithEnvironment("Jwt__Key", "super_secure_secret_key_1234567890!@#")
    .WithEnvironment("Jwt__Issuer", "ecommerce.identity")
    .WithEnvironment("Jwt__Audience", "ecommerce.clients")
    .WithEnvironment("Jwt__DurationInMinutes", "60")
    .WithEnvironment("ElasticConfiguration__Uri", "http://elasticsearch:9200")
    .WithEnvironment("OTEL_SAMPLING_RATIO", "0.1");

builder.AddProject<Projects.ApiGateway>("apigateway")
    .WithReference(identity)
    .WithReference(catalog)
    .WithReference(basket)
    .WithReference(ordering)
    .WithReference(payment)
    .WithReference(discount)
    .WithEnvironment("Jwt__Key", "super_secure_secret_key_1234567890!@#")
    .WithEnvironment("Jwt__Issuer", "ecommerce.identity")
    .WithEnvironment("Jwt__Audience", "ecommerce.clients")
    .WithEnvironment("Cors__AllowedOrigins__0", "http://localhost:4200")
    .WithEnvironment("Cors__AllowedOrigins__1", "https://myfrontend.dev")
    .WithEnvironment("Cors__AllowedOrigins__2", "https://myfrontend.com")
    .WithEnvironment("OTEL_SAMPLING_RATIO", "0.1");

builder.Build().Run();


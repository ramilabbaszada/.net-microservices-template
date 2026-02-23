using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Diagnostics.Metrics;
using Microsoft.Data.SqlClient;
using Npgsql;
using MongoDB.Driver;
using MongoDB.Bson;
using StackExchange.Redis;
using System.Net;

namespace Microsoft.Extensions.Hosting
{
    public static class DbMetricsExtensions
    {
        public static IServiceCollection AddSqlServerDbMetrics(this IServiceCollection services, string connectionString, TimeSpan? pollInterval = null)
        {
            services.AddSingleton<IDbMetricsProbe>(sp => new SqlServerDbMetricsProbe(connectionString));
            services.AddHostedService(sp => new DbMetricsBackgroundService(sp.GetServices<IDbMetricsProbe>(), pollInterval ?? TimeSpan.FromSeconds(15)));
            return services;
        }

        public static IServiceCollection AddPostgresDbMetrics(this IServiceCollection services, string connectionString, TimeSpan? pollInterval = null)
        {
            services.AddSingleton<IDbMetricsProbe>(sp => new PostgresDbMetricsProbe(connectionString));
            services.AddHostedService(sp => new DbMetricsBackgroundService(sp.GetServices<IDbMetricsProbe>(), pollInterval ?? TimeSpan.FromSeconds(15)));
            return services;
        }

        public static IServiceCollection AddMongoDbMetrics(this IServiceCollection services, string connectionString, string databaseName, TimeSpan? pollInterval = null)
        {
            services.AddSingleton<IDbMetricsProbe>(sp => new MongoDbMetricsProbe(connectionString, databaseName));
            services.AddHostedService(sp => new DbMetricsBackgroundService(sp.GetServices<IDbMetricsProbe>(), pollInterval ?? TimeSpan.FromSeconds(15)));
            return services;
        }

        public static IServiceCollection AddRedisDbMetrics(this IServiceCollection services, string connectionString, TimeSpan? pollInterval = null)
        {
            services.AddSingleton<IDbMetricsProbe>(sp => new RedisDbMetricsProbe(connectionString));
            services.AddHostedService(sp => new DbMetricsBackgroundService(sp.GetServices<IDbMetricsProbe>(), pollInterval ?? TimeSpan.FromSeconds(15)));
            return services;
        }
    }

    public interface IDbMetricsProbe
    {
        string System { get; }
        string Database { get; }
        Task<DbMetricResult> PollAsync(CancellationToken ct);
    }

    public record DbMetricResult(bool Connected, int Sessions);

    internal sealed class DbMetricsBackgroundService : BackgroundService
    {
        private readonly IReadOnlyCollection<IDbMetricsProbe> _probes;
        private readonly TimeSpan _interval;
        private readonly Meter _meter = new("ecommerce.dbmetrics");
        private readonly List<Measurement<int>> _sessionMeasurements = new();
        private readonly List<Measurement<double>> _connectivityMeasurements = new();
        private readonly object _lock = new();

        public DbMetricsBackgroundService(IEnumerable<IDbMetricsProbe> probes, TimeSpan interval)
        {
            _probes = probes.ToList();
            _interval = interval;

            _meter.CreateObservableGauge<int>("db.sessions", ObserveSessions, description: "Active DB sessions");
            _meter.CreateObservableGauge<double>("db.connectivity", ObserveConnectivity, description: "DB connectivity status (1=up,0=down)");
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var sessionBuffer = new List<Measurement<int>>();
                var connectivityBuffer = new List<Measurement<double>>();

                foreach (var probe in _probes)
                {
                    try
                    {
                        var result = await probe.PollAsync(stoppingToken);
                        var tags = new KeyValuePair<string, object?>[]
                        {
                            new("db.system", probe.System),
                            new("db.name", probe.Database)
                        };
                        sessionBuffer.Add(new Measurement<int>(result.Sessions, tags));
                        connectivityBuffer.Add(new Measurement<double>(result.Connected ? 1 : 0, tags));
                    }
                    catch
                    {
                        var tags = new KeyValuePair<string, object?>[]
                        {
                            new("db.system", probe.System),
                            new("db.name", probe.Database)
                        };
                        sessionBuffer.Add(new Measurement<int>(0, tags));
                        connectivityBuffer.Add(new Measurement<double>(0, tags));
                    }
                }

                lock (_lock)
                {
                    _sessionMeasurements.Clear();
                    _sessionMeasurements.AddRange(sessionBuffer);
                    _connectivityMeasurements.Clear();
                    _connectivityMeasurements.AddRange(connectivityBuffer);
                }

                await Task.Delay(_interval, stoppingToken);
            }
        }

        private IEnumerable<Measurement<int>> ObserveSessions()
        {
            lock (_lock)
            {
                return _sessionMeasurements.ToArray();
            }
        }

        private IEnumerable<Measurement<double>> ObserveConnectivity()
        {
            lock (_lock)
            {
                return _connectivityMeasurements.ToArray();
            }
        }
    }

    internal sealed class SqlServerDbMetricsProbe : IDbMetricsProbe
    {
        private readonly string _connectionString;
        private readonly string _dbName;
        public SqlServerDbMetricsProbe(string connectionString)
        {
            _connectionString = connectionString;
            var builder = new SqlConnectionStringBuilder(connectionString);
            _dbName = builder.InitialCatalog ?? string.Empty;
        }
        public string System => "mssql";
        public string Database => _dbName;

        public async Task<DbMetricResult> PollAsync(CancellationToken ct)
        {
            await using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            const string sql = "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE is_user_process = 1";
            await using var cmd = new SqlCommand(sql, conn);
            var countObj = await cmd.ExecuteScalarAsync(ct);
            var count = Convert.ToInt32(countObj);
            return new DbMetricResult(true, count);
        }
    }

    internal sealed class PostgresDbMetricsProbe : IDbMetricsProbe
    {
        private readonly string _connectionString;
        private readonly string _dbName;
        public PostgresDbMetricsProbe(string connectionString)
        {
            _connectionString = connectionString;
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            _dbName = builder.Database ?? string.Empty;
        }
        public string System => "postgresql";
        public string Database => _dbName;

        public async Task<DbMetricResult> PollAsync(CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            const string sql = "SELECT COUNT(*) FROM pg_stat_activity WHERE datname = current_database()";
            await using var cmd = new NpgsqlCommand(sql, conn);
            var countObj = await cmd.ExecuteScalarAsync(ct);
            var count = Convert.ToInt32(countObj);
            return new DbMetricResult(true, count);
        }
    }

    internal sealed class MongoDbMetricsProbe : IDbMetricsProbe
    {
        private readonly MongoClient _client;
        private readonly string _dbName;
        public MongoDbMetricsProbe(string connectionString, string databaseName)
        {
            _client = new MongoClient(connectionString);
            _dbName = databaseName ?? string.Empty;
        }
        public string System => "mongodb";
        public string Database => _dbName;

        public async Task<DbMetricResult> PollAsync(CancellationToken ct)
        {
            var db = _client.GetDatabase(_dbName);
            var cmd = new BsonDocument("serverStatus", 1);
            var result = await db.RunCommandAsync<BsonDocument>(cmd, cancellationToken: ct);
            var connections = result.GetValue("connections").AsBsonDocument;
            var current = connections.GetValue("current").ToInt32();
            return new DbMetricResult(true, current);
        }
    }

    internal sealed class RedisDbMetricsProbe : IDbMetricsProbe
    {
        private readonly ConnectionMultiplexer _mux;
        private readonly EndPoint _endpoint;
        public RedisDbMetricsProbe(string connectionString)
        {
            _mux = ConnectionMultiplexer.Connect(connectionString);
            _endpoint = _mux.GetEndPoints().First();
        }
        public string System => "redis";
        public string Database => "default";

        public Task<DbMetricResult> PollAsync(CancellationToken ct)
        {
            var server = _mux.GetServer(_endpoint);
            var raw = server.InfoRaw("clients") ?? string.Empty;
            var line = raw.Split('\n').FirstOrDefault(l => l.StartsWith("connected_clients:"));
            var value = line?.Split(':').ElementAtOrDefault(1)?.Trim();
            var count = int.TryParse(value, out var v) ? v : 0;
            return Task.FromResult(new DbMetricResult(true, count));
        }
    }
}

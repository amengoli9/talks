using BabyLogLite.Core;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BabyLogLite.Sqlite;

public sealed class SqliteFeedingStore : IFeedingStore
{
    private readonly string connectionString;
    private readonly DbContextOptions<FeedingDbContext> options;

    public SqliteFeedingStore(string databasePath)
    {
        connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        options = new DbContextOptionsBuilder<FeedingDbContext>().UseSqlite(connectionString).Options;

        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS feedings (
                id TEXT PRIMARY KEY NOT NULL,
                milliliters INTEGER NOT NULL CHECK (milliliters > 0),
                recorded_at INTEGER NOT NULL
            )
            """;
        command.ExecuteNonQuery();
    }

    public void Add(Feeding feeding)
    {
        using var db = new FeedingDbContext(options);
        db.Feedings.Add(feeding);
        db.SaveChanges();
    }

    public IReadOnlyList<Feeding> List()
    {
        using var db = new FeedingDbContext(options);
        return db.Feedings.AsNoTracking()
            .OrderByDescending(feeding => feeding.RecordedAt)
            .ThenBy(feeding => feeding.Id)
            .ToList();
    }

    private sealed class FeedingDbContext(DbContextOptions<FeedingDbContext> options) : DbContext(options)
    {
        public DbSet<Feeding> Feedings => Set<Feeding>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var feeding = modelBuilder.Entity<Feeding>();
            feeding.ToTable("feedings");
            feeding.Property(item => item.Id).HasColumnName("id")
                .HasConversion(id => id.ToString(), value => Guid.Parse(value));
            feeding.Property(item => item.Milliliters).HasColumnName("milliliters");
            feeding.Property(item => item.RecordedAt).HasColumnName("recorded_at")
                .HasConversion(value => value.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
        }
    }
    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}

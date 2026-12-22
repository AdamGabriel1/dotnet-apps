using Microsoft.Data.Sqlite;
using System.Data;

namespace DocIndexPipeline.Infrastructure.Database;

public interface ISqliteConnectionFactory
{
    IDbConnection Create();
}

public sealed class SqliteConnectionFactory(string connectionString) : ISqliteConnectionFactory
{
    public IDbConnection Create()
    {
        var csb = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        return new SqliteConnection(csb.ConnectionString);
    }
}
